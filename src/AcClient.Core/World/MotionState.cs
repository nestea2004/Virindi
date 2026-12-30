namespace AcClient.Core.World;

/// <summary>
/// What an object is doing right now, as the server's motion messages describe it: its stance
/// and the forward, sidestep and turn commands with their speeds. Command values are AC
/// MotionCommand ids (e.g. 0x45000005 WalkForward, 0x44000007 RunForward, 0x41000003 Ready).
/// Written by the network side, read by animation and prediction. A null command means "none".
/// </summary>
public sealed record MotionState
{
    public uint Stance { get; init; } = 0x8000003D;           // NonCombat
    public uint ForwardCommand { get; init; } = 0x41000003;   // Ready (standing)
    public float ForwardSpeed { get; init; } = 1f;
    public uint? SideStepCommand { get; init; }
    public float SideStepSpeed { get; init; } = 1f;
    public uint? TurnCommand { get; init; }
    public float TurnSpeed { get; init; } = 1f;
    /// <summary>The turn is an order to face something (TurnTo). It ends when that is faced: no motion follows to stop it.</summary>
    public bool TurnsTo { get; init; }
    /// <summary>One-shot actions to play on top of the state (spell gestures, attacks, emotes), in order.</summary>
    public IReadOnlyList<MotionAction> Actions { get; init; } = [];

    public static MotionState Idle { get; } = new();
}

/// <summary>A one-shot motion from the command list: command id, its sequence number, and speed.</summary>
public readonly record struct MotionAction(uint Command, ushort Sequence, float Speed);
