using System.Numerics;
using AcClient.Core.Messages;

namespace AcClient.Core.World.Movement;

/// <summary>What one <see cref="PlayerMotion.Update"/> did, and which messages the caller should now send.</summary>
public readonly record struct MotionStep(bool Moved, bool SendMoveToState, bool SendAutonomousPosition, bool Jumped);

/// <summary>
/// Local prediction of the player's movement, engine-free. Feed it the keys held each frame and
/// it advances <see cref="Position"/> at AC's speeds, keeps the player on the ground through a
/// height callback, rolls the cell id over landblock and cell boundaries, and says when to tell
/// the server: a MoveToState whenever the keys change, an AutonomousPosition about once a second
/// while moving and once more on stopping or landing.
/// <para>
/// Server corrections go through <see cref="ApplyServerPosition"/>: far from the prediction it
/// snaps, near it the difference is blended out over a few frames. Not thread-safe; drive it
/// from one thread.
/// </para>
/// </summary>
public sealed class PlayerMotion
{
    private readonly Func<float, float, float?>? _heightAt;
    // Kept as landblock + local offset: whole-world floats (tens of km) lose centimetres per frame.
    private int _blockX, _blockY;
    private Vector3 _local;           // relative to the landblock's south-west corner (x east, y north, z up)
    private uint _indoorCell;         // non-zero while in a dungeon/building cell
    private float _heading;
    private Vector3 _correction;      // server minus prediction, still to be blended in
    private Vector3 _airVelocity;     // velocity while airborne (no air control, as in AC)
    private float _takeoffZ;
    private RawMotionState _sentState = new() { CurrentHoldKey = HoldKey.Run };
    private float _sinceAutonomous;
    private bool _hasPosition;

    /// <param name="heightAt">Ground height at an AC global x/y, or null where it is unknown (keep the current z).</param>
    public PlayerMotion(Func<float, float, float?>? heightAt = null) => _heightAt = heightAt;

    /// <summary>The predicted position, or null until the server has placed the player.</summary>
    public Position? Position => _hasPosition ? Build() : null;

    /// <summary>Heading in radians clockwise from north.</summary>
    public float Heading => _heading;

    /// <summary>Turns to <paramref name="heading"/> at once: the last few degrees of a turn the client makes itself.</summary>
    public void Face(float heading) => _heading = NormalizeAngle(heading);

    /// <summary>Multiplier on the 4 m/s run speed. Defaults to a guess; the server's own motion echo or the Run skill can refine it.</summary>
    public float RunRate { get; set; } = MotionSpeeds.DefaultRunRate;

    /// <summary>Used for jump height. A guess until the client reads the player's skills.</summary>
    public int JumpSkill { get; set; } = 200;

    /// <summary>What the load carried leaves of a jump (see <see cref="MotionSpeeds.BurdenFactor"/>).</summary>
    public float JumpBurden { get; set; } = 1f;

    /// <summary>The stance reported in MoveToState (NonCombat unless the server says otherwise).</summary>
    public uint Stance { get; set; } = MotionCommands.NonCombat;

    /// <summary>The emote pose being held (kneeling, saluting), 0 for none. Moving, jumping or a combat stance ends it.</summary>
    public uint HeldPose { get; set; }

    public bool OnGround { get; private set; } = true;

    /// <summary>True while paused for a teleport; the next server position resumes prediction.</summary>
    public bool IsSuspended { get; private set; }

    /// <summary>Current velocity in AC axes, m/s.</summary>
    public Vector3 Velocity { get; private set; }

    /// <summary>The launch velocity of the last jump, for the Jump message.</summary>
    public Vector3 JumpVelocity { get; private set; }

    /// <summary>The jump power (0..1) used for a tap of the jump key.</summary>
    public float JumpExtent { get; set; } = 0.5f;

    /// <summary>
    /// When true a collision resolver owns the vertical: <see cref="Update"/> only integrates
    /// (no terrain following, no landing) and the caller reports each resolved position, ground
    /// contact and indoor cell through <see cref="ApplyResolved"/>.
    /// </summary>
    public bool ResolvesGround { get; set; }

    /// <summary>Non-zero while the prediction is in an indoor cell (building room or dungeon).</summary>
    public uint IndoorCell => _indoorCell;

    /// <summary>Corrections further than this from the prediction snap instead of blending (metres).</summary>
    public float SnapDistance { get; set; } = 5f;

    /// <summary>Seconds between AutonomousPosition reports while moving.</summary>
    public float AutonomousInterval { get; set; } = 1f;

    /// <summary>The raw motion state last reported (or due to be reported) to the server.</summary>
    public RawMotionState State => _sentState;

    /// <summary>Places the player exactly here (login, teleport arrival, a big correction).</summary>
    public void Reset(Position position)
    {
        _blockX = position.LandblockX;
        _blockY = position.LandblockY;
        _local = position.Local;
        _indoorCell = position.IsIndoors ? position.Cell : 0;
        _heading = position.Heading;
        _correction = Vector3.Zero;
        _airVelocity = Vector3.Zero;
        Velocity = Vector3.Zero;
        OnGround = true;
        IsSuspended = false;
        _hasPosition = true;
    }

    /// <summary>
    /// A position the server reported for the player. Snaps if it is far off (or in another
    /// indoor cell, or prediction had not started); otherwise blends toward it.
    /// </summary>
    public void ApplyServerPosition(Position position)
    {
        uint indoor = position.IsIndoors ? position.Cell : 0;
        var offset = position.Global - Global;
        if (!_hasPosition || IsSuspended || indoor != _indoorCell || offset.Length() > SnapDistance)
        {
            Reset(position);
            return;
        }
        _correction = offset;
        if (_sentState.IsIdle) _heading = position.Heading;
    }

    /// <summary>Stops predicting until the next <see cref="Reset"/> or <see cref="ApplyServerPosition"/>.</summary>
    public void Suspend()
    {
        IsSuspended = true;
        HeldPose = 0;
        Velocity = Vector3.Zero;
        _sentState = new RawMotionState { Stance = Stance, CurrentHoldKey = HoldKey.Run };
    }

    /// <summary>Advances the prediction by <paramref name="dt"/> seconds with the given keys held.</summary>
    public MotionStep Update(MovementInput input, float dt)
    {
        if (!_hasPosition || IsSuspended || dt <= 0) return default;
        input = input.Clamped;
        bool running = !input.Walk;
        var before = _local;
        float headingBefore = _heading;

        // Keys -> the state the server is told about.
        var state = RawStateFor(input);
        if (!input.IsIdle || input.Jump || !OnGround || Stance != MotionCommands.NonCombat) HeldPose = 0;
        // Always the same hold key, so that touching Shift doesn't report the pose again.
        if (HeldPose != 0) state = state with { ForwardCommand = HeldPose, CurrentHoldKey = HoldKey.Run };
        bool changed = state != _sentState && !(state.IsIdle && _sentState.IsIdle);
        bool stopped = changed && state.IsIdle && !_sentState.IsIdle;
        _sentState = state;

        // Turning works on the ground and in the air.
        _heading = NormalizeAngle(_heading + MotionSpeeds.Turn(input.Turn, running) * dt);

        bool jumped = false, landed = false;
        if (OnGround)
        {
            var forward = new Vector3(MathF.Sin(_heading), MathF.Cos(_heading), 0);
            var right = new Vector3(MathF.Cos(_heading), -MathF.Sin(_heading), 0);
            var velocity = forward * MotionSpeeds.Forward(input.Forward, running, RunRate)
                         + right * MotionSpeeds.Sidestep(input.Strafe, running, RunRate);

            if (input.Jump)
            {
                float height = MotionSpeeds.JumpHeight(JumpSkill, JumpExtent, JumpBurden);
                _airVelocity = velocity + Vector3.UnitZ * MathF.Sqrt(2 * MotionSpeeds.Gravity * height);
                JumpVelocity = _airVelocity;
                OnGround = false;
                _takeoffZ = _local.Z;
                jumped = true;
            }
            else
            {
                _local += velocity * dt;
                Velocity = velocity;
            }
        }

        if (!OnGround)
        {
            _airVelocity.Z -= MotionSpeeds.Gravity * dt;
            _local += _airVelocity * dt;
            Velocity = _airVelocity;
        }

        BlendCorrection(dt);

        // Ground follow (outdoors only: the terrain says nothing about dungeon floors).
        // A collision resolver, when there is one, does this itself (ApplyResolved).
        if (!ResolvesGround)
        {
            var global = Global;
            if (_indoorCell == 0 && _heightAt?.Invoke(global.X, global.Y) is { } ground)
            {
                if (OnGround) _local.Z = ground;
                else if (_local.Z <= ground && _airVelocity.Z <= 0)
                {
                    _local.Z = ground;
                    OnGround = true;
                    landed = true;
                    Velocity = Vector3.Zero;
                }
            }
            else if (!OnGround && _airVelocity.Z <= 0 && _local.Z <= _takeoffZ)
            {
                // No ground information: come down at the height we took off from.
                _local.Z = _takeoffZ;
                OnGround = true;
                landed = true;
                Velocity = Vector3.Zero;
            }
        }

        bool moving = !input.IsIdle || !OnGround;
        bool sendAutonomous = stopped || landed;
        if (changed || sendAutonomous) _sinceAutonomous = 0;
        else if (moving)
        {
            _sinceAutonomous += dt;
            if (_sinceAutonomous >= AutonomousInterval)
            {
                _sinceAutonomous = 0;
                sendAutonomous = true;
            }
        }

        bool moved = _local != before || _heading != headingBefore;
        if (_indoorCell == 0) Rebase();
        return new MotionStep(moved, changed, sendAutonomous, jumped);
    }

    /// <summary>
    /// Takes the position a collision resolver settled on after <see cref="Update"/> without
    /// touching the motion state: <paramref name="global"/> in AC world axes, whether the player now
    /// stands on something, the indoor cell holding them (0 outdoors), and whether a ceiling stopped
    /// a rise. Walking off a ledge starts a fall; touching ground while airborne lands.
    /// Returns true on landing, when an AutonomousPosition is due (the timer restarts).
    /// </summary>
    public bool ApplyResolved(Vector3 global, bool onGround, uint indoorCell, bool blockedAbove = false)
    {
        if (!_hasPosition || IsSuspended) return false;
        _indoorCell = indoorCell;
        if (indoorCell != 0)
        {
            // Indoor positions stay relative to the cell's own landblock, even past its edges.
            _blockX = (int)(indoorCell >> 24);
            _blockY = (int)((indoorCell >> 16) & 0xFF);
        }
        _local = new Vector3(global.X - _blockX * OutdoorCells.LandblockSize, global.Y - _blockY * OutdoorCells.LandblockSize, global.Z);
        if (indoorCell == 0) Rebase();

        if (blockedAbove && _airVelocity.Z > 0) _airVelocity.Z = 0;
        if (OnGround && !onGround)
        {
            // Off a ledge: fall with the walking velocity.
            _airVelocity = Velocity with { Z = 0 };
            _takeoffZ = float.NegativeInfinity;
            OnGround = false;
            return false;
        }
        if (!OnGround && onGround && _airVelocity.Z <= 0)
        {
            OnGround = true;
            _airVelocity = Vector3.Zero;
            Velocity = Vector3.Zero;
            _sinceAutonomous = 0;
            return true;
        }
        return false;
    }

    /// <summary>The raw motion state for a set of keys, as the retail client reports it.</summary>
    public RawMotionState RawStateFor(MovementInput input)
    {
        input = input.Clamped;
        return new RawMotionState
        {
            CurrentHoldKey = input.Walk ? HoldKey.None : HoldKey.Run,
            Stance = Stance,
            ForwardCommand = input.Forward switch { > 0 => MotionCommands.WalkForward, < 0 => MotionCommands.WalkBackwards, _ => 0 },
            SideStepCommand = input.Strafe switch { > 0 => MotionCommands.SideStepRight, < 0 => MotionCommands.SideStepLeft, _ => 0 },
            TurnCommand = input.Turn switch { > 0 => MotionCommands.TurnRight, < 0 => MotionCommands.TurnLeft, _ => 0 },
        };
    }

    private void BlendCorrection(float dt)
    {
        if (_correction == Vector3.Zero) return;
        float share = 1 - MathF.Exp(-8f * dt); // most of it within a quarter second
        var step = _correction * share;
        if (_correction.LengthSquared() < 0.0001f) step = _correction;
        _local += step;
        _correction -= step;
    }

    private Vector3 Global => new(_blockX * OutdoorCells.LandblockSize + _local.X, _blockY * OutdoorCells.LandblockSize + _local.Y, _local.Z);

    /// <summary>Moves into the neighbouring landblock when the local offset leaves 0..192.</summary>
    private void Rebase()
    {
        const float size = OutdoorCells.LandblockSize;
        while (_local.X < 0 && _blockX > 0) { _local.X += size; _blockX--; }
        while (_local.X >= size && _blockX < 254) { _local.X -= size; _blockX++; }
        while (_local.Y < 0 && _blockY > 0) { _local.Y += size; _blockY--; }
        while (_local.Y >= size && _blockY < 254) { _local.Y -= size; _blockY++; }
    }

    private Position Build()
    {
        var rotation = OutdoorCells.RotationFor(_heading);
        // Indoors the cell is kept (no cell geometry to say otherwise); outdoors it follows the 24 m grid.
        uint cell = _indoorCell != 0 ? _indoorCell : OutdoorCells.CellId(_blockX, _blockY, _local.X, _local.Y);
        return new Position(cell, _local, rotation);
    }

    private static float NormalizeAngle(float a)
    {
        a %= MathF.Tau;
        return a < 0 ? a + MathF.Tau : a;
    }
}
