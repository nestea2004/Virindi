using System.Numerics;

namespace AcClient.Core.World.Movement;

/// <summary>
/// Moves a creature or another player between the server's updates, by the retail client's rules:
/// <list type="bullet">
/// <item>one sent at a target runs to where that target is now and stops with the gap the server
/// asked for between the edges of the two bodies, however big they are;</item>
/// <item>one that strikes sticks to whom it strikes for a second, a hand's breadth off;</item>
/// <item>other bodies stop it and turn it along their edge, so a pack spreads round its prey;</item>
/// <item>the server's position is glided to, not jumped to, unless it is far off or can't be reached.</item>
/// </list>
/// Works on the ground plane, x east and y north; heights are the caller's business.
/// </summary>
public sealed class RemoteBody
{
    /// <summary>The gap kept to what it sticks to, and for how long it does.</summary>
    public const float StickGap = 0.3f, StickSeconds = 1f;
    /// <summary>The server's position is jumped to from further than this.</summary>
    public const float BlipDistance = 20f;
    /// <summary>An error this small is left alone.</summary>
    public const float Close = 0.05f;
    /// <summary>How long bodies or walls may keep it from the server's position before it is put there.</summary>
    public const float StallSeconds = 1f;
    /// <summary>
    /// Kept off the server's position by no more than this, it stays where it is: a wall's corner is in
    /// the way, or (the larger) the way is only crowded, and going there would be a leap through the crowd.
    /// </summary>
    public const float WallSlack = 1.5f, CrowdSlack = 4f;
    /// <summary>Motion without news from the server ends after this long; one after a target goes on longer.</summary>
    public const float CarrySeconds = 2f, ChaseSeconds = 10f;
    private const float TurnSpeed = 3 * MathF.PI; // rad/s
    private const float CatchUp = 8f;             // of the error, a second
    private const float FallbackSpeed = 7.5f, FallbackStickSpeed = 15f;
    /// <summary>One that arrived sets off again once its target is this much further off.</summary>
    private const float Leash = 0.75f;

    /// <summary>What is run at: where its middle is and how wide it is; null once it is gone.</summary>
    public readonly record struct Goal(Vector2 Centre, float Radius);

    /// <summary>Half the body's width, as distances to it are measured.</summary>
    public float Radius { get; set; } = 0.5f;
    /// <summary>Half the width other bodies are stopped at.</summary>
    public float SolidRadius { get; set; } = 0.35f;
    public float Height { get; set; } = 1.8f;
    public Vector2 Position { get; private set; }
    /// <summary>Clockwise from north, radians.</summary>
    public float Heading { get; set; }
    /// <summary>What is left to the position the server last gave.</summary>
    public Vector2 Error { get; private set; }
    /// <summary>True from reaching the target of a move until the next motion or until the target runs off.</summary>
    public bool Arrived { get; private set; }
    /// <summary>True while it runs at a target or a spot.</summary>
    public bool Chasing => _goal is not null;

    // Animation only. Keep attempting the chase even when a crowd or wall stops the stride.
    public bool StrideStopped { get; private set; }
    private float _strideTime;
    private Vector2 _strideStart;
    private bool _placed;
    private Vector2 _velocity;      // x right, y forward
    private float _turnRate;        // clockwise
    private float _topSpeed;
    private float _sinceNews, _stalled;
    private Func<Goal?>? _goal;
    private float _stop;
    private bool _stickOnArrival;
    private Func<Goal?>? _stuckTo;
    private float _stickLeft;
    private Func<Goal?>? _facing;
    private float _faceLeft;

    // A swing can replace the chase or sticky motion before the turn finishes.
    // Keep its target briefly for rotation alone, without extending the physical pull.
    public void FaceTarget(Func<Goal?>? target)
    {
        _facing = target;
        _faceLeft = CarrySeconds;
        Turning = target != null;
    }

    /// <summary>True from being told to face a target until it does.</summary>
    public bool Turning { get; private set; }

    public void ContinueFacing()
    {
        if (_facing != null) _faceLeft = CarrySeconds;
    }

    /// <summary>True when a step can change anything.</summary>
    public bool Busy => _facing != null || Error != default || _stuckTo is not null || _goal is not null
        || ((_velocity != default || _turnRate != 0) && _sinceNews < CarrySeconds);

    /// <summary>Puts it somewhere at once: its first position, a teleport, the world re-centred.</summary>
    public void Place(Vector2 at, float heading)
    {
        FaceTarget(null);
        Position = at;
        Heading = heading;
        Error = default;
        _placed = true;
        _strideTime = 0;
        StrideStopped = false;
        _sinceNews = _stalled = 0;
    }

    /// <summary>The server says where it is. Returns false when it was put there at once.</summary>
    public bool Correct(Vector2 at, float heading)
    {
        var error = at - Position;
        if (!_placed || error.Length() > BlipDistance) { Place(at, heading); return false; }
        _sinceNews = 0;
        if (Error == default) _stalled = 0;
        Error = error.Length() <= Close ? default : error;
        // One on its way to something faces that, and one at arm's length faces its foe.
        if ((_goal is null || Arrived) && _stuckTo is null && _facing is null) Heading = heading;
        return true;
    }

    /// <summary>A new motion: its speed over the ground (x right, y forward), and how fast it turns. Ends a chase.</summary>
    public void Carry(Vector2 velocity, float turnRate)
    {
        if (velocity != default || turnRate != 0) FaceTarget(null);
        _velocity = velocity;
        _sinceNews = 0;
        _turnRate = turnRate;
        if (velocity != default) _topSpeed = velocity.Length();
        _goal = null;
        _stuckTo = null;
        Arrived = false;
    }

    /// <summary>
    /// The motion takes it to <paramref name="goal"/>, up to <paramref name="stop"/> metres between the
    /// two bodies' edges. <paramref name="stick"/>: it sticks to it when it gets there.
    /// </summary>
    public void Chase(Func<Goal?> goal, float stop, bool stick)
    {
        FaceTarget(null);
        _goal = goal;
        _stop = stop;
        _stickOnArrival = stick;
        _turnRate = 0;
        Arrived = false;
        _sinceNews = 0;
    }

    /// <summary>It keeps at arm's length of <paramref name="goal"/> for a second.</summary>
    public void StickTo(Func<Goal?> goal)
    {
        _stuckTo = goal;
        _stickLeft = StickSeconds;
    }

    /// <summary>
    /// Moves it for <paramref name="dt"/> seconds. <paramref name="others"/> are the bodies around (not
    /// itself), <paramref name="feet"/> its height among them, and <paramref name="walls"/> gives the part of a
    /// step that the world allows.
    /// </summary>
    public void Step(float dt, float feet, IReadOnlyList<BodyObstacle> others, Func<Vector2, Vector2>? walls = null)
    {
        if (dt <= 0) return;
        _sinceNews += dt;

        var step = Vector2.Zero;
        bool held = false;
        if (_facing != null && _goal is null && _stuckTo is null)
        {
            _faceLeft -= dt;
            if (_faceLeft <= 0 || _facing() is not { } target) FaceTarget(null);
            else FacePoint(target.Centre, dt);
        }
        if (_stuckTo is { } stuck)
        {
            _stickLeft -= dt;
            if (_stickLeft <= 0 || stuck() is not { } foe) _stuckTo = null;
            else
            {
                held = true;
                step = Toward(foe, StickGap, (_topSpeed > 0.01f ? _topSpeed * 5 : FallbackStickSpeed) * dt, dt, backOff: true, out _, ease: true);
            }
        }
        if (!held && _goal is { } goal)
        {
            if (_sinceNews > ChaseSeconds || goal() is not { } target)
            {
                _goal = null;
                _velocity = default;
                Arrived = true;
                FaceTarget(null);
            }
            else
            {
                float gap = Vector2.Distance(target.Centre, Position) - Radius - target.Radius - _stop;
                if (Arrived && gap > Leash) Arrived = false;
                if (Arrived && _facing != null) FacePoint(target.Centre, dt);
                if (!Arrived)
                {
                    step = Toward(target, _stop, _velocity.Length() * dt, dt, backOff: false, out bool there);
                    if (there)
                    {
                        Arrived = true;
                        if (_stickOnArrival) StickTo(goal);
                    }
                }
            }
        }
        else if (!held && _sinceNews < CarrySeconds)
        {
            float sin = MathF.Sin(Heading), cos = MathF.Cos(Heading);
            step = (new Vector2(sin, cos) * _velocity.Y + new Vector2(cos, -sin) * _velocity.X) * dt;
            Heading = Wrap(Heading + _turnRate * dt);
        }

        // While it is held at arm's length its foe decides where it is, as in the retail client.
        var fix = Vector2.Zero;
        if (Error != default && !held)
        {
            float length = Error.Length();
            // Twice its speed in all, the retail client's pace for catching up: what it runs anyway counts.
            float pace = _topSpeed > 0.01f ? _topSpeed * 2 : FallbackSpeed;
            float most = MathF.Max(pace * 0.25f * dt, pace * dt - MathF.Max(0, Vector2.Dot(step, Error / length)));
            float part = MathF.Min(most, MathF.Max(length * (1 - MathF.Exp(-CatchUp * dt)), 0.5f * dt));
            fix = part >= length ? Error : Error * (part / length);
        }

        var before = Position;
        var wanted = step + fix;
        var moved = wanted;
        bool crowded = false;
        if (wanted.LengthSquared() > 1e-12f)
        {
            if (walls is not null) moved = walls(moved);
            var free = moved;
            moved = BodyObstacles.Clip(Position, free, SolidRadius, feet, Height, others);
            crowded = moved != free;
            // Deflection around a neighbour can aim the step into a previously clear wall.
            if (crowded && walls is not null) moved = walls(moved);
            Position += moved;
            if (held) Error = Error == default ? default : Error - moved; // the server's spot stays where it was
        }

        // Measure net progress over several frames so tiny alternating slides don't count as running.
        if (held || Arrived || (_velocity == default && _goal is null))
        {
            _strideTime = 0;
            StrideStopped = false;
        }
        else if (_goal is null && _sinceNews >= CarrySeconds)
        {
            StrideStopped = true;
            _strideTime = 0;
        }
        else
        {
            if (_strideTime == 0) _strideStart = before;
            _strideTime += dt;
            float speed = Vector2.Distance(Position, _strideStart) / _strideTime;
            if (StrideStopped && moved.Length() > 0.35f * dt)
            {
                StrideStopped = false;
                _strideTime = 0;
            }
            else if (_strideTime >= 0.24f)
            {
                StrideStopped = speed < 0.15f;
                _strideTime = 0;
            }
        }

        if (fix == default) return;
        // What the correction got done: all of it on a free way, less where something was in it.
        float want = fix.Length();
        var along = fix / want;
        float done = Math.Clamp(want - Vector2.Dot(wanted - moved, along), 0, want);
        Error -= along * done;
        _stalled = done < want * 0.3f ? _stalled + dt : 0;
        if (Error.Length() <= Close) Error = default;
        else if (_stalled > StallSeconds)
        {
            if (Error.Length() > (crowded ? CrowdSlack : WallSlack)) Position = Beside(Position + Error, feet, others);
            Error = default;
            _stalled = 0;
        }
    }

    /// <summary>The step to <paramref name="gap"/> metres off the goal's edge, turning to face it.</summary>
    private Vector2 Toward(Goal goal, float gap, float most, float dt, bool backOff, out bool there, bool ease = false)
    {
        var to = goal.Centre - Position;
        float distance = to.Length();
        float room = distance - Radius - goal.Radius - gap;
        there = room <= most;
        // The retail client closes the last bit at once, which shows as a twitch: as fast, but the end is eased.
        if (ease) most = MathF.Min(most, (_topSpeed > 0.01f ? _topSpeed * 2 : FallbackSpeed) * dt * 0.75f + MathF.Abs(room) * (1 - MathF.Exp(-12 * dt)));
        if (distance < 1e-3f) return default;
        Face(MathF.Atan2(to.X, to.Y), dt);
        if (room < 0 && !backOff) return default;
        return to / distance * Math.Clamp(room, -most, most);
    }

    /// <summary><paramref name="at"/>, or a place beside it if another body stands there; where it is if that is all taken.</summary>
    private Vector2 Beside(Vector2 at, float feet, IReadOnlyList<BodyObstacle> others)
    {
        for (int i = 0; i < 4; i++)
        {
            bool free = true;
            foreach (var o in others)
            {
                if (o.Top <= feet + 0.05f || o.Bottom >= feet + Height - 0.05f) continue;
                var away = at - o.Centre;
                float reach = o.Radius + SolidRadius, distance = away.Length();
                if (distance >= reach) continue;
                free = false;
                at = o.Centre + (distance > 1e-3f ? away / distance : Vector2.UnitX) * (reach + 0.01f);
            }
            if (free) return at;
        }
        return Position;
    }

    private void FacePoint(Vector2 point, float dt)
    {
        var offset = point - Position;
        float wanted = MathF.Atan2(offset.X, offset.Y);
        if (offset.LengthSquared() > 1e-6f) Face(wanted, dt);
        else wanted = Heading;
        if (MathF.Abs(Wrap(wanted - Heading)) < 0.02f) Turning = false;
    }

    private void Face(float wanted, float dt)
    {
        float error = Wrap(wanted - Heading), most = TurnSpeed * dt;
        Heading = Wrap(Heading + Math.Clamp(error, -most, most));
    }

    private static float Wrap(float a) => MathF.IEEERemainder(a, 2 * MathF.PI);
}
