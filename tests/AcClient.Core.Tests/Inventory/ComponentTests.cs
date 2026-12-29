using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Inventory;

public class ComponentTests
{
    private static VendorItem Sold(uint guid, uint wcid, int stock, int value)
    {
        var o = new WorldObject(guid) { WeenieClassId = wcid };
        o.Details.Value = value;
        return new VendorItem(stock, o);
    }

    private static VendorInfo Shop(params VendorItem[] items) => new(1, ItemType.SpellComponents, 0, 0, true, 0.5f, 1.2f, 0, 0, "", items);

    [Fact]
    public void Refill_buys_what_is_short_the_cheapest_and_no_more_than_in_stock()
    {
        var levels = new Dictionary<uint, int> { [691] = 10, [8897] = 25, [20631] = 100, [37155] = 5 };
        var carried = new Dictionary<uint, int> { [691] = 12, [8897] = 7, [20631] = 40 };
        var shop = Shop(Sold(1, 691, -1, 5), Sold(2, 8897, -1, 50), Sold(3, 8897, -1, 40), Sold(4, 20631, 20, 1), Sold(5, 37155, 0, 9));
        var buy = DesiredComponents.Refill(shop, levels, carried);
        Assert.Equal([(3u, 18), (4u, 20)], buy.Select(b => (b.Item.Guid, b.Amount)));
        Assert.Equal([8897u, 20631u, 37155u], DesiredComponents.Short(levels, carried).Keys.Order());
    }

    [Fact]
    public void Kept_amounts_change_once_and_zero_takes_one_off()
    {
        var keep = new DesiredComponents();
        Assert.True(keep.Set(691, 10));
        Assert.False(keep.Set(691, 10));
        Assert.True(keep.Set(8897, 999999));
        Assert.Equal(DesiredComponents.Most, keep.Levels[8897]);
        Assert.True(keep.Set(691, 0));
        Assert.Equal([8897u], keep.Levels.Keys);
        Assert.False(keep.Set(5, 0));
    }

    [Fact]
    public void Stacks_are_counted_whole()
    {
        var a = new WorldObject(1) { WeenieClassId = 691 };
        a.Details.StackSize = 90;
        Assert.Equal(91, DesiredComponents.Count([a, new WorldObject(2) { WeenieClassId = 691 }])[691]);
    }

    [Fact]
    public void The_game_files_name_every_component_and_its_item()
    {
        string file = TestDats.File("client_portal.dat");
        if (!File.Exists(file)) return;
        using var portal = new DatDatabase(file);
        var all = SpellComponents.Load(portal);
        Assert.Equal(163, all.Count);
        Assert.Equal(163, all.Select(c => c.Wcid).Distinct().Count());
        Assert.Contains(all, c => c is { Name: "Prismatic Taper", Wcid: 20631, Kind: ComponentKind.Taper });
        Assert.Contains(all, c => c is { Name: "Lead Scarab", Wcid: 691, Kind: ComponentKind.Scarab });
        Assert.Contains(all, c => c is { Name: "Yew Talisman Pea", Kind: ComponentKind.Pea });
        Assert.All(all, c => Assert.Equal(0x06u, c.Icon >> 24));
    }
}
