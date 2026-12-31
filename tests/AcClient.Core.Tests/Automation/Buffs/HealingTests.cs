using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Messages;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class HealingTests
{
    private static (BuffsTestKit Kit, HealingModule Heal) Make()
    {
        var heal = new HealingModule();
        var kit = new BuffsTestKit(heal);
        kit.Start();
        return (kit, heal);
    }

    [Fact]
    public void Does_nothing_above_the_threshold()
    {
        var (kit, _) = Make();
        kit.SetVitals(51, 100, 100);
        kit.Tick(4);
        Assert.Empty(kit.Host.Sent);
        Assert.Equal(MacroState.Idle, kit.Engine.State);
    }

    [Fact]
    public void Casts_the_best_heal_self_up_to_the_heal_level_at_the_threshold()
    {
        var (kit, heal) = Make();
        kit.SetVitals(50, 100, 100);
        kit.Tick();
        Assert.Equal(MacroState.Healing, kit.Engine.State);
        Assert.Equal($"Cast {HealSelf7} on {FakeBotHost.Me:X}", kit.Host.Sent.Single());

        // Capped lower: Heal Self VI.
        var (kit2, heal2) = Make();
        heal2.Settings.HealSpellsLevel = 6;
        kit2.SetVitals(40, 100, 100);
        kit2.Tick();
        Assert.Equal(new[] { HealSelf6 }, kit2.Casts());
    }

    [Fact]
    public void Waits_for_the_server_before_healing_again_and_stops_when_healed()
    {
        var (kit, _) = Make();
        kit.SetVitals(30 + 1, 100, 100);
        kit.Tick();
        kit.Tick(6);
        Assert.Single(kit.Casts()); // nothing more until the answer

        kit.Host.ServerSays($"You cast Adja's Intervention on yourself and restore 10 points of your health.");
        kit.Host.RaiseUseDone(0);
        kit.Tick(2);
        Assert.Equal(2, kit.Casts().Count); // still low: heals again

        kit.Host.RaiseUseDone(0);
        kit.SetVitals(90, 100, 100);
        kit.Tick(2);
        Assert.Equal(2, kit.Casts().Count);
        Assert.Equal(MacroState.Idle, kit.Engine.State);
    }

    [Fact]
    public void A_fizzle_is_retried()
    {
        var (kit, _) = Make();
        kit.SetVitals(40, 100, 100);
        kit.Tick();
        kit.Host.ServerSays("Your spell fizzled.");
        kit.Host.RaiseUseDone(0x0402);
        kit.Tick(2);
        Assert.Equal(new[] { HealSelf7, HealSelf7 }, kit.Casts());
    }

    [Fact]
    public void Out_of_magic_stance_it_applies_a_kit_in_peace()
    {
        var (kit, _) = Make();
        kit.Host.Stance = CombatMode.Melee;
        kit.Carry(0x700, "Treated Healing Kit");
        kit.SetVitals(40, 100, 100);
        kit.Tick();
        Assert.Equal("CombatMode NonCombat", kit.Host.Sent.Single());

        kit.Host.Stance = CombatMode.NonCombat;
        kit.Tick(8);
        Assert.Equal($"UseWith 700 {FakeBotHost.Me:X}", kit.Host.Sent.Last());
    }

    [Fact]
    public void At_critical_health_out_of_magic_it_drinks_an_emergency_potion()
    {
        var (kit, _) = Make();
        kit.Host.Stance = CombatMode.NonCombat;
        kit.Carry(0x700, "Healing Kit");
        kit.Carry(0x701, "Health Elixir");
        kit.SetVitals(20, 100, 100);
        kit.Tick();
        Assert.Equal("Use 701", kit.Host.Sent.Single());
    }

    [Fact]
    public void At_critical_health_in_magic_it_casts_a_quick_stamina_to_health()
    {
        var (kit, _) = Make();
        kit.SetVitals(25, 100, 100);
        kit.Tick();
        Assert.Equal(new[] { S2H3 }, kit.Casts());
    }

    [Fact]
    public void With_too_little_mana_it_turns_stamina_into_mana_first()
    {
        var (kit, _) = Make();
        kit.SetVitals(40, 100, 25);
        kit.Tick();
        Assert.Equal(new[] { S2M3 }, kit.Casts());
    }

    [Fact]
    public void Asks_for_magic_stance_before_casting()
    {
        var (kit, heal) = Make();
        heal.Settings.UseHealingKits = false;
        heal.Settings.UseEmergItem = false;
        kit.Host.Stance = CombatMode.Melee;
        kit.SetVitals(40, 100, 100);
        kit.Tick();
        Assert.Equal("CombatMode Magic", kit.Host.Sent.Single());
        kit.Host.Stance = CombatMode.Magic;
        kit.Tick(8);
        Assert.Equal(new[] { HealSelf7 }, kit.Casts());
    }

    [Fact]
    public void A_heal_interrupting_a_rebuff_takes_the_turn_and_heals_as_soon_as_the_buff_ends()
    {
        var heal = new HealingModule();
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(heal, rebuff);
        rebuff.Settings.Buffs = ["Strength Self"];
        rebuff.Settings.RebuffOnStart = false;
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { Str8 }, kit.Casts());
        kit.SetVitals(40, 100, 100);
        kit.Tick();
        Assert.Equal(MacroState.Healing, kit.Engine.State);
        Assert.True(kit.Engine.Context.Busy && !SpellQueue.For(kit.Engine.Context).Awaiting); // held for the buff still being cast
        kit.Host.RaiseUseDone(0); // until then the server would refuse the heal as busy
        kit.Tick();
        Assert.Equal(new[] { Str8, HealSelf7 }, kit.Casts());
    }
}
