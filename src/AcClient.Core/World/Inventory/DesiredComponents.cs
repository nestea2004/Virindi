using AcClient.Core.Messages;

namespace AcClient.Core.World.Inventory;

/// <summary>
/// How many of each spell component the character wants to keep, by the item's class. The server
/// keeps them (the retail client's components list), so they follow the character.
/// </summary>
public sealed class DesiredComponents
{
    public const uint SetAction = 0x0224;
    public const int Most = 5000;

    private volatile IReadOnlyDictionary<uint, int> _levels = new Dictionary<uint, int>();

    /// <summary>A snapshot; a change makes a new one.</summary>
    public IReadOnlyDictionary<uint, int> Levels => _levels;

    public void Reset(IReadOnlyDictionary<uint, int> levels) => _levels = levels;

    /// <summary>Sets one (0 takes it off the list); false when it already was that.</summary>
    public bool Set(uint wcid, int amount)
    {
        amount = Math.Clamp(amount, 0, Most);
        if (_levels.GetValueOrDefault(wcid) == amount) return false;
        var levels = new Dictionary<uint, int>(_levels);
        if (amount == 0) levels.Remove(wcid); else levels[wcid] = amount;
        _levels = levels;
        return true;
    }

    public static GameMessage SetMessage(uint seq, uint wcid, int amount) =>
        ClientMessages.GameAction(seq, (GameActionType)SetAction, w => w.Write(wcid).Write((uint)Math.Clamp(amount, 0, Most)));

    /// <summary>How many of each wanted component are carried short, by class.</summary>
    public static Dictionary<uint, int> Short(IReadOnlyDictionary<uint, int> levels, IReadOnlyDictionary<uint, int> carried) =>
        levels.Where(l => l.Value > carried.GetValueOrDefault(l.Key)).ToDictionary(l => l.Key, l => l.Value - carried.GetValueOrDefault(l.Key));

    /// <summary>What to buy at this vendor to be back at the wanted amounts: the cheapest of each it sells, no more than it has.</summary>
    public static List<(WorldObject Item, int Amount)> Refill(VendorInfo shop, IReadOnlyDictionary<uint, int> levels, IReadOnlyDictionary<uint, int> carried)
    {
        var buy = new List<(WorldObject, int)>();
        foreach (var (wcid, missing) in Short(levels, carried).OrderBy(s => s.Key))
            if (shop.Items.Where(i => i.Item.WeenieClassId == wcid && i.Stock != 0).MinBy(i => VendorInfo.UnitValue(i.Item)) is { } sold)
                buy.Add((sold.Item, sold.Stock < 0 ? missing : Math.Min(missing, sold.Stock)));
        return buy;
    }

    /// <summary>How many of each class are carried, stacks counted whole.</summary>
    public static Dictionary<uint, int> Count(IEnumerable<WorldObject> carried)
    {
        var counts = new Dictionary<uint, int>();
        foreach (var o in carried) counts[o.WeenieClassId] = counts.GetValueOrDefault(o.WeenieClassId) + Math.Max(1, o.Details.StackSize ?? 1);
        return counts;
    }
}
