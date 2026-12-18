using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using static AcClient.Core.Tests.Inventory.InventoryMessageTests;

namespace AcClient.Core.Tests.Inventory;

/// <summary>The inventory model fed with the messages a login and a few moves produce.</summary>
public class PlayerInventoryTests
{
    private const uint Gem = 0x80000001, Key = 0x80000002, Pack = 0x80000003, Sword = 0x80000004, Coat = 0x80000005, Potion = 0x80000006;
    private const uint Chest = 0x7A9B4010, Loot = 0x80000020;

    private static WorldObject Item(uint guid, string name, uint container, ItemType type = ItemType.Misc) =>
        WorldMessages.ReadObjectCreate(SimpleItem(guid, name, container, type));

    private static (PlayerInventory Inventory, int Changes) LoggedIn()
    {
        var inv = new PlayerInventory { PlayerGuid = Player };
        inv.OnObjectCreated(new WorldObject(Player) { Name = "Me" });
        inv.Load(new InventoryList(
            [new(Gem, ContainerType.NonContainer), new(Key, ContainerType.NonContainer), new(Pack, ContainerType.Container)],
            [new(Sword, EquipMask.MeleeWeapon, 0), new(Coat, EquipMask.ChestArmor, 0x400)]));
        inv.OnObjectCreated(Item(Gem, "Gem", Player, ItemType.Gem));
        inv.OnObjectCreated(Item(Key, "Key", Player, ItemType.Key));
        inv.OnObjectCreated(Item(Pack, "Pack", Player, ItemType.Container));
        var sword = Item(Sword, "Sword", 0, ItemType.MeleeWeapon);
        sword.WielderId = Player;
        sword.Details.CurrentWieldedLocation = EquipMask.MeleeWeapon;
        inv.OnObjectCreated(sword);
        var coat = Item(Coat, "Coat", 0, ItemType.Armor);
        coat.WielderId = Player;
        inv.OnObjectCreated(coat);
        inv.OnObjectCreated(Item(Potion, "Potion", Pack));
        return (inv, 0);
    }

    [Fact]
    public void Worn_items_created_without_their_slot_get_the_listed_one()
    {
        const uint Bow = 0x80000030;
        var inv = new PlayerInventory { PlayerGuid = Player };
        inv.OnObjectCreated(new WorldObject(Player) { Name = "Me" });
        inv.Load(new InventoryList([], [new(Bow, EquipMask.MissileWeapon, 0)]));
        var bow = Item(Bow, "Bow", 0, ItemType.MissileWeapon); // no wielder, no wielded location

        inv.OnObjectCreated(bow);

        Assert.Equal(Player, bow.WielderId);
        Assert.Equal(EquipMask.MissileWeapon, bow.Details.CurrentWieldedLocation);
        Assert.Same(bow, inv.EquippedAt(EquipMask.MissileWeapon));
        Assert.Equal(CombatMode.Missile, AcClient.Core.World.Combat.CombatStance.ForEquipment([bow], Player));
    }

    [Fact]
    public void Login_fills_main_pack_side_packs_and_equipment()
    {
        var (inv, _) = LoggedIn();

        Assert.Equal(new[] { "Gem", "Key" }, inv.MainPack.Select(o => o.Name));
        Assert.Equal(new[] { "Pack" }, inv.SidePacks.Select(o => o.Name));
        Assert.Equal(new[] { "Potion" }, inv.ItemsOf(Pack).Select(o => o.Name));
        Assert.Equal("Sword", inv.EquippedAt(EquipMask.MeleeWeapon)?.Name);
        Assert.Equal("Coat", inv.EquippedAt(EquipMask.ChestArmor)?.Name);
        Assert.True(inv.IsCarried(Potion));
        Assert.Equal(new[] { "Key" }, inv.FindCarried(ItemType.Key).Select(o => o.Name));
        Assert.Equal(6 * 5, inv.TotalBurden); // six things of burden 5
    }

    [Fact]
    public void Moves_wields_and_drops_follow_the_server()
    {
        var (inv, _) = LoggedIn();
        int changes = 0;
        inv.Changed += () => changes++;

        inv.PutInContainer(Potion, Player, 0, ContainerType.NonContainer); // pack → main pack, first slot
        Assert.Equal(new[] { "Potion", "Gem", "Key" }, inv.MainPack.Select(o => o.Name));
        Assert.Empty(inv.ItemsOf(Pack));
        Assert.Equal(Player, inv.Get(Potion)!.ContainerId);

        inv.Wield(Gem, EquipMask.Held);
        Assert.Equal("Gem", inv.EquippedAt(EquipMask.Held)?.Name);
        Assert.DoesNotContain(inv.MainPack, o => o.Guid == Gem);

        inv.PutInContainer(Sword, Pack, 0, ContainerType.NonContainer); // unwield into the side pack
        Assert.Null(inv.EquippedAt(EquipMask.MeleeWeapon));
        Assert.Equal(new[] { "Sword" }, inv.ItemsOf(Pack).Select(o => o.Name));
        Assert.Equal(0u, inv.Get(Sword)!.WielderId);

        inv.PutIn3D(Key);
        Assert.False(inv.IsCarried(Key));
        Assert.Equal(new[] { "Potion" }, inv.MainPack.Select(o => o.Name));

        inv.UpdateInt(Potion, InventoryMessages.PropertyStackSize, 12);
        Assert.Equal(12, inv.Get(Potion)!.Details.StackSize);

        Assert.True(changes >= 5);
    }

    [Fact]
    public void Ground_containers_open_and_close()
    {
        var (inv, _) = LoggedIn();
        inv.Track(new WorldObject(Chest) { Name = "Chest" });
        inv.Track(Item(Loot, "Loot", Chest));
        inv.SetContents(Chest, [new(Loot, ContainerType.NonContainer)]);

        Assert.Equal(new[] { "Chest" }, inv.OpenContainers.Select(o => o.Name));
        Assert.Equal(new[] { "Loot" }, inv.ItemsOf(Chest).Select(o => o.Name));
        Assert.False(inv.IsCarried(Loot));

        inv.PutInContainer(Loot, Player, 99, ContainerType.NonContainer); // taken: lands at the end
        Assert.Equal("Loot", inv.MainPack[^1].Name);
        Assert.True(inv.IsCarried(Loot));

        inv.CloseContainer(Chest);
        Assert.Empty(inv.OpenContainers);
        Assert.True(inv.IsCarried(Loot));
    }

    [Fact]
    public void Viewing_a_side_pack_reorders_it_without_opening_a_ground_container()
    {
        var (inv, _) = LoggedIn();
        inv.OnObjectCreated(Item(0x80000030, "Scroll", Pack));
        inv.SetContents(Pack, [new(0x80000030, ContainerType.NonContainer), new(Potion, ContainerType.NonContainer)]);
        Assert.Equal(new[] { "Scroll", "Potion" }, inv.ItemsOf(Pack).Select(o => o.Name));
        Assert.Empty(inv.OpenContainers);
    }

    [Fact]
    public void Deleted_and_removed_items_are_forgotten()
    {
        var (inv, _) = LoggedIn();
        Assert.True(inv.Remove(Gem));
        Assert.Null(inv.Get(Gem));
        Assert.False(inv.Remove(0x80009999));
        Assert.Equal(new[] { "Key" }, inv.MainPack.Select(o => o.Name));
    }

    [Fact]
    public void A_container_id_update_files_an_item_before_its_placement_arrives()
    {
        var (inv, _) = LoggedIn();
        inv.UpdateInstanceId(Gem, InventoryMessages.PropertyContainer, Pack);
        Assert.Contains(inv.ItemsOf(Pack), o => o.Guid == Gem);
        Assert.DoesNotContain(inv.MainPack, o => o.Guid == Gem);
    }
}
