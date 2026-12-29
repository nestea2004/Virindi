using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

/// <summary>Level IX spells a server adds: a level VIII's formula and power, and a name ending in IX.</summary>
public class LevelNineTests
{
    private const uint Str9 = 9001;

    private static (BuffsTestKit Kit, RebuffModule Rebuff) Make()
    {
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        rebuff.Settings.Buffs = ["Strength Self"];
        rebuff.Settings.RebuffOnStart = false;
        kit.Host.SpellTable[Str9] = Spell(Str9, "Strength Self IX", MagicSchool.Creature, 1, 9,
            SpellFlags.SelfTargeted | SpellFlags.Beneficial, 0x10, power: 400);
        kit.Host.Spellbook.Reset(kit.Host.SpellTable.Keys, []);
        return (kit, rebuff);
    }

    [Theory]
    [InlineData("Strength Self IX", 193u, 400u, 9)]
    [InlineData("Aura of Defender Self IX", 193u, 350u, 9)]
    [InlineData("Incantation of Strength Self", 193u, 400u, 8)]
    [InlineData("Sigil of Fury IX", 6u, 9u, 6)] // a rank, not a level
    public void Reads_the_level(string name, uint scarab, uint power, int level) =>
        Assert.Equal(level, SpellTable.LevelOf(name, new[] { scarab, 64u }, power));

    [Fact]
    public void The_top_setting_allows_level_nine_and_a_lower_one_does_not()
    {
        var (kit, rebuff) = Make();
        Assert.Equal(Str9, rebuff.StatusOf(kit.Engine.Context, "Strength Self").Spell!.Id);
        rebuff.Settings.BuffsSpellsLevel = 7;
        Assert.Equal(Str7, rebuff.StatusOf(kit.Engine.Context, "Strength Self").Spell!.Id);
    }

    [Fact]
    public void An_active_level_eight_is_upgraded_and_a_level_nine_is_kept()
    {
        var (kit, _) = Make();
        kit.Buff(Str8, 3600);
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { Str9 }, kit.Casts());

        (kit, _) = Make();
        kit.Buff(Str9, 3600);
        kit.Start();
        kit.Tick();
        Assert.Empty(kit.Casts());
    }

    [Fact]
    public void Attacks_use_level_nine_and_its_arc_does_not_rename_the_old_bolts()
    {
        SpellInfo War(uint id, string name, int level) =>
            Spell(id, name, MagicSchool.War, 121, level, SpellFlags.Projectile, 0x10, SpellType.Projectile, 400);
        var spells = new[] { War(9065, "Flame Arc IX", 9), War(9051, "Flame Bolt IX", 9), War(4439, "Incantation of Flame Bolt", 8), War(2128, "Ilservian's Flame", 7), War(27, "Flame Bolt I", 1) };
        var catalog = new AcClient.Core.Automation.Combat.SpellCatalog(spells.ToDictionary(s => s.Id));
        Assert.Equal(9051u, catalog.BestAttack(WarShape.Bolt, DamageElement.Fire, 8, _ => true)!.Id);
        Assert.Equal(9065u, catalog.BestAttack(WarShape.Arc, DamageElement.Fire, 8, _ => true)!.Id);
        Assert.Equal(2128u, catalog.BestAttack(WarShape.Bolt, DamageElement.Fire, 7, _ => true)!.Id);
    }
}
