namespace AcClient.Core.World.Movement;

/// <summary>
/// The standing long jump: a jump charged from a standstill holds the character where they are,
/// whatever movement keys go down meanwhile, and letting go leaps the way those keys point.
/// A jump charged on the run doesn't stop the running. Turning is always free.
/// </summary>
public sealed class StandingJump
{
    private bool _charging, _standing;

    /// <summary>The keys to move by this frame.</summary>
    /// <param name="keys">The keys held; <see cref="MovementInput.Jump"/> on the frame the jump is let go.</param>
    public MovementInput Filter(MovementInput keys, bool charging)
    {
        if (charging && !_charging) _standing = keys.Forward == 0 && keys.Strafe == 0;
        _charging = charging;
        return charging && _standing ? keys with { Forward = 0, Strafe = 0 } : keys;
    }
}
