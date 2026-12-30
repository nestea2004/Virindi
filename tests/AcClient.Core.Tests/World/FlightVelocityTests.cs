using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.World;

public class FlightVelocityTests
{
    [Fact]
    public void A_thrown_rock_is_not_a_solid_fixture_even_with_stuck_flags()
    {
        var rock = new WorldObject(0x80000001) { DescriptionFlags = ObjectDescriptionFlags.Stuck,
            PhysicsState = PhysicsState.Static | PhysicsState.Missile };
        Assert.True(rock.IsProjectile);
        rock.PhysicsState = PhysicsState.Gravity;
        rock.Velocity = new Vector3(10, 0, 1);
        Assert.True(rock.IsProjectile);
        rock.Velocity = default;
        Assert.False(rock.IsProjectile);
    }

    [Fact]
    public void Creature_velocity_never_bypasses_ground_collision()
    {
        var monster = new WorldObject(0x80000001) { Type = ItemType.Creature, Velocity = new Vector3(3, 0, 5) };
        Assert.False(monster.IsProjectile);
        Assert.Equal(Vector3.Zero, monster.FlightVelocity);
    }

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
