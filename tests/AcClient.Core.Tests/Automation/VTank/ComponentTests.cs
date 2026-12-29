using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Messages;
using AcClient.Core.Tests.Automation.Buffs;
using AcClient.Core.World;
using Xunit;

namespace AcClient.Core.Tests.Automation.VTank;

public class ComponentTests
{
    [Fact]
    public void Splits_only_named_components_below_threshold_and_waits_for_inventory()
    {
        var host = new FakeBotHost();
        var module = new ComponentModule();
        var engine = new BotEngine(host, [module]);
        host.Carry(new WorldObject(1) { Name = "Pea Splitting Tool" });
        host.Carry(new WorldObject(2) { Name = "Prismatic Pea" });
        var now = engine.Now;
        engine.Start();
        module.Settings.Components.Add("Prismatic Taper");
        Assert.True(MetaOptions.Set(engine.Context, "SpellCompMin-Critical", "8"));
        engine.Tick(now);
        Assert.Empty(host.Sent);
        module.Settings.SplitPeas = true;
        engine.Tick(now.AddSeconds(2));
        Assert.Equal("UseWith 1 2", Assert.Single(host.Sent));
        engine.Tick(now.AddSeconds(4));
        host.Carry(new WorldObject(3) { Name = "Prismatic Taper", Details = { StackSize = 8 } });
        engine.Tick(now.AddSeconds(35));
        Assert.Single(host.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Recharge_bonus_only_applies_after_switching_for_a_heal(bool clear)
    {
        var heal = new HealingModule();
        var kit = new BuffsTestKit(heal);
        var ctx = kit.Engine.Context;
        Assert.True(MetaOptions.Set(ctx, "RechargeBoostAmount", "15"));
        Assert.True(MetaOptions.Set(ctx, "RechargeBoostTimeSeconds", "10"));
        heal.Settings.ClearLevelBoostFlagOnCast = clear;
        kit.Host.Stance = CombatMode.Melee;
        heal.Settings.UseHealingKits = false;
        kit.SetVitals(40, 100, 100);
        kit.Start();
        kit.Tick();
        kit.Host.Stance = CombatMode.Magic;
        kit.Advance(TimeSpan.FromSeconds(2));
        kit.Tick();
        Assert.NotEmpty(kit.Casts());
        kit.SetVitals(60, 100, 100);
        kit.Host.RaiseUseDone();
        Assert.Equal(!clear, heal.NeedHealing(kit.Host));
        kit.Advance(TimeSpan.FromSeconds(12));
        kit.Tick();
        Assert.False(heal.NeedHealing(kit.Host));
    }
}
