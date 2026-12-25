using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Movement;

public class ItemDropTests
{
    private static WorldObject Thing(PhysicsState state, ItemType type = ItemType.Misc, ObjectDescriptionFlags flags = 0) =>
        new(0x80000123) { Name = "Token", Type = type, DescriptionFlags = flags, PhysicsState = state, Position = new Position(0xD6990001, new(10, 10, 5), System.Numerics.Quaternion.Identity) };

    [Fact]
    public void A_loose_item_with_gravity_falls()
    {
        Assert.True(ItemDrop.Falls(Thing(PhysicsState.Gravity | PhysicsState.Ethereal | PhysicsState.IgnoreCollisions)));
        Assert.False(ItemDrop.Falls(Thing(PhysicsState.Ethereal))); // made to float
    }

    [Fact]
    public void Fixtures_beings_and_missiles_do_not()
    {
        Assert.False(ItemDrop.Falls(Thing(PhysicsState.Gravity, flags: ObjectDescriptionFlags.Stuck)));
        Assert.False(ItemDrop.Falls(Thing(PhysicsState.Gravity, ItemType.Creature)));
        Assert.False(ItemDrop.Falls(Thing(PhysicsState.Gravity | PhysicsState.Missile)));
    }

    [Fact]
    public void It_speeds_up_and_stops_on_the_shelf()
    {
        float height = 1, speed = 0, time = 0, last = 1;
        while (height > 0 && time < 5)
        {
            (height, speed) = ItemDrop.Step(height, speed, 1 / 60f);
            Assert.True(height < last);
            last = height;
            time += 1 / 60f;
        }
        Assert.Equal((0f, 0f), (height, speed));
        Assert.InRange(time, 0.40f, 0.50f); // a metre takes 0.45 s
    }
}
