using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

/// <summary>ApproachVendor: the shop profile and its stock, then prices and what the vendor buys.</summary>
public class VendorTests
{
    private static void Item(PacketWriter w, int stock, uint guid, string name, ushort wcid, ItemType type, int value, ushort? stack = null)
    {
        w.Write(stock).Write(guid);
        uint flags = 0x8 | (stack is null ? 0u : 0x1000u); // Value, StackSize
        w.Write(flags).WriteString16L(name).Write(wcid).Write((ushort)0x1234).Write((uint)type).Write(0u).Align();
        w.Write(value);
        if (stack is { } s) w.Write(s);
        w.Align();
    }

    private static VendorInfo Shop()
    {
        var w = new PacketWriter();
        w.Write(0x7000_0001u).Write((uint)(ItemType.Food | ItemType.Misc | ItemType.Armor)).Write(0u).Write(10000u).Write(0u)
            .Write(0.75f).Write(1.5f).Write(0u).Write(0u).WriteString16L("").Write(2);
        Item(w, -1, 0x8000_0101, "Healing Kit", 628, ItemType.Misc, 100);
        Item(w, 5, 0x8000_0102, "Apple", 258, ItemType.Food, 30, stack: 3);
        var r = new PacketReader(w.ToArray());
        return VendorInfo.Read(ref r);
    }

    [Fact]
    public void ReadsTheProfileAndEveryItem()
    {
        var shop = Shop();
        Assert.Equal(0x7000_0001u, shop.Guid);
        Assert.Equal(1.5f, shop.SellRate);
        Assert.Equal(2, shop.Items.Count);
        Assert.Equal("Healing Kit", shop.Items[0].Item.Name);
        Assert.Equal(-1, shop.Items[0].Stock);
        Assert.Equal(ItemType.Food, shop.Items[1].Item.Type);
        Assert.Equal(3, shop.Items[1].Item.Details.StackSize);
        Assert.Equal(0x0600_1234u, shop.Items[1].Item.Details.IconId);
    }

    [Fact]
    public void PricesAndWhatItBuys()
    {
        var shop = Shop();
        Assert.Equal(150, shop.BuyCost(shop.Items[0].Item, 1));
        Assert.Equal(30, shop.BuyCost(shop.Items[1].Item, 2)); // 10 each at 1.5
        var sword = new WorldObject(9) { Type = ItemType.MeleeWeapon };
        sword.Details.Value = 400;
        var shirt = new WorldObject(10) { Type = ItemType.Armor };
        shirt.Details.Value = 400;
        Assert.False(shop.Buys(sword));
        Assert.True(shop.Buys(shirt));
        Assert.Equal(300, shop.SellValue(shirt));
    }

    [Fact]
    public void BuyAndSellMessagesListAmountAndItem()
    {
        var m = ClientMessages.VendorSell(7, 0x7000_0001, [(1u, 0x8000_0201u), (4u, 0x8000_0202u)]);
        var r = new PacketReader(m.Payload);
        r.ReadUInt32(); r.ReadUInt32(); // sequence, action
        Assert.Equal(0x7000_0001u, r.ReadUInt32());
        Assert.Equal(2u, r.ReadUInt32());
        Assert.Equal(1u, r.ReadUInt32()); Assert.Equal(0x8000_0201u, r.ReadUInt32());
        Assert.Equal(4u, r.ReadUInt32()); Assert.Equal(0x8000_0202u, r.ReadUInt32());
    }
}
