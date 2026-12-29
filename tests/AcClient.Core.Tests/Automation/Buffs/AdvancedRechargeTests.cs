using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Social;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class AdvancedRechargeTests
{
    private static MetaTable Table(params (int Vital, string Method, int Min, int Max, int Stance)[] rows)
    {
        var t = new MetaTable();
        t.Columns.AddRange(["Vital", "HandlerString", "MinPercent", "MaxPercent", "Stance"]);
        foreach (var (vital, method, min, max, stance) in rows)
            t.Rows.Add([MetaValue.Of(vital), MetaValue.Of(method), MetaValue.Of(min), MetaValue.Of(max), MetaValue.Of(stance)]);
        return t;
    }

    private static BuffsTestKit Game(MetaTable table)
    {
        var kit = new BuffsTestKit(new HealingModule(), new RestamModule());
        Assert.True(AdvancedRecharge.Import(kit.Engine.Context, table));
        kit.Start();
        return kit;
    }

    [Theory]
    [InlineData(1, "Unknown", 0, 100, 1)]
    [InlineData(1, "Regular Spell", 40, 15, 1)]
    [InlineData(1, "Kit Recharge", 0, 101, 1)]
    [InlineData(3, "Stamina to Health", 0, 100, 1)]
    [InlineData(2, "Regular Spell", 0, 100, 3)]
    public void Malformed_table_does_not_replace_active_rules(int vital, string method, int min, int max, int stance)
    {
        var game = Game(Table((1, "Regular Spell", 0, 100, 1)));
        Assert.False(AdvancedRecharge.Import(game.Engine.Context, Table((1, "Kit Recharge", 0, 100, 1), (vital, method, min, max, stance))));
        game.SetVitals(40, 100, 100);
        game.Tick();
        Assert.Equal(HealSelf7, Assert.Single(game.Casts()));
    }

    [Theory]
    [InlineData(15, CombatMode.Magic, "Use A")]
    [InlineData(16, CombatMode.Magic, "UseWith B")]
    [InlineData(15, CombatMode.Melee, "UseWith B")]
    public void Imported_order_respects_health_bands_and_stance(uint health, CombatMode mode, string expected)
    {
        var game = Game(Table((1, "Recharge With Food", 0, 15, 1), (1, "Kit Recharge", 0, 100, 1), (1, "Kit Recharge", 0, 100, 2)));
        game.Engine.Context.Module<HealingModule>().Settings.UsePeaceHeal = false;
        game.Host.Stance = mode;
        game.Carry(10, "Health Elixir");
        game.Carry(11, "Treated Healing Kit");
        game.SetVitals(health, 100, 100);
        game.Tick();
        Assert.StartsWith(expected, Assert.Single(game.Host.Sent));
    }

    [Theory]
    [InlineData(0.2, 100u, S2H3)]
    [InlineData(1.0, 100u, HealSelf7)]
    [InlineData(0.2, 10u, HealSelf7)]
    public void Transfer_requires_available_stamina_and_relative_strength(double multiplier, uint stamina, uint expected)
    {
        var game = Game(Table((1, "Stamina to Health", 0, 100, 1), (1, "Regular Spell", 0, 100, 1)));
        game.Engine.Context.Module<HealingModule>().Settings.StaminaToHealthMultiplier = multiplier;
        game.SetVitals(40, stamina, 95);
        game.Tick();
        Assert.Equal(expected, Assert.Single(game.Casts()));
    }

    [Fact]
    public void Successful_item_without_improvement_falls_through_after_settling()
    {
        var game = Game(Table((1, "Recharge With Food", 0, 100, 1), (1, "Regular Spell", 0, 100, 1)));
        game.Carry(10, "Health Elixir");
        game.SetVitals(30, 100, 100);
        game.Tick();
        game.Host.RaiseUseDone(0);
        game.Tick(7);
        Assert.Equal(HealSelf7, Assert.Single(game.Casts()));
        Assert.Single(game.Host.Sent, s => s.StartsWith("Use "));
    }

    [Fact]
    public void Stop_when_out_of_kits_is_respected_with_imported_rules()
    {
        var game = Game(Table((1, "Kit Recharge", 0, 100, 1), (1, "Regular Spell", 0, 100, 1)));
        game.Engine.Context.Module<HealingModule>().Settings.StopOnNoKits = true;
        game.SetVitals(40, 100, 100);
        game.Tick();
        Assert.False(game.Engine.Running);
        Assert.Empty(game.Casts());
    }

    [Fact]
    public void Refused_item_is_skipped_and_next_handler_runs()
    {
        var game = Game(Table((1, "Recharge With Food", 0, 100, 1), (1, "Regular Spell", 0, 100, 1)));
        game.Carry(10, "Health Elixir");
        game.SetVitals(30, 100, 100);
        game.Tick();
        Assert.Equal("Use A", Assert.Single(game.Host.Sent));
        game.Host.RaiseUseDone(1);
        game.Tick(2);
        Assert.Equal(HealSelf7, Assert.Single(game.Casts()));
    }

    [Fact]
    public void Kits_are_skipped_in_magic_when_disabled_and_at_unknown_skill_with_a_minimum()
    {
        foreach (bool allowKits in new[] { false, true })
        {
            var game = Game(Table((1, "Kit Recharge", 0, 100, 1), (1, "Regular Spell", 0, 100, 1)));
            var settings = game.Engine.Context.Module<HealingModule>().Settings;
            settings.UseKitsInMagicMode = allowKits;
            settings.MinimumHealKitSuccessChance = allowKits ? 50 : 0;
            game.Carry(11, "Healing Kit");
            game.SetVitals(40, 100, 100);
            game.Tick();
            Assert.Equal(HealSelf7, Assert.Single(game.Casts()));
        }
    }

    [Fact]
    public void Stamina_kit_then_food_in_profile_order_and_no_repeats_while_waiting()
    {
        var game = Game(Table((2, "Kit Recharge", 0, 100, 1), (2, "Recharge With Food", 0, 100, 1)));
        game.Engine.Context.Module<HealingModule>().Settings.UsePeaceHeal = false;
        game.Carry(11, "Eternal Stamina Kit");
        game.Carry(12, "Stamina Potion");
        game.SetVitals(90, 30, 100);
        game.Tick(4);
        Assert.StartsWith("UseWith B", Assert.Single(game.Host.Sent));
        game.Host.RaiseUseDone(1);
        game.Tick(2);
        Assert.Equal("Use C", game.Host.Sent.Last());
    }

    [Fact]
    public void Idle_mana_top_up_stops_above_threshold_and_never_at_full()
    {
        var game = Game(Table((3, "Regular Spell", 0, 100, 1)));
        var settings = game.Engine.Context.Module<RestamModule>().Settings;
        settings.NoTargetManaThreshold = 90;
        settings.MinManaThreshold = 20;
        game.SetVitals(100, 100, 75);
        game.Tick();
        Assert.Equal(S2M7, Assert.Single(game.Casts()));
        game.Host.RaiseUseDone(0);
        game.SetVitals(100, 100, 91);
        game.Tick(10);
        settings.NoTargetManaThreshold = 100;
        game.SetVitals(100, 100, 100);
        game.Tick(3);
        Assert.Single(game.Casts());
    }

    [Fact]
    public void Mana_helper_casts_on_nearby_fellow_when_self_has_a_reserve()
    {
        var module = new FellowHealModule();
        var game = new BuffsTestKit(module);
        module.Settings.ManaFellow = true;
        module.Settings.FellowManaThreshold = 20;
        game.Host.SpellTable[4021] = Spell(4021, "Infuse Mana Other I", MagicSchool.Life, 93, 1, SpellFlags.Beneficial, 0x10, SpellType.Transfer);
        game.Host.Spellbook.Reset(game.Host.SpellTable.Keys, Array.Empty<IReadOnlyList<uint>>());
        game.Host.Add(new WorldObject(0x50000002) { Name = "Ally", Type = ItemType.Creature, Position = game.Host.Player!.Position });
        game.Host.Fellowship = new Fellowship("Friends", FakeBotHost.Me, true, true, false, false,
            [new Fellow(0x50000002, "Ally", 100, new Vital(100, 100), new Vital(100, 100), new Vital(10, 100), true)]);
        game.Start();
        game.SetVitals(100, 100, 45);
        game.Tick();
        Assert.Empty(game.Host.Sent);
        game.SetVitals(100, 100, 95);
        game.Tick();
        Assert.Equal("Cast 4021 on 50000002", Assert.Single(game.Host.Sent));
    }
}
