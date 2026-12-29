using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

public class OneBagTests
{
    private const uint Player = 0x50000001, Pack = 0x80000010, Focus = 0x80000011;
    private readonly PlayerInventory _model = new() { PlayerGuid = Player };
    private readonly OneBag _bag;

    public OneBagTests()
    {
        _model.Track(new WorldObject(Player) { Name = "Me" });
        _model.Track(new WorldObject(Pack) { Name = "Pack", Type = ItemType.Container, ContainerId = Player, Details = { ItemsCapacity = 3 } });
        _model.Track(new WorldObject(Focus) { Name = "Focus", Type = ItemType.Misc, ContainerId = Player });
        Item(1, "Torch", 5); Item(2, "apple", 1); Item(3, "Ruby", 900); Item(4, "Bow", 300); Item(5, "Bow", 700);
        _model.Load(new InventoryList([new(Pack, ContainerType.Container), new(Focus, ContainerType.Foci), new(1, 0), new(2, 0)], []));
        _model.SetContents(Pack, [new(3, 0), new(4, 0)]);
        _bag = new OneBag(_model);
    }

    private void Item(uint guid, string name, int value) => _model.Track(new WorldObject(guid) { Name = name, Type = ItemType.Misc, Details = { Value = value } });
    private void Shows(params uint[] guids) => Assert.Equal(guids, _bag.Items().Select(o => o.Guid));

    [Fact]
    public void Shows_every_pack_together_without_packs_and_foci()
    {
        Shows(1, 2, 3, 4);
        Assert.Equal(PlayerInventory.DefaultMainPackSlots + 3, _bag.Capacity);
    }

    [Fact]
    public void Sorts_by_value_or_name_and_only_when_asked()
    {
        _bag.Sort(BagSort.Value);
        Shows(3, 4, 1, 2);
        _model.PutInContainer(5, Player, 0, ContainerType.NonContainer); // worth more than most: still goes last
        Shows(3, 4, 1, 2, 5);
        _model.UpdateInt(2, InventoryMessages.PropertyValue, 5000);
        Shows(3, 4, 1, 2, 5);
        _bag.Sort(BagSort.Name);
        Shows(2, 5, 4, 3, 1); // case doesn't matter; the dearer bow first
    }

    [Fact]
    public void Sorts_by_level_requirement_highest_first_and_then_what_has_none()
    {
        _model.Get(1)!.Details.ValidLocations = EquipMask.Held; // a torch: worn, but no level asked for
        var levels = new Dictionary<uint, int> { [2] = 80, [4] = 180 };
        _bag.Sort(BagSort.Level, o => levels.GetValueOrDefault(o.Guid));
        Shows(4, 2, 1, 3);
    }

    [Fact]
    public void Unsorted_goes_back_to_the_packs_own_order()
    {
        _bag.Sort(BagSort.Value);
        _bag.Place(2, 3);
        _bag.Sort(BagSort.Unsorted);
        Shows(1, 2, 3, 4);
        _model.PutInContainer(5, Player, 0, ContainerType.NonContainer); // the server puts new things first
        Shows(1, 2, 3, 4, 5);
        _bag.Sort(BagSort.Unsorted);
        Shows(5, 1, 2, 3, 4);
    }

    [Fact]
    public void The_level_is_the_highest_any_requirement_asks_for()
    {
        var a = new ItemAppraisal();
        Assert.Equal(0, LevelRequirement.Of(a));
        (a.Ints[158], a.Ints[159], a.Ints[160]) = (2, 44, 400); // a skill of 400 is no level
        Assert.Equal(0, LevelRequirement.Of(a));
        (a.Ints[270], a.Ints[271], a.Ints[272]) = (7, 1, 180);
        Assert.Equal(180, LevelRequirement.Of(a));
        a.Ints[369] = 200;
        Assert.Equal(200, LevelRequirement.Of(a));
    }

    [Fact]
    public void A_move_between_packs_or_wearing_and_taking_off_keeps_the_place()
    {
        _bag.Sort(BagSort.Value);
        _model.PutInContainer(3, Player, 0, ContainerType.NonContainer);
        Shows(3, 4, 1, 2);
        _model.Wield(4, EquipMask.MissileWeapon);
        Shows(3, 1, 2);
        _model.PutInContainer(4, Player, 0, ContainerType.NonContainer);
        Shows(3, 4, 1, 2);
    }

    [Fact]
    public void A_drag_lands_on_the_slot_it_was_let_go_on()
    {
        _bag.Place(4, 2);
        Shows(1, 4, 2, 3);
        _bag.Place(1, 2);
        Shows(4, 2, 1, 3);
        _bag.Place(4, 0);
        Shows(2, 1, 3, 4);
    }

    [Fact]
    public void Things_go_in_a_pack_with_room()
    {
        Assert.Equal(Player, _bag.PackWithRoom());
        Assert.Equal(Pack, _bag.PackWithRoom(Pack));
        _model.PutInContainer(5, Pack, 0, ContainerType.NonContainer);
        Assert.Equal(Player, _bag.PackWithRoom(Pack));
        Assert.True(_bag.Holds(5));
        _model.Wield(5, EquipMask.MissileWeapon);
        Assert.False(_bag.Holds(5));
    }
}
