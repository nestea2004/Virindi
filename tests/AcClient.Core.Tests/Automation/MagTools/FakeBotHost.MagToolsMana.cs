using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Automation;

public sealed partial class FakeBotHost
{
    /// <summary>What the Mag-Tools mana tracker sees worn.</summary>
    public List<(EquipMask Location, WorldObject Item)> MagWorn { get; } = new();
    public Dictionary<uint, ItemAppraisal> MagAppraisals { get; } = new();

    public IReadOnlyList<(EquipMask Location, WorldObject Item)> MagToolsEquipped => MagWorn;
    public ItemAppraisal? MagToolsAppraisal(uint guid) => MagAppraisals.GetValueOrDefault(guid);
    public event Action<ItemAppraisal>? MagToolsAppraised;

    /// <summary>The server's appraisal of a worn item arrives.</summary>
    public void MagAppraise(ItemAppraisal a)
    {
        MagAppraisals[a.Guid] = a;
        MagToolsAppraised?.Invoke(a);
    }
}
