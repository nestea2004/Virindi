using AcClient.Core.Automation;
using Xunit;

namespace AcClient.Core.Tests.Automation;

public class BotEngineTests
{
    private sealed class Probe(string name, int priority, MacroState state) : BotModule
    {
        public override string Name => name;
        public override int Priority => priority;
        public override MacroState State => state;
        public bool Wants;
        public int Ticks, Begins, Ends;
        public bool Interruptible = true;
        public BotStatus Result = BotStatus.Running;
        public override bool CanBeInterrupted => Interruptible;
        public override bool WantsControl(BotContext ctx) => Wants;
        public override void Begin(BotContext ctx) => Begins++;
        public override BotStatus Tick(BotContext ctx) { Ticks++; return Result; }
        public override void End(BotContext ctx, bool interrupted) => Ends++;
    }

    private static readonly DateTime T0 = new(2026, 1, 1);

    [Fact]
    public void Runs_the_most_important_module_that_wants_control()
    {
        var combat = new Probe("Combat", 40, MacroState.Combat) { Wants = true };
        var heal = new Probe("Healing", 100, MacroState.Healing) { Wants = true };
        var engine = new BotEngine(new FakeBotHost(), [combat, heal]);
        engine.Start();
        engine.Tick(T0);
        Assert.Equal(MacroState.Healing, engine.State);
        Assert.Equal(0, combat.Ticks);
    }

    [Fact]
    public void A_heal_interrupts_combat_but_not_an_uninterruptible_module()
    {
        var combat = new Probe("Combat", 40, MacroState.Combat) { Wants = true };
        var heal = new Probe("Healing", 100, MacroState.Healing);
        var engine = new BotEngine(new FakeBotHost(), [combat, heal]);
        engine.Start();
        engine.Tick(T0);
        Assert.Equal(MacroState.Combat, engine.State);
        heal.Wants = true;
        engine.Tick(T0.AddSeconds(1));
        Assert.Equal(MacroState.Healing, engine.State);
        Assert.Equal(1, combat.Ends);

        heal.Wants = false; heal.Result = BotStatus.Done;
        engine.Tick(T0.AddSeconds(2));
        combat.Interruptible = false;
        engine.Tick(T0.AddSeconds(3));
        Assert.Equal(MacroState.Combat, engine.State);
        heal.Wants = true;
        engine.Tick(T0.AddSeconds(4));
        Assert.Equal(MacroState.Combat, engine.State);
    }

    [Fact]
    public void Nothing_runs_while_stopped_or_paused_and_profiles_round_trip()
    {
        var combat = new Probe("Combat", 40, MacroState.Combat) { Wants = true };
        var engine = new BotEngine(new FakeBotHost(), [combat]);
        engine.Tick(T0);
        Assert.Equal(0, combat.Ticks);
        engine.Start(); engine.Pause();
        engine.Tick(T0.AddSeconds(1));
        Assert.Equal(0, combat.Ticks);
        engine.Resume();
        engine.Tick(T0.AddSeconds(2));
        Assert.Equal(1, combat.Ticks);

        engine.Macro.CombatType = CombatType.Archer;
        var again = new BotEngine(new FakeBotHost(), [], BotProfile.FromJson(engine.Save().ToJson()));
        Assert.Equal(CombatType.Archer, again.Macro.CombatType);
    }

    [Fact]
    public void The_action_lock_holds_until_released()
    {
        var engine = new BotEngine(new FakeBotHost(), []);
        engine.Tick(T0);
        engine.Context.Wait(TimeSpan.FromSeconds(2));
        Assert.True(engine.Context.Busy);
        engine.Tick(T0.AddSeconds(3));
        Assert.False(engine.Context.Busy);
    }
}
