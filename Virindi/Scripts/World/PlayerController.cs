using System.Collections.Concurrent;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Movement;
using Godot;
using AcPosition = AcClient.Core.World.Position;

namespace Virindi.World;

/// <summary>
/// Moves the player from the keyboard: W/S or Up/Down forward and back, A/D or Left/Right turn,
/// Q/E sidestep, hold Shift to walk (AC runs by default), Space to jump, both mouse buttons to
/// run forward. Prediction lives in <see cref="PlayerMotion"/>; this node reads input each
/// frame, sends the MoveToState / AutonomousPosition / Jump messages it asks for, and
/// takes server corrections. Input is ignored while <c>inputBlocked()</c> (typing in chat).
/// Each predicted step is resolved against the world's collision (<see cref="CollisionResolver"/>:
/// walls, stairs, floors, indoor cell tracking) before it is reported. F3 (rebindable) shows the collision shapes.
/// Server-ordered MoveTo / TurnTo (using NPCs, doors, lifestones) steer the player through
/// <see cref="AutoMove"/> until done (reporting only positions meanwhile, since a MoveToState
/// cancels ACE's MoveTo chain); any movement key takes control back.
/// The macro (LifeTank) steers through <see cref="MacroSteering"/>: its keys are used like the
/// player's own, but only while the player presses none (and for a moment after letting go).
/// </summary>
public partial class PlayerController : Node
{
    private readonly GameClient _client;
    private readonly Terrain _terrain;
    private readonly Func<bool> _inputBlocked;
    private readonly PlayerMotion _motion;
    private readonly ConcurrentQueue<Action> _fromNetwork = new();
    private CollisionResolver? _collision;
    private AutoMove? _autoMove;
    private double _autoMoveLeft, _autoReport;
    /// <summary>AutonomousPosition cadence while steering, so ACE's MoveTo chain (polling every 0.1 s) sees us arrive.</summary>
    private const double AutoReportInterval = 0.2;
    /// <summary>Give up on a MoveTo the player can't complete (blocked) after this long, seconds.</summary>
    private const double AutoMoveTimeout = 15; // ACE gives up after 15 s too
    /// <summary>Radii assumed when the server's use range is measured between cylinders: ours (human Setup) and the target's.</summary>
    private const float OwnRadius = 0.48f, DefaultUseRadius = 0.6f;
    private bool _jumpHeld, _debugShown;
    private readonly StandingJump _standingJump = new();
    private readonly Autorun _autorun = new();
    private double _debugRefresh;
    private (ushort Teleport, ushort Force) _lastForced;
    private double _macroHeldOff;
    /// <summary>Seconds after the player's last movement key before the macro steers again.</summary>
    private const double MacroOverrideGrace = 1.0;

    public PlayerController(GameClient client, Terrain terrain, Func<bool> inputBlocked)
    {
        _client = client;
        _terrain = terrain;
        _inputBlocked = inputBlocked;
        _motion = new PlayerMotion(_terrain.HeightAt);
        Name = "PlayerController";
    }

    /// <summary>Where the player is predicted to be, or null until the server has placed them.</summary>
    public AcPosition? PredictedPosition => _motion.Position;

    /// <summary>Raised on the main thread whenever the predicted position or heading changes.</summary>
    public event Action<AcPosition>? Moved;

    /// <summary>Raised each frame a private house's barrier (its guid) stops the player.</summary>
    public event Action<uint>? StoppedByHouse;

    /// <summary>The engine-free prediction, for tuning (run rate, jump skill).</summary>
    public PlayerMotion Motion => _motion;

    /// <summary>The macro's steering, when LifeTank drives the character (null otherwise).</summary>
    public Virindi.Automation.PlayerSteering? MacroSteering { get; set; }

    /// <summary>The player is pressing movement keys, or just let go: the macro's steering waits.</summary>
    public bool MacroOverridden => _macroHeldOff > 0;

    /// <summary>The collision resolver (null before the node is ready).</summary>
    public CollisionResolver? Collision => _collision;

    public override void _Ready()
    {
        _collision = new CollisionResolver(this, _terrain) { HouseRefuses = _client.HouseRefuses };
        _client.ObjectAdded += OnObjectAdded;
        _client.ObjectMoved += OnObjectMoved;
        _client.ObjectMotionChanged += OnMotionChanged;
        _client.PlayerTeleportStarted += OnTeleportStarted;
        _client.ObjectMoveToOrdered += OnMoveToOrdered;

        if (_client.Player?.Position is { } start) _motion.Reset(start);
        _lastForced = (_client.PlayerSequences.Teleport, _client.PlayerSequences.ForcePosition);
    }

    public override void _ExitTree()
    {
        _client.ObjectAdded -= OnObjectAdded;
        _client.ObjectMoved -= OnObjectMoved;
        _client.ObjectMotionChanged -= OnMotionChanged;
        _client.PlayerTeleportStarted -= OnTeleportStarted;
        _client.ObjectMoveToOrdered -= OnMoveToOrdered;
    }

    // Network thread -> frame.
    private void OnObjectAdded(WorldObject obj)
    {
        if (obj.Guid == _client.PlayerGuid && obj.Position is { } p) _fromNetwork.Enqueue(() => _motion.Reset(p));
    }

    private void OnObjectMoved(WorldObject obj)
    {
        if (obj.Guid != _client.PlayerGuid || obj.Position is not { } p) return;

        // The server echoes back the positions we report, a little behind where we already are.
        // Following those echoes is what made the player rubber-band, so, like the retail client,
        // only take a server position when it is forcing one (teleport or correction sequence moved).
        var seq = _client.PlayerSequences;
        var forced = (seq.Teleport, seq.ForcePosition);
        if (forced == _lastForced) return;
        _lastForced = forced;
        _fromNetwork.Enqueue(() =>
        {
            // A long forced move (a teleport, the server sending you to your lifestone): note where
            // from and to in the log, to tell a portal from a "you're out of the world" correction.
            if (_motion.Position is { } was && (was.Global - p.Global).Length() > 50f)
                GD.Print($"Server moved you {(was.Global - p.Global).Length():0} m: cell {was.Cell:X8} ({was.Local.X:0.0}, {was.Local.Y:0.0}, {was.Local.Z:0.0})"
                    + $" to {p.Cell:X8} ({p.Local.X:0.0}, {p.Local.Y:0.0}, {p.Local.Z:0.0}), teleport {seq.Teleport}");
            _motion.Reset(p);
        });
    }

    private void OnMotionChanged(uint guid, MotionState state)
    {
        if (guid != _client.PlayerGuid) return;
        _fromNetwork.Enqueue(() =>
        {
            _motion.Stance = state.Stance;
            // The server answers our running with RunForward at the run rate it computed: adopt it.
            if (state.ForwardCommand == MotionCommands.RunForward && state.ForwardSpeed is > 0.5f and < 5f)
                _motion.RunRate = state.ForwardSpeed;
        });
    }

    private void OnTeleportStarted() => _fromNetwork.Enqueue(() =>
    {
        _autoMove = null;
        _autorun.Stop();
        _motion.Suspend();
    });

    /// <summary>The server wants the player walked or turned (a Use): steer there ourselves, as the retail client does.</summary>
    private void OnMoveToOrdered(uint guid, MovementType type, MotionTarget target)
    {
        if (guid != _client.PlayerGuid) return;
        _fromNetwork.Enqueue(() =>
        {
            _autoMove = type switch
            {
                MovementType.MoveToObject => new AutoMove(() => ObjectPosition(target.TargetGuid), move: true, ArriveDistance(target.TargetGuid)),
                MovementType.TurnToObject => new AutoMove(() => ObjectPosition(target.TargetGuid), move: false, 0),
                MovementType.MoveToPosition => new AutoMove(() => new AcPosition(target.Cell, target.Origin, System.Numerics.Quaternion.Identity).Global,
                    move: true, 0.5f, faceTarget: false),
                // ACE sends headings in degrees, clockwise from north.
                MovementType.TurnToHeading => new AutoMove(null, move: false, 0, finalHeading: target.Heading * MathF.PI / 180f),
                _ => null,
            };
            _motion.HeldPose = 0;
            _autorun.Stop(); // it would cancel the walk to what was used
            _autoMoveLeft = AutoMoveTimeout;
            _autoReport = 0;
        });
    }

    /// <summary>Where an object is now (AC global), or null once it is gone.</summary>
    private System.Numerics.Vector3? ObjectPosition(uint guid)
    {
        try { return _client.Objects.TryGetValue(guid, out var obj) && obj.Position is { } p ? p.Global : null; }
        catch (InvalidOperationException) { return null; } // the network thread changed the table mid-read
    }

    /// <summary>Centre distance that is within use range: the object's use radius plus both bodies' radii.</summary>
    private float ArriveDistance(uint guid)
    {
        float use = DefaultUseRadius;
        try { if (_client.Objects.TryGetValue(guid, out var obj) && obj.UseRadius > 0) use = obj.UseRadius; }
        catch (InvalidOperationException) { }
        // ACE measures between the bodies' edges; the target's radius is unknown here (a door's is
        // tiny), so stop well inside the radius rather than at its edge and wait for another click.
        return Math.Max(0.3f, use * 0.7f) + OwnRadius;
    }

    /// <summary>
    /// The keys for this frame: the player's own, or the server-ordered move's while one runs
    /// (<paramref name="steered"/> true, also on the frame it completes). A movement key takes control back.
    /// </summary>
    private MovementInput SteerOrRead(bool blocked, double delta, out bool steered)
    {
        steered = false;
        if (blocked) CancelJumpCharge();
        if (AutorunEnds?.Invoke() == true) _autorun.Stop();
        // Autorun carries on while you type or have a menu open.
        var keys = !blocked ? ReadInput(delta) : _autorun.On ? new MovementInput(Forward: 1) : MovementInput.None;
        bool own = !keys.IsIdle || keys.Jump || JumpCharging;
        _macroHeldOff = own ? MacroOverrideGrace : Math.Max(0, _macroHeldOff - delta);
        if (_autoMove is null) return own || _macroHeldOff > 0 ? keys : MacroKeys(delta) ?? keys;
        if (keys.Forward != 0 || keys.Strafe != 0 || keys.Turn != 0 || keys.Jump || (_autoMoveLeft -= delta) <= 0 || _motion.Position is not { } p)
        {
            _autoMove = null;
            return keys;
        }
        steered = true;
        var steer = _autoMove.Next(p.Global, _motion.Heading);
        if (steer is null) _autoMove = null;
        return steer ?? MovementInput.None;
    }

    /// <summary>The macro's keys for this frame, or null when it isn't steering.</summary>
    private MovementInput? MacroKeys(double delta)
    {
        if (MacroSteering is not { } macro || _motion.Position is null) return null;
        var keys = macro.Keys(_motion.Heading, (float)delta, out float jump, out float? face);
        if (face is { } heading) _motion.Face(heading);
        if (keys is { Jump: true }) { _motion.JumpExtent = jump; LastJump = jump; }
        return keys;
    }

    private ushort _actionStamp;

    /// <summary>Why a gesture can't be done right now.</summary>
    public event Action<string>? GestureRefused;

    /// <summary>
    /// A standard emote (*wave*): sent to the server with the movement keys as they are, the way
    /// the retail client sends it. The server plays it for everyone around. Those that are poses
    /// (<see cref="AcClient.Core.World.Social.GameCommands.HeldPoses"/>) are held until you move;
    /// sitting, crouching or lying down also ends when asked for again.
    /// </summary>
    public void Gesture(uint motion)
    {
        if (_motion.Position is not { } position) return;
        if (AcClient.Core.World.Social.GameCommands.IsResting(motion) && _motion.HeldPose == motion)
        {
            _motion.HeldPose = 0; // the same key again: stand up
            return;
        }
        var state = _motion.State;
        if (AcClient.Core.World.Social.GameCommands.HeldPoses.TryGetValue(motion, out uint pose))
        {
            if (_motion.Stance != MotionCommands.NonCombat) { GestureRefused?.Invoke("Leave combat mode to do that."); return; }
            if (!_motion.OnGround || (!state.IsIdle && _motion.HeldPose == 0)) { GestureRefused?.Invoke("Stand still to do that."); return; }
            _motion.HeldPose = pose; // the next step reports it
            return;
        }
        if (_motion.HeldPose != 0)
        {
            // Out of the pose first: the one-off gestures start from standing.
            _motion.HeldPose = 0;
            state = state with { ForwardCommand = 0 };
        }
        _actionStamp = (ushort)((_actionStamp + 1) & 0x7FFF);
        _client.SendMoveToState(state with { Actions = [new RawMotionAction(motion, _actionStamp)] }, position, _motion.OnGround);
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("movement");
        while (_fromNetwork.TryDequeue(out var action)) action();

        if (_client.Stage != ClientStage.InWorld || _client.IsTeleporting) return;

        bool blocked = _inputBlocked();
        var input = SteerOrRead(blocked, delta, out bool steered);
        if (!blocked) ToggleDebugView();
        RefreshDebugView(delta);

        // The skill as it is now, buffs and all: read at takeoff, as the original does.
        if (input.Jump && JumpAbility?.Invoke() is { } able) (_motion.JumpSkill, _motion.JumpBurden) = able;

        _collision?.Begin(_motion);
        var before = _motion.Position;
        var step = _motion.Update(input, (float)delta);
        bool landed = _collision?.End(_motion, (float)delta) ?? false;
        if (_motion.Position is not { } position) return;
        if (_collision?.StoppedByHouse is { } house and not 0) StoppedByHouse?.Invoke(house);

        if (step.Jumped) { _client.SendJump(_motion.JumpExtent, _motion.JumpVelocity); InJump = true; Jumps++; }
        AirTime = _motion.OnGround ? 0 : AirTime + delta;
        if (_motion.OnGround) InJump = false;
        if (steered)
        {
            // ACE drops a pending MoveTo chain on any MoveToState, so while it steers us (as the
            // retail client) only positions are reported: often, and at once on arriving.
            _autoReport -= delta;
            if (_autoReport <= 0 || _autoMove is null || landed)
            {
                _autoReport = AutoReportInterval;
                _client.SendAutonomousPosition(position, _motion.OnGround);
            }
        }
        else
        {
            if (step.SendMoveToState) _client.SendMoveToState(_motion.State, position, _motion.OnGround);
            if (step.SendAutonomousPosition || landed) _client.SendAutonomousPosition(position, _motion.OnGround);
        }
        float offset = _collision?.VisualOffset ?? 0;
        if (step.Moved || position != before || MathF.Abs(offset) > 0.001f)
            Moved?.Invoke(offset == 0 ? position : position with { Local = position.Local with { Z = position.Local.Z + offset } });
    }

    /// <summary>The "Show collision shapes" key (F3 by default): draw the collision around the player and the player's capsule.</summary>
    private void ToggleDebugView()
    {
        if (!Keybinds.JustPressed(GameAction.DebugCollision)) return;
        _debugShown = !_debugShown;
        if (!_debugShown)
        {
            CollisionDebugView.Hide(_terrain);
            if (_collision is not null) CollisionDebugView.Hide(_collision.Mover.Body);
        }
        _debugRefresh = 0;
    }

    private void RefreshDebugView(double delta)
    {
        if (!_debugShown || (_debugRefresh -= delta) > 0) return;
        _debugRefresh = 1; // pick up landblocks loaded since
        CollisionDebugView.Show(_terrain);
        if (_collision is not null) CollisionDebugView.Show(_collision.Mover.Body);
    }

    /// <summary>Seconds to fill the jump bar: a normal hold, and the slow precision fill (Shift+Space).</summary>
    public const float FillSeconds = 1.0f, PrecisionFillSeconds = 3.0f;

    /// <summary>The character's jump skill now (buffed), and what their burden leaves of it; null while unknown.</summary>
    public Func<(int Skill, float Burden)?>? JumpAbility { get; set; }

    /// <summary>Whether something ends autorun now (a portal, logging out).</summary>
    public Func<bool>? AutorunEnds { get; set; }

    /// <summary>A tap of Space still hops a little.</summary>
    public const float MinimumJump = 0.1f;

    /// <summary>The jump bar, 0..1, while Space is held.</summary>
    public float JumpCharge { get; private set; }

    /// <summary>Space is held and the bar is filling.</summary>
    public bool JumpCharging { get; private set; }

    /// <summary>This charge is a precision jump (Shift+Space): the slow fill.</summary>
    public bool JumpPrecision { get; private set; }

    /// <summary>The power of the last jump (for the bar to show briefly after letting go).</summary>
    public float LastJump { get; private set; }

    /// <summary>
    /// Whether the character should look airborne: after a jump until landing, or after a real
    /// fall (a moment in the air, not a step down a slope).
    /// </summary>
    public bool Airborne => !_motion.OnGround && (InJump || AirTime > 0.25);

    /// <summary>How many jumps the character has made.</summary>
    public int Jumps { get; private set; }

    /// <summary>A jump is under way (from takeoff to landing).</summary>
    public bool InJump { get; private set; }

    /// <summary>Seconds since leaving the ground; 0 on it.</summary>
    public double AirTime { get; private set; }

    private void CancelJumpCharge()
    {
        JumpCharging = false;
        JumpCharge = 0;
        _jumpHeld = false;
        _standingJump.Filter(MovementInput.None, charging: false);
    }

    private MovementInput ReadInput(double delta)
    {
        // The player's keybindings (Options > Keybindings), never fixed keys: a key bound to
        // something else (E to the character sheet) no longer moves you.
        static bool Down(string action) => Keybinds.IsPressed(action);

        bool mouseRun = Input.IsMouseButtonPressed(MouseButton.Left) && Input.IsMouseButtonPressed(MouseButton.Right);
        int forward = (Down(GameAction.MoveForward) || mouseRun ? 1 : 0) - (Down(GameAction.MoveBack) ? 1 : 0);
        int turn = (Down(GameAction.TurnRight) ? 1 : 0) - (Down(GameAction.TurnLeft) ? 1 : 0);
        int strafe = (Down(GameAction.StrafeRight) ? 1 : 0) - (Down(GameAction.StrafeLeft) ? 1 : 0);
        forward = _autorun.Step(Keybinds.JustPressed(GameAction.Autorun), forward);
        bool walk = Down(GameAction.Walk);

        // Jump as in AC: hold Space and the jump bar fills; let go to jump with that much power.
        // Shift+Space is the precision jump: the bar fills slowly, so you can stop it exactly.
        bool space = Down(GameAction.Jump);
        bool jump = false;
        if (space)
        {
            if (!_jumpHeld) { JumpCharge = 0; JumpPrecision = walk; }
            JumpPrecision |= walk && JumpCharge < 0.02f; // Shift pressed together with Space
            JumpCharging = true;
            JumpCharge = Math.Min(1f, JumpCharge + (float)delta / (JumpPrecision ? PrecisionFillSeconds : FillSeconds));
        }
        else if (_jumpHeld && JumpCharging)
        {
            jump = true;
            _motion.JumpExtent = Math.Max(MinimumJump, JumpCharge);
            JumpCharging = false;
            LastJump = _motion.JumpExtent;
        }
        _jumpHeld = space;

        return _standingJump.Filter(new MovementInput(forward, strafe, turn, walk, jump), JumpCharging);
    }
}
