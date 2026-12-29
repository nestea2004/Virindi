using AcClient.Core.Automation.Combat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Automation;

public sealed partial class FakeBotHost
{
    /// <summary>The stance the "server" reports; tests change it to answer a mode change.</summary>
    public uint CombatStance { get; set; } = CombatStances.NonCombat;

    public IReadOnlyList<WorldObject> CombatCarried => Objects.Where(o => o.ContainerId == Me || o.WielderId == Me).ToList();

    public WorldObject? CombatEquippedAt(AcClient.Core.World.Inventory.EquipMask slot) =>
        Objects.FirstOrDefault(o => o.WielderId == Me && (o.Details.CurrentWieldedLocation & slot) != 0);

    public bool CombatIsEquipped(uint guid) => Objects.Any(o => o.Guid == guid && o.WielderId == Me);

    /// <summary>Monsters a wall hides.</summary>
    public HashSet<uint> BehindWalls { get; } = [];
    public bool InSight(WorldObject target) => !BehindWalls.Contains(target.Guid);

    public IReadOnlyDictionary<uint, SpellInfo>? CombatSpellTable { get; set; }
}
