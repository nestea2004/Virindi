using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.World.Inventory;

public class UseRulesTests
{
    // ItemUseable values as ACE sends them: the low 16 bits where the item must be, the high 16 where its target may be.
    private const uint Contained = 0x8;
    private const uint ContainedTargetContained = 0x80008;
    private const uint ContainedTargetRemoteOrSelf = 0x220008;

    private static WorldObject Item(string name, ItemType type, uint useability, ItemType target)
    {
        var o = new WorldObject(0x80008001) { Name = name, Type = type };
        o.Details.Useability = useability;
        o.Details.TargetType = target;
        return o;
    }

    [Fact]
    public void An_effigy_with_no_target_in_its_flags_is_simply_used()
    {
        // It lists creatures as a target type, but its flags say it is used where it is.
        var effigy = Item("Beast Effigy of the Bokrok Lugian", ItemType.Misc, Contained, ItemType.Creature);
        Assert.False(UseRules.NeedsTarget(effigy));
        Assert.False(UseRules.UsesOnSelf(effigy));
    }

    [Fact]
    public void Kits_stones_and_keys_still_ask_for_a_target()
    {
        var kit = Item("Healing Kit", ItemType.Misc, ContainedTargetRemoteOrSelf, ItemType.Creature);
        var stone = Item("Mana Stone", ItemType.ManaStone, ContainedTargetContained, ItemType.Armor);
        var key = Item("Key", ItemType.Key, ContainedTargetRemoteOrSelf, ItemType.Misc);
        Assert.True(UseRules.NeedsTarget(kit) && UseRules.UsesOnSelf(kit));
        Assert.True(UseRules.NeedsTarget(stone) && UseRules.UsesOnSelf(stone));
        Assert.True(UseRules.NeedsTarget(key));
        Assert.False(UseRules.UsesOnSelf(key));
    }

    [Fact]
    public void Without_flags_the_target_type_decides()
    {
        Assert.True(UseRules.NeedsTarget(Item("Salvage", ItemType.Misc, 0, ItemType.Armor)));
        Assert.False(UseRules.NeedsTarget(Item("Gem", ItemType.Gem, 0, ItemType.None)));
    }
}
