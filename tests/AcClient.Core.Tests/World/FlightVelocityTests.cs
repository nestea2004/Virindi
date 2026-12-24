using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.World;

public class FlightVelocityTests
{
    [Fact]
    public void Only_missiles_are_carried_downwards()
    {
        var down = new Vector3(1, 2, -3);
        // A statue the server sends still settling: it must not sink through the floor.
        var statue = new WorldObject(0x80000001) { Velocity = new Vector3(0, 0, -0.5f), PhysicsState = PhysicsState.Gravity };
        Assert.Equal(Vector3.Zero, statue.FlightVelocity);
        Assert.Equal(new Vector3(1, 2, 0), new WorldObject(0x80000002) { Velocity = down }.FlightVelocity);
        // An arrow coming down keeps its whole velocity, and rising things theirs.
        Assert.Equal(down, new WorldObject(0x80000003) { Velocity = down, PhysicsState = PhysicsState.Missile | PhysicsState.Gravity }.FlightVelocity);
        Assert.Equal(-down, new WorldObject(0x80000004) { Velocity = -down }.FlightVelocity);
    }
}
