using AcClient.Core.Net;

namespace AcClient.Core.World.Inventory;

/// <summary>One thing a vendor sells: how many are left (-1: unlimited) and the item itself.</summary>
public sealed record VendorItem(int Stock, WorldObject Item);

/// <summary>
/// A vendor's shop as ApproachVendor (event 0x0062) describes it: what it will buy (item types,
/// value range, magic or not), its buy and sell rates, an alternate currency if it takes one, and
/// its stock. The server sends it again after every purchase or sale.
/// </summary>
public sealed record VendorInfo(
    uint Guid, ItemType BuysTypes, uint MinValue, uint MaxValue, bool BuysMagic,
    float BuyRate, float SellRate, uint CurrencyWcid, uint CurrencyAmount, string CurrencyName,
    IReadOnlyList<VendorItem> Items)
{
    public const uint ApproachVendorEvent = 0x0062;

    /// <summary>Wire order: vendor, profile, then (int stock, guid, weenie description) per item.</summary>
    public static VendorInfo Read(ref PacketReader r)
    {
        uint guid = r.ReadUInt32();
        var types = (ItemType)r.ReadUInt32();
        uint min = r.ReadUInt32(), max = r.ReadUInt32();
        bool magic = r.ReadUInt32() != 0;
        float buy = r.ReadSingle(), sell = r.ReadSingle();
        uint currency = r.ReadUInt32(), amount = r.ReadUInt32();
        string currencyName = r.ReadString16L();
        int count = r.ReadInt32();
        var items = new List<VendorItem>(Math.Clamp(count, 0, 1024));
        for (int i = 0; i < count && r.Remaining >= 8; i++)
        {
            int stock = r.ReadInt32();
            var item = new WorldObject(r.ReadUInt32());
            try { WeenieHeader.ReadDescription(ref r, item); }
            catch (EndOfStreamException) { items.Add(new(stock, item)); break; }
            items.Add(new(stock, item));
        }
        return new(guid, types, min, max, magic, buy, sell, currency, amount, currencyName, items);
    }

    public bool UsesAlternateCurrency => CurrencyWcid != 0;

    /// <summary>The value of one of <paramref name="item"/> (Value is for the whole stack).</summary>
    public static double UnitValue(WorldObject item) =>
        (item.Details.Value ?? 0) / (double)Math.Max(1, item.Details.StackSize ?? 1);

    /// <summary>What buying <paramref name="amount"/> costs (the vendor's sell rate, rounded up as ACE does).</summary>
    public long BuyCost(WorldObject item, int amount) =>
        (long)Math.Ceiling(UnitValue(item) * SellRate * amount - 0.0001);

    /// <summary>What the vendor pays for <paramref name="item"/> (its whole stack; its buy rate, rounded down).</summary>
    public long SellValue(WorldObject item) => (long)Math.Floor((item.Details.Value ?? 0) * BuyRate + 0.0001);

    /// <summary>Whether this vendor deals in <paramref name="item"/>: its type, and its value in range.</summary>
    public bool Buys(WorldObject item)
    {
        if ((item.Type & BuysTypes) == 0 || item.Type.HasFlag(ItemType.Money) || item.Type.HasFlag(ItemType.Container)) return false;
        int value = item.Details.Value ?? 0;
        if (value <= 0) return false;
        double unit = UnitValue(item);
        return unit >= MinValue && (MaxValue == 0 || unit <= MaxValue);
    }
}
