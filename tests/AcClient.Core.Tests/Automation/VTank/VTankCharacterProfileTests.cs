using System.Text;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using Xunit;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation.VTank;

public class VTankCharacterProfileTests(ITestOutputHelper output)
{
    private const string Sample = """
        3
        Settings
        2
        Setting
        Value
        y
        n
        7
        s
        attackdistance
        d
        0.104166666666667
        s
        EnableCombat
        b
        False
        s
        LootOnlyRareCorpses
        b
        True
        s
        Recharge-Norm-HitP
        i
        73
        s
        Recharge-Norm-Stam
        i
        42
        s
        NavCloseStopRange
        d
        0.00625
        s
        Unsupported
        TABLE
        1
        Handler
        n
        0
        AssistItems
        2
        Object
        Type
        n
        n
        1
        s
        Handy Healing Kit
        i
        0
        MyMonsters
        5
        MonsterName
        AttackPriority
        DamageType
        Attack
        Streak
        y
        n
        n
        n
        n
        2
        s
        <DEFAULT>
        i
        1
        i
        8
        b
        True
        b
        True
        s
        Virindi Profatrix
        i
        3
        i
        6
        b
        False
        b
        False
        """;

    private static BotEngine Engine() => new(new FakeBotHost(), [
        new CombatModule(), new LootModule(), new HealingModule(), new RestamModule(),
        new RebuffModule(), new ManaModule(), new NavModule(), new MetaModule()]);

    [Fact]
    public void Imports_native_units_and_monster_exclusions_without_replacing_the_loadout()
    {
        var ctx = Engine().Context;
        var combat = ctx.Module<CombatModule>().Settings;
        combat.WeaponGuid = 123;
        var report = VTankCharacterProfile.Parse(Encoding.UTF8.GetBytes(Sample)).Apply(ctx);
        Assert.Contains("Unsupported", report.Skipped);
        Assert.False(combat.Enabled);
        Assert.Equal(25, combat.MageRadius, 4);
        Assert.Equal(123u, combat.WeaponGuid);
        Assert.Equal(1.5f, ctx.Module<NavModule>().Settings.WaypointHitRadius);
        Assert.Equal(73, ctx.Module<HealingModule>().Settings.MinHealthThreshold);
        Assert.Equal(42, ctx.Module<RestamModule>().Settings.MinStamThreshold);
        Assert.True(ctx.Module<LootModule>().Settings.LootOnlyRareCorpses);
        Assert.Equal("Handy Healing Kit", Assert.Single(ctx.Module<HealingModule>().Settings.HealItems));
        Assert.True(combat.Monsters[0].UseDefaultDamage);
        Assert.True(combat.Monsters[1].NeverAttack);
        Assert.Equal(DamageElement.Fire, combat.Monsters[1].Element);
    }

    [Fact]
    public void Meta_settings_load_resolves_usd_in_the_meta_folder()
    {
        var ctx = Engine().Context;
        var folder = Directory.CreateTempSubdirectory("lifetank-usd-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "Sample File.usd"), Sample);
            var meta = ctx.Module<MetaModule>();
            meta.Settings.Folder = folder.FullName;
            meta.Vt(ctx, "settings load Sample File");
            Assert.Equal(73, ctx.Module<HealingModule>().Settings.MinHealthThreshold);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void Commands_and_profiles_share_units_and_priority_options()
    {
        var ctx = Engine().Context;
        var meta = ctx.Module<MetaModule>();
        var nav = ctx.Module<NavModule>();
        var combat = ctx.Module<CombatModule>();
        meta.Vt(ctx, "opt set AttackDistance .1");
        Assert.Equal(24, combat.Settings.MageRadius);
        Assert.Equal("0.1", MetaOptions.Get(ctx, "AttackDistance"));
        meta.Vt(ctx, "opt set NavCloseStopRange .00625");
        Assert.Equal(1.5f, nav.Settings.WaypointHitRadius);
        meta.Vt(ctx, "opt set DoorOpenRange .011");
        Assert.Equal(2.64, nav.Settings.DoorOpenRange, 4);
        Assert.True(nav.Priority < combat.Priority);
        meta.Vt(ctx, "opt set NavPriorityBoost true");
        Assert.True(nav.Priority > combat.Priority);
        Assert.False(meta.SetOption(ctx, "AttackDistance", "NaN"));
        Assert.Equal(24, combat.Settings.MageRadius);
    }

    [Fact]
    public void Rejects_impossible_table_dimensions_and_excessive_nesting()
    {
        Assert.Throws<MetaFormatException>(() => new MetaReader("0\n2147483647"u8.ToArray()).ReadTable());
        string deep = string.Concat(Enumerable.Repeat("1\nx\nn\n1\nTABLE\n", 70)) + "0\n0";
        Assert.Throws<MetaFormatException>(() => new MetaReader(Encoding.UTF8.GetBytes(deep)).ReadTable());
    }

    [Fact]
    public void Bad_rows_do_not_apply_earlier_options()
    {
        var ctx = Engine().Context;
        Assert.Throws<FormatException>(() => VTankCharacterProfile.Parse(
            Encoding.UTF8.GetBytes(Sample.Replace("Virindi Profatrix", ""))).Apply(ctx));
        Assert.True(ctx.Module<CombatModule>().Settings.Enabled);
        Assert.Throws<MetaFormatException>(() => VTankCharacterProfile.Parse(Encoding.UTF8.GetBytes(Sample[..^10])));
    }

    [Fact]
    public void Installed_character_profiles_load_when_available()
    {
        int read = 0;
        foreach (string root in new[] { @"C:\Turbine\Plugins\VirindiTank", @"C:\Turbine\Plugins-Dev\VirindiTank" })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*.usd"))
            {
                var report = VTankCharacterProfile.Load(file).Apply(Engine().Context);
                output.WriteLine($"{Path.GetFileName(file)}: {report.Summary}");
                read++;
            }
        }
        output.WriteLine($"Read {read} local .usd files.");
    }
}
