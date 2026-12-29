namespace AcClient.Core.World.Inventory;

/// <summary>What the bag's Sort button sorts by: dearest first, by name, the highest level requirement first, or back to the packs' own order.</summary>
public enum BagSort { Value, Name, Level, Unsorted }

/// <summary>
/// The main pack and every side pack as one bag. Which pack an item is really in stays the
/// server's business; this only keeps the order the items are shown in. The order changes when
/// the player sorts or drags something: new items go to the end, and an item that left keeps its
/// place in case it comes back (a weapon put away again).
/// </summary>
public sealed class OneBag(PlayerInventory model)
{
    private readonly List<uint> _order = new();
    private readonly HashSet<uint> _known = new();

    /// <summary>The main pack, then the side packs that hold things (foci don't).</summary>
    private IEnumerable<uint> Packs => model.SidePacks.Where(p => p.Type.HasFlag(ItemType.Container)).Select(p => p.Guid).Prepend(model.PlayerGuid);

    /// <summary>Item slots in all packs together.</summary>
    public int Capacity => Packs.Sum(model.CapacityOf);

    /// <summary>Everything in the packs, in the bag's order.</summary>
    public IReadOnlyList<WorldObject> Items()
    {
        var here = new Dictionary<uint, WorldObject>();
        foreach (uint pack in Packs)
            foreach (var item in model.ItemsOf(pack))
            {
                here[item.Guid] = item;
                if (_known.Add(item.Guid)) _order.Add(item.Guid);
            }
        return _order.Where(here.ContainsKey).Select(g => here[g]).ToList();
    }

    /// <summary>Raised when the player puts an item somewhere by hand.</summary>
    public event Action? Placed;

    /// <summary>
    /// Puts everything in order, once. <paramref name="level"/> gives an item's level requirement
    /// (0: none) for <see cref="BagSort.Level"/>, where things without one follow, wearables first.
    /// </summary>
    public void Sort(BagSort by, Func<WorldObject, int>? level = null)
    {
        var items = Items();
        var sorted = by switch
        {
            BagSort.Value => items.OrderByDescending(o => o.Details.Value ?? 0).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase),
            BagSort.Level => items.OrderByDescending(o => level?.Invoke(o) ?? 0).ThenByDescending(o => o.Details.ValidLocations != EquipMask.None)
                .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(o => o.Details.Value ?? 0),
            _ => items.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(o => o.Details.Value ?? 0),
        };
        var order = by == BagSort.Unsorted ? Packs.SelectMany(model.ItemsOf).Select(o => o.Guid).Distinct().ToList()
            : sorted.ThenBy(o => o.Guid).Select(o => o.Guid).ToList();
        _order.Clear();
        _order.AddRange(order);
        _known.Clear();
        _known.UnionWith(order);
    }

    /// <summary>Shows <paramref name="item"/> where <paramref name="at"/> is, which moves along; last when 0.</summary>
    public void Place(uint item, uint at)
    {
        if (item == at) return;
        Items(); // everything carried has a place
        int from = _order.IndexOf(item), to = at == 0 ? -1 : _order.IndexOf(at);
        if (from >= 0) _order.RemoveAt(from);
        _known.Add(item);
        // Taking it out moved the rest up one: dragged forward it lands on the slot it was let go on.
        if (to < 0) _order.Add(item);
        else _order.Insert(Math.Min(to, _order.Count), item);
        Placed?.Invoke();
    }

    /// <summary>The pack a new item goes in: <paramref name="first"/> if it has room, else the main pack, else the first side pack with room.</summary>
    public uint PackWithRoom(uint first = 0)
    {
        var packs = Packs.ToList();
        if (packs.Contains(first)) packs.Insert(0, first);
        foreach (uint pack in packs) if (model.FreeSlots(pack) > 0) return pack;
        return model.PlayerGuid; // full: the server says so
    }

    /// <summary>Whether an item is in one of the packs (not worn, not on the ground).</summary>
    public bool Holds(uint item) => Packs.Contains(model.ContainerOf(item));
}
