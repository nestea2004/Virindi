using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.Interaction;

public class PickUpTests
{
    private static WorldObject Lying(ItemType type, ObjectDescriptionFlags flags = 0, string name = "Thing") =>
        new(0x80000123) { Name = name, Type = type, DescriptionFlags = flags, Usable = Usable.No, Position = new Position(0xA9B40001, new(10, 10, 0), System.Numerics.Quaternion.Identity) };

    [Fact]
    public void Using_an_item_on_the_ground_takes_it_even_when_it_has_no_use()
    {
        var sword = Lying(ItemType.MeleeWeapon);
        Assert.True(Interactions.UsePicksUp(sword));
        Assert.Equal("F: Pick up", Interactions.UseHint(sword, null));
    }

    [Fact]
    public void A_pack_on_the_ground_opens_but_can_be_taken()
    {
        var pack = Lying(ItemType.Container);
        Assert.True(Interactions.CanPickUp(pack));
        Assert.False(Interactions.UsePicksUp(pack));
    }

    [Fact]
    public void Fixed_things_beings_and_doors_stay_where_they_are()
    {
        Assert.False(Interactions.CanPickUp(Lying(ItemType.Misc, ObjectDescriptionFlags.Stuck)));
        Assert.False(Interactions.CanPickUp(Lying(ItemType.Container, ObjectDescriptionFlags.Corpse)));
        Assert.False(Interactions.CanPickUp(Lying(ItemType.Creature)));
        Assert.False(Interactions.CanPickUp(Lying(ItemType.Portal)));
        Assert.False(Interactions.CanPickUp(Lying(ItemType.Misc, ObjectDescriptionFlags.Door)));
    }

    [Fact]
    public void Things_carried_are_not_lying_about()
    {
        var item = Lying(ItemType.Misc);
        item.Position = null;
        Assert.False(Interactions.CanPickUp(item));
    }
}
