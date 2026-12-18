using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

/// <summary>The bag bar's numbers: free slots per pack and in all, and carrying capacity.</summary>
public class BagCountsAndBurdenTests
{
    private const uint Player = 0x50000001, Pack = 0x80000010, Focus = 0x80000011;

    [Fact]
    public void Capacity_is_150_per_strength_plus_30_per_augmentation()
    {
        Assert.Equal(15000, Burden.Capacity(100));
        Assert.Equal(18000, Burden.Capacity(100, augmentations: 1));
        Assert.Equal(0.5, Burden.Fraction(7500, 15000));
        Assert.Equal(0, Burden.Fraction(100, 0)); // capacity unknown
    }

    [Fact]
    public void Free_slots_count_each_pack_and_all_packs_but_not_foci()
    {
        var inv = new PlayerInventory { PlayerGuid = Player };
        inv.Track(new WorldObject(Player) { Name = "Me" });
        var pack = new WorldObject(Pack) { Name = "Pack", Type = ItemType.Container, ContainerId = Player };
        pack.Details.ItemsCapacity = 24;
        inv.Track(pack);
        inv.Track(new WorldObject(Focus) { Name = "Focus", Type = ItemType.Misc, ContainerId = Player });
        var main = new List<ContentEntry> { new(Pack, ContainerType.Container), new(Focus, ContainerType.Foci) };
        for (uint i = 0; i < 3; i++)
        {
            inv.Track(new WorldObject(0x80000100 + i) { Name = $"Gem {i}", ContainerId = Player });
            main.Add(new(0x80000100 + i, ContainerType.NonContainer));
        }
        inv.Load(new InventoryList(main, []));
        inv.Track(new WorldObject(0x80000200) { Name = "Potion", ContainerId = Pack });
        inv.SetContents(Pack, [new(0x80000200, ContainerType.NonContainer)]);

        Assert.Equal(PlayerInventory.DefaultMainPackSlots - 3, inv.FreeSlots(Player));
        Assert.Equal(23, inv.FreeSlots(Pack));
        Assert.Equal(PlayerInventory.DefaultMainPackSlots - 3 + 23, inv.TotalFreeSlots);
    }
}
