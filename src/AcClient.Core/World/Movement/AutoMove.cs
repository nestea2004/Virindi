using System.Numerics;

namespace AcClient.Core.World.Movement;

/// <summary>
/// Steers the player for a server-ordered MoveTo / TurnTo (using an NPC, a door, a lifestone): ACE
/// sends the order and waits for the client to walk into range and face the target, watching the
/// AutonomousPosition reports. Each frame <see cref="Next"/> turns the order into keys, or returns
/// null once it is complete (or the target vanished). Engine-free; positions are AC global, headings
/// radians clockwise from north.
/// </summary>
public sealed class AutoMove
{
    /// <summary>Facing within this of the wanted heading counts as facing it (5°).</summary>
    public const float FacingTolerance = 5f * MathF.PI / 180f;
    private const float WalkWithin = 2f;     // close enough to walk the last stretch
    private const float RunAlignment = 0.5f; // run only when roughly facing the way (about 30°)

    private readonly Func<Vector3?> _target;
    private readonly float? _finalHeading;
    private readonly float _arriveDistance;
    private readonly bool _faceTarget;
    private bool _moving;
    private float _lastError;

    /// <param name="target">Where the target is now (null when it is gone); null for a bare heading.</param>
    /// <param name="move">Walk there first (MoveTo), or only turn (TurnTo).</param>
    /// <param name="arriveDistance">Horizontal centre-to-centre distance that counts as arrived.</param>
    /// <param name="finalHeading">Heading to face at the end instead of facing the target (TurnToHeading).</param>
    /// <param name="faceTarget">Turn to face the target after arriving (objects yes, a bare spot no).</param>
    public AutoMove(Func<Vector3?>? target, bool move, float arriveDistance, float? finalHeading = null, bool faceTarget = true)
    {
        _faceTarget = faceTarget;
        _target = target ?? (() => null);
        _moving = move && target is not null;
        _arriveDistance = arriveDistance;
        _finalHeading = finalHeading;
    }

    /// <summary>True while still walking toward the target (false once only facing remains).</summary>
    public bool IsMoving => _moving;

    /// <summary>The keys to hold this frame, or null when the order is complete.</summary>
    public MovementInput? Next(Vector3 player, float heading)
    {
        var target = _target();
        if (target is null && _finalHeading is null) return null;

        if (_moving && target is { } t)
        {
            var to = new Vector2(t.X - player.X, t.Y - player.Y);
            float distance = to.Length();
            if (distance > _arriveDistance)
            {
                float error = Wrap(MathF.Atan2(to.X, to.Y) - heading);
                int turn = MathF.Abs(error) > FacingTolerance ? MathF.Sign(error) : 0;
                int forward = MathF.Abs(error) < RunAlignment ? 1 : 0;
                return new MovementInput(Forward: forward, Turn: turn, Walk: distance < WalkWithin);
            }
            _moving = false;
            _lastError = 0;
            if (!_faceTarget && _finalHeading is null) return null;
        }

        float wanted = _finalHeading ?? (target is { } f ? MathF.Atan2(f.X - player.X, f.Y - player.Y) : heading);
        float face = Wrap(wanted - heading);
        // Done when facing it, or when the last frame's turn carried past it.
        bool overshot = _lastError != 0 && MathF.Sign(face) != MathF.Sign(_lastError);
        if (MathF.Abs(face) <= FacingTolerance || overshot) return null;
        _lastError = face;
        return new MovementInput(Turn: MathF.Sign(face));
    }

    private static float Wrap(float a) => MathF.Atan2(MathF.Sin(a), MathF.Cos(a));
}
