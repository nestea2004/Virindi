using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation.VTank;

public class ExtendedSettingsTests(ITestOutputHelper output)
{
    private static readonly DateTime Start = new(2026, 12, 1);

    [Fact]
    public void All_advertised_options_are_readable_and_have_unique_names()
    {
        var ctx = new BotEngine(new FakeBotHost()).Context;
        var options = MetaOptions.Supported.ToList();
        Assert.Equal(options.Count, options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var k in options)
            Assert.True(MetaOptions.Get(ctx, k) is not null, $"Missing {k}");
        output.WriteLine($"Supported option names {options.Count}");
    }

    [Theory]
    [InlineData("0", 1, 1)] // the buff list as it is: Fire only
    [InlineData("2", 7, 7)] // VTank's All, what its profiles usually hold
    [InlineData("3", 0, 0)]
    [InlineData("5", 3, 3)]
    [InlineData("7", 4, 5)] // ALFC for protections, BPSAC for banes
    [InlineData("8", 5, 4)]
    public void Buff_profiles_use_VTanks_numbers(string value, int prots, int banes)
    {
        string portal = TestDats.File("client_portal.dat");
        if (!File.Exists(portal)) return;
        using var dat = new AcClient.Core.Dat.DatDatabase(portal);
        var host = new FakeBotHost { SpellTable = AcClient.Core.Dat.Spells.SpellTable.Load(dat)!.Spells.ToDictionary() };
        foreach (var s in host.SpellTable.Values)
            if (System.Text.RegularExpressions.Regex.IsMatch(s.Name, @"^\w+ (Protection Self|Bane) I$")) host.Spellbook.Learn(s.Id);
        var engine = new BotEngine(host);
        engine.Tick(new DateTime(2026, 1, 1));
        var module = engine.Module<RebuffModule>();
        module.Settings.Buffs = ["Fire Protection Self", "Flame Bane"];
        Assert.True(MetaOptions.Set(engine.Context, "BuffProfile_Prots", value));
        Assert.True(MetaOptions.Set(engine.Context, "BuffProfile_Banes", value));
        var list = module.Ordered().ToList();
        Assert.Equal((prots, banes), (list.Count(b => b.Contains("Protection")), list.Count(b => b.Contains("Bane"))));
    }

    [Fact]
    public void Options_update_modules_persist_and_reject_bad_values()
    {
        var engine = new BotEngine(new FakeBotHost());
        var ctx = engine.Context;
        var meta = engine.Module<MetaModule>();
        meta.Vt(ctx, "opt set Recharge-Helper-Mana 39");
        meta.Vt(ctx, "opt set StaminaToHealthMultiplier 0.5");
        meta.Vt(ctx, "opt set PetCustomRange 0.0625");
        meta.Vt(ctx, "opt set BuffProfile-Prots BPS");
        meta.Vt(ctx, "opt set SpellDiffExcessThreshold-Buff -30");
        Assert.False(MetaOptions.Set(ctx, "PetMonsterDensity", "1.5"));
        Assert.False(MetaOptions.Set(ctx, "BuffProfile-Prots", "bad"));
        Assert.False(MetaOptions.Set(ctx, "Recharge-Helper-Mana", "101"));
        engine.Load(BotProfile.FromJson(engine.Save().ToJson()));
        Assert.Equal(39, engine.Module<FellowHealModule>().Settings.FellowManaThreshold);
        Assert.Equal(.5, engine.Module<HealingModule>().Settings.StaminaToHealthMultiplier);
        Assert.Equal(15, engine.Module<MaintenanceModule>().Settings.PetCustomRange);
        Assert.Equal("BPS", engine.Module<RebuffModule>().Settings.CustomProts);
        Assert.Equal(-30, engine.Module<RebuffModule>().Settings.SpellDifficultyMargin);
    }

    [Fact]
    public void Pack_actions_require_opt_in_and_respect_capacity()
    {
        var host = new FakeBotHost();
        var module = new MaintenanceModule();
        var engine = new BotEngine(host, [module, new PackCareModule()]);
        for (uint id = 1; id <= 2; id++)
            host.Carry(new WorldObject(id) { Name = "Arrow", Details = { MaxStackSize = 100, StackSize = 80 } });
        engine.Start();
        engine.Tick(Start);
        Assert.Empty(host.Sent);
        module.Settings.AutoStack = true;
        engine.Tick(Start.AddSeconds(1));
        Assert.Single(host.Sent);
        Assert.EndsWith("x20", host.Sent.Single());
        module.Settings.AutoStack = false;
        module.Settings.AutoCram = true;
        host.SidePacks.Add(host.Carry(new WorldObject(3) { Type = ItemType.Container }));
        host.PackFreeSlots[3] = 0;
        engine.Tick(Start.AddSeconds(3));
        Assert.Single(host.Sent);
        host.PackFreeSlots[3] = 1;
        engine.Tick(Start.AddSeconds(6));
        Assert.Contains(host.Sent, s => s.StartsWith("Move ") && s.EndsWith(" to 3"));
    }

    [Fact]
    public void Mana_when_stopped_only_refills_and_never_drains()
    {
        var host = new FakeBotHost();
        var mana = new ManaModule();
        var engine = new BotEngine(host, [mana]);
        host.Carry(new WorldObject(10) { Name = "Great Mana Charge" });
        mana.SetLowManaCheck();
        engine.Tick(Start);
        Assert.Empty(host.Sent);
        mana.Settings.ManaChargesWhenOff = true;
        engine.Tick(Start.AddSeconds(1));
        Assert.Contains("UseWith A 50000001", host.Sent);
        host.RaiseUseDone();
        Assert.False(mana.NeedManaCharge);
        engine.Start();
        engine.Pause();
        mana.SetLowManaCheck();
        engine.Tick(Start.AddSeconds(10));
        Assert.Single(host.Sent);
    }

    [Fact]
    public void Summoning_requires_named_device_density_and_range()
    {
        var host = new FakeBotHost();
        var gear = new MaintenanceModule();
        var combat = new CombatModule();
        var ctx = new BotEngine(host, [gear, combat]).Context;
        combat.Settings.Enabled = combat.Settings.AttackAny = true;
        gear.Settings.SummonPets = true;
        gear.Settings.PetRangeMode = 1;
        gear.Settings.PetCustomRange = 15;
        gear.Settings.PetMonsterDensity = 2;
        host.Carry(new WorldObject(4) { Name = "Summoner" });
        gear.Settings.PetDevices.Add("Summoner");
        host.Add(new WorldObject(5) { Type = ItemType.Creature, Name = "Drudge", Position = host.Player!.Position,
            DescriptionFlags = ObjectDescriptionFlags.Attackable });
        ctx.Engine.Start();
        ctx.Engine.Tick(Start);
        Assert.DoesNotContain("Use 4", host.Sent);
        ctx.Engine.Stop();
        ctx.Engine.Tick(Start.AddSeconds(10));
        gear.Settings.PetMonsterDensity = 1;
        ctx.Release();
        Assert.True(gear.WantsControl(ctx));
        gear.Tick(ctx);
        Assert.Contains("Use 4", host.Sent);
    }

    [Fact]
    public void Installed_profiles_report_coverage_on_the_full_engine()
    {
        int read = 0, settings = 0, rules = 0;
        var skipped = new HashSet<string>();
        foreach (var root in new[] { @"C:\Turbine\Plugins\VirindiTank", @"C:\Turbine\Plugins-Dev\VirindiTank" })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var path in Directory.EnumerateFiles(root, "*.usd"))
            {
                var engine = new BotEngine(new FakeBotHost());
                var report = VTankCharacterProfile.Load(path).Apply(engine.Context);
                settings += report.Settings;
                skipped.UnionWith(report.Skipped);
                var count = engine.Module<HealingModule>().Settings.RechargeRules.Count;
                rules += count;
                engine.Load(BotProfile.FromJson(engine.Save().ToJson()));
                Assert.Equal(count, engine.Module<HealingModule>().Settings.RechargeRules.Count);
                read++;
            }
        }
        output.WriteLine($"Profiles {read}, settings {settings}, recharge rows {rules}, skipped [{string.Join(", ", skipped)}]");
    }
}
