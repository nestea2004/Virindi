using AcClient.Core.World.Interaction;

namespace AcClient.Core.World.Movement;

/// <summary>
/// A loose item falling to whatever is under it. The server only says where an item was let go
/// (a little over a shelf, at the height of the hand that dropped it); its gravity flag leaves
/// the landing to the client.
/// </summary>
public static class ItemDrop
{
    /// <summary>Whether <paramref name="o"/> falls: an item that can be picked up, with gravity, and not a missile in flight.</summary>
    public static bool Falls(WorldObject o) =>
        Interactions.CanPickUp(o)
        && (o.PhysicsState & PhysicsState.Gravity) != 0
        && (o.PhysicsState & (PhysicsState.Static | PhysicsState.Missile | PhysicsState.Frozen)) == 0
        && o.FlightVelocity == default;

    /// <summary>
    /// One step of the fall. <paramref name="height"/> is how far the item still is above where it
    /// lands; returns the height and downward speed after <paramref name="dt"/> seconds, both 0 once landed.
    /// </summary>
    public static (float Height, float Speed) Step(float height, float speed, float dt)
    {
        if (height <= 0) return (0, 0); // put on the floor, or under it: it lies on it at once
        speed += MotionSpeeds.Gravity * dt;
        height -= speed * dt;
        return height <= 0 ? (0, 0) : (height, speed);
    }
}
