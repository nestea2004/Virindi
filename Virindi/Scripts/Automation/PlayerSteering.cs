using AcClient.Core.Automation.Nav;
using AcClient.Core.World.Movement;
using Virindi.World;
using AcPosition = AcClient.Core.World.Position;

namespace Virindi.Automation;

/// <summary>
/// The macro's steering through Virindi's own movement: what the macro asks ("face heading H and
/// run", "stop", a jump, a sidestep) becomes the movement keys the <see cref="PlayerController"/>
/// holds each frame, so the character moves, is predicted and is reported (MoveToState,
/// AutonomousPosition) exactly as if the player pressed them. The player's own keys win: while
/// any movement key is down, and for a moment after, the macro's keys are ignored
/// (<see cref="PlayerControlling"/>), and they take over again once the player lets go.
/// </summary>
public sealed class PlayerSteering : INavSteering
{
    /// <summary>Facing within this of the wanted heading is facing it.</summary>
    private const float Tolerance = 3f * MathF.PI / 180f;
    /// <summary>Run forward only when facing within this of the way (else turn on the spot first).</summary>
    private const float RunWithin = 50f * MathF.PI / 180f;

    private readonly PlayerController _player;
    private bool _jump;
    private float _jumpPower;
    private NavLeap? _leap;

    public PlayerSteering(PlayerController player)
    {
        _player = player;
        player.MacroSteering = this;
    }

    /// <summary>The heading asked for (radians clockwise from north), or null when not steering.</summary>
    public float? Heading { get; private set; }
    public bool Run { get; private set; }
    public int StrafeDirection { get; private set; }
    private int _forward, _turn;

    public bool IsSteering => Heading is not null || StrafeDirection != 0 || _forward != 0 || _turn != 0;
    public AcPosition? Position => _player.PredictedPosition;
    public bool PlayerControlling => _player.MacroOverridden;

    public void Steer(float heading, bool run)
    {
        Heading = NavGeometry.Normalize(heading);
        Run = run;
    }

    public void Stop()
    {
        Heading = null;
        Run = false;
        StrafeDirection = _forward = _turn = 0;
        _jump = false;
        _leap = null;
    }

    public int Jumps => _player.Jumps;
    public bool Airborne => _player.Airborne;

    public void Jump(NavLeap leap)
    {
        Jump(leap.Power);
        _leap = leap;
    }

    public void Jump(float power)
    {
        _jump = true;
        _leap = null;
        _jumpPower = Math.Clamp(power, PlayerController.MinimumJump, 1f);
    }

    public void Strafe(int direction) => StrafeDirection = Math.Sign(direction);
    public void Hold(int forward, int turn) => (_forward, _turn) = (Math.Sign(forward), Math.Sign(turn));

    /// <summary>
    /// The keys to hold this frame for a character facing <paramref name="heading"/>, or null
    /// when the macro isn't steering. <paramref name="jumpPower"/> is set when a jump is asked for,
    /// <paramref name="face"/> when it is to go at an exact heading.
    /// </summary>
    public MovementInput? Keys(float heading, float delta, out float jumpPower, out float? face)
    {
        jumpPower = 0;
        face = null;
        if (!IsSteering && !_jump) return null;
        if (_jump && _leap is { } leap)
        {
            // The keys count on the frame the jump is let go: there is no steering in the air.
            jumpPower = _jumpPower;
            face = leap.Heading;
            _jump = false;
            _leap = null;
            return new MovementInput(Math.Sign(leap.Forward), Math.Sign(leap.Strafe), 0, leap.Walk, Jump: true);
        }
        int turn = _turn, forward = _forward;
        if (Heading is { } wanted)
        {
            float error = NavGeometry.Wrap(wanted - heading);
            // Don't turn past it: within what one frame's turn would carry, it counts as faced
            // (a frame's turn at most overshoots by a little, and the next one is then inside this).
            float step = MathF.Max(MathF.Abs(MotionSpeeds.Turn(1, true)), MathF.Abs(MotionSpeeds.Turn(1, false))) * delta;
            float tolerance = MathF.Max(Tolerance, step * 0.6f);
            if (MathF.Abs(error) > tolerance) turn = MathF.Sign(error);
            if (Run && MathF.Abs(error) < RunWithin) forward = 1;
        }
        bool jump = _jump;
        if (jump) { jumpPower = _jumpPower; _jump = false; }
        return new MovementInput(Forward: forward, Strafe: StrafeDirection, Turn: turn, Jump: jump);
    }
}
