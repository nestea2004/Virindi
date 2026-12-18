using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Automation;

/// <summary>The loot members of the fake game: containers, the pack, appraisals and salvaging.</summary>
public sealed partial class FakeBotHost
{
    private readonly Dictionary<uint, List<uint>> _containers = new();
    private readonly HashSet<uint> _open = new();
    private readonly HashSet<uint> _carried = new();
    private readonly Dictionary<uint, ItemAppraisal> _appraisals = new();
    private readonly List<(EquipMask, WorldObject)> _equipped = new();

    public int FreeSlots { get; set; } = 50;
    public Dictionary<uint, string> SpellNames { get; } = new();

    /// <summary>Puts an item in a container (not yet listed to the client unless the container is open).</summary>
    public WorldObject AddToContainer(uint container, WorldObject item)
    {
        item.ContainerId = container;
        item.Position = null;
        Add(item);
        if (!_containers.TryGetValue(container, out var list)) _containers[container] = list = new();
        list.Add(item.Guid);
        return item;
    }

    /// <summary>The server's ViewContents: the container is now open.</summary>
    public void Open(uint container) => _open.Add(container);

    /// <summary>An item now in the main pack (picked up, or carried from the start).</summary>
    public void PutInPack(uint item)
    {
        foreach (var list in _containers.Values) list.Remove(item);
        _carried.Add(item);
        if (Find(item) is { } o) { o.ContainerId = Me; o.Position = null; }
    }

    public WorldObject Carry(WorldObject item)
    {
        Add(item);
        PutInPack(item.Guid);
        return item;
    }

    public void Equip(WorldObject item, EquipMask slot)
    {
        Add(item);
        _carried.Add(item.Guid);
        _equipped.Add((slot, item));
    }

    /// <summary>The item was destroyed (salvaged, used up).</summary>
    public void Destroy(uint item)
    {
        _carried.Remove(item);
        foreach (var list in _containers.Values) list.Remove(item);
        Remove(item);
    }

    /// <summary>The server's IdentifyObjectResponse.</summary>
    public void RaiseAppraisal(ItemAppraisal a)
    {
        _appraisals[a.Guid] = a;
        LootAppraised?.Invoke(a);
    }

    public ItemAppraisal? LootAppraisal(uint guid) => _appraisals.GetValueOrDefault(guid);
    public event Action<ItemAppraisal>? LootAppraised;
    public bool LootIsOpen(uint container) => _open.Contains(container);
    public IReadOnlyList<WorldObject> LootItemsIn(uint container) =>
        _open.Contains(container) && _containers.TryGetValue(container, out var list) ? list.Select(g => Find(g)!).Where(o => o is not null).ToList() : new();
    public void LootClose(uint container) { _open.Remove(container); Sent.Add($"Close {container:X}"); }
    public IReadOnlyList<WorldObject> LootCarried() => _carried.Select(Find).Where(o => o is not null).Select(o => o!).ToList();
    public bool LootIsCarried(uint item) => _carried.Contains(item);
    public IReadOnlyList<(EquipMask Location, WorldObject Item)> LootEquipped => _equipped.Where(e => _carried.Contains(e.Item2.Guid)).ToList();
    public int LootFreeSlots => FreeSlots;
    public void LootSalvage(uint ust, IReadOnlyList<uint> items) => Sent.Add($"Salvage {ust:X} {string.Join(",", items.Select(i => i.ToString("X")))}");
    public string? LootSpellName(uint spellId) => SpellNames.GetValueOrDefault(spellId);
}
