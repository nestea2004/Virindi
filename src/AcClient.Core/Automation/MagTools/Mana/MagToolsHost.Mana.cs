using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation;

/// <summary>What Mag-Tools' mana tracker needs of the game: the worn items and their appraisals.</summary>
public partial interface IBotHost
{
    /// <summary>What the player wears and wields, with the slots each takes.</summary>
    IReadOnlyList<(EquipMask Location, WorldObject Item)> MagToolsEquipped { get; }

    /// <summary>The item's latest appraisal (its mana, mana rate and spells), or null.</summary>
    ItemAppraisal? MagToolsAppraisal(uint guid);

    /// <summary>An appraisal arrived (on the engine's thread).</summary>
    event Action<ItemAppraisal>? MagToolsAppraised;
}

public sealed partial class GameClientBotHost
{
    public IReadOnlyList<(EquipMask Location, WorldObject Item)> MagToolsEquipped => Client.Inventory.Equipped;

    public ItemAppraisal? MagToolsAppraisal(uint guid) => Client.Appraisals.TryGetValue(guid, out var a) ? a : null;

    private Action<ItemAppraisal>? _magToolsAppraised;
    private bool _magToolsAppraisedHooked;

    public event Action<ItemAppraisal>? MagToolsAppraised
    {
        add
        {
            if (!_magToolsAppraisedHooked)
            {
                _magToolsAppraisedHooked = true;
                Client.Appraised += a => Post(() => _magToolsAppraised?.Invoke(a));
            }
            _magToolsAppraised += value;
        }
        remove => _magToolsAppraised -= value;
    }
}
