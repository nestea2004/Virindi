using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation;

/// <summary>What looting, salvaging and fletching need of the game beyond the shared host.</summary>
public partial interface IBotHost
{
    /// <summary>The latest appraisal of an object, or null if it was never appraised.</summary>
    ItemAppraisal? LootAppraisal(uint guid);

    /// <summary>An appraisal (IdentifyObjectResponse) arrived.</summary>
    event Action<ItemAppraisal>? LootAppraised;

    /// <summary>Whether a ground container (a corpse, a chest) is open: the server listed its contents.</summary>
    bool LootIsOpen(uint container);

    /// <summary>The items in a container's grid (an open corpse, the main pack, a side pack).</summary>
    IReadOnlyList<WorldObject> LootItemsIn(uint container);

    /// <summary>Stops looking into a ground container.</summary>
    void LootClose(uint container);

    /// <summary>Everything carried (main pack, side packs and their contents) and worn.</summary>
    IReadOnlyList<WorldObject> LootCarried();

    /// <summary>Whether the player has the item (in a pack or worn).</summary>
    bool LootIsCarried(uint item);

    /// <summary>The worn and wielded items.</summary>
    IReadOnlyList<(EquipMask Location, WorldObject Item)> LootEquipped { get; }

    /// <summary>Empty item slots in the main pack and every side pack together.</summary>
    int LootFreeSlots { get; }

    /// <summary>Salvages <paramref name="items"/> with the Ust <paramref name="ust"/> (the salvage panel's Salvage button).</summary>
    void LootSalvage(uint ust, IReadOnlyList<uint> items);

    /// <summary>A spell's name from the spell table, or null when unknown.</summary>
    string? LootSpellName(uint spellId);
}

public sealed partial class GameClientBotHost
{
    /// <summary>
    /// Where spell names come from (the portal dat's spell table, which the core does not load):
    /// set by the front end. Null: spell names are unknown, so filters on spell names don't match.
    /// </summary>
    public Func<uint, string?>? LootSpellNames { get; set; }

    /// <summary>ACE's CreateTinkeringTool game action: the salvage panel's Salvage button.</summary>
    public const uint SalvageAction = 0x027D;

    public ItemAppraisal? LootAppraisal(uint guid) => Client.Appraisals.TryGetValue(guid, out var a) ? a : null;

    private Action<ItemAppraisal>? _lootAppraised;
    private bool _lootAppraisedHooked;

    public event Action<ItemAppraisal>? LootAppraised
    {
        add
        {
            if (!_lootAppraisedHooked)
            {
                _lootAppraisedHooked = true;
                Client.Appraised += a => Post(() => _lootAppraised?.Invoke(a));
            }
            _lootAppraised += value;
        }
        remove => _lootAppraised -= value;
    }

    public bool LootIsOpen(uint container) => Client.Inventory.OpenContainers.Any(c => c.Guid == container);
    public IReadOnlyList<WorldObject> LootItemsIn(uint container) => Client.Inventory.ItemsOf(container);
    public void LootClose(uint container) => Client.CloseContainer(container);
    public IReadOnlyList<WorldObject> LootCarried() => Client.Inventory.AllCarried();
    public bool LootIsCarried(uint item) => Client.Inventory.IsCarried(item);
    public IReadOnlyList<(EquipMask Location, WorldObject Item)> LootEquipped => Client.Inventory.Equipped;
    public int LootFreeSlots => Client.Inventory.TotalFreeSlots;

    public void LootSalvage(uint ust, IReadOnlyList<uint> items)
    {
        if (items.Count == 0) return;
        Client.SendAction(seq => ClientMessages.GameAction(seq, (GameActionType)SalvageAction, w =>
        {
            w.Write(ust);
            w.Write((uint)items.Count);
            foreach (uint item in items) w.Write(item);
        }));
    }

    /// <summary>The spell table the driver gives the combat modules, else <see cref="LootSpellNames"/>.</summary>
    public string? LootSpellName(uint spellId) =>
        CombatSpellTable is { } table && table.TryGetValue(spellId, out var spell) ? spell.Name : LootSpellNames?.Invoke(spellId);
}
