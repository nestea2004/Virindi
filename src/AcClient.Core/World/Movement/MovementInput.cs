namespace AcClient.Core.World.Movement;

/// <summary>
/// The movement keys held this frame. Each axis is -1, 0 or 1: <see cref="Forward"/> forward/back,
/// <see cref="Strafe"/> right/left, <see cref="Turn"/> right (clockwise)/left. AC runs by default;
/// <see cref="Walk"/> slows to a walk. <see cref="Jump"/> asks for a jump this frame.
/// </summary>
public readonly record struct MovementInput(int Forward = 0, int Strafe = 0, int Turn = 0, bool Walk = false, bool Jump = false)
{
    public static MovementInput None => default;

    public bool IsIdle => Forward == 0 && Strafe == 0 && Turn == 0;

    /// <summary>The same keys with every axis clamped to -1..1.</summary>
    public MovementInput Clamped => this with
    {
        Forward = Math.Sign(Forward),
        Strafe = Math.Sign(Strafe),
        Turn = Math.Sign(Turn),
    };
}
