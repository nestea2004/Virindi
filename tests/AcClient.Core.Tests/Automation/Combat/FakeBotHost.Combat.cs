using AcClient.Core.Automation.Combat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Automation;

public sealed partial class FakeBotHost
{
    /// <summary>The stance the "server" reports; tests change it to answer a mode change.</summary>
    public uint CombatStance { get; set; } = CombatStances.NonCombat;

    public IReadOnlyList<WorldObject> CombatCarried => Objects.Where(o => o.ContainerId == Me || o.WielderId == Me).ToList();

    public IReadOnlyDictionary<uint, SpellInfo>? CombatSpellTable { get; set; }
}
