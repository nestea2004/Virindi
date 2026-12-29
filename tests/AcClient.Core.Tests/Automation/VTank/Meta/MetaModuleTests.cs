using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Messages;
using AcClient.Core.World;
using static AcClient.Core.Tests.Automation.VTank.Meta.Met;

namespace AcClient.Core.Tests.Automation.VTank.Meta;

public class MetaModuleTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    private sealed class Rig
    {
        public FakeBotHost Host { get; } = new();
        public MetaModule Meta { get; } = new();
        public NavModule Nav { get; } = new();
        public FollowNavModule Follow { get; } = new();
        public TestMetaExpressions Expr { get; } = new();
        public BotEngine Engine { get; }
        public DateTime Now { get; private set; } = T0;

        public Rig(string met)
        {
            Meta.Expressions = Expr;
            Engine = new BotEngine(Host, [Meta, Nav, Follow]);
            Engine.Tick(T0); // the engine's clock (not running yet)
            Meta.Load(Parse(met));
            Engine.Start();
        }

        /// <summary>Advances the clock and ticks once (one meta pass).</summary>
        public void Step(double seconds = 1)
        {
            Now = Now.AddSeconds(seconds);
            Engine.Tick(Now);
        }
    }

    [Fact]
    public void A_state_change_ends_the_pass()
    {
        var rig = new Rig(File(
            ("Default", 0, I(0), 2, S("never")),
            ("Default", 1, I(0), 1, S("Two")),
            ("Default", 1, I(0), 2, S("not reached")),
            ("Two", 6, I(5), 1, S("Default"))));
        rig.Step();
        Assert.Equal("Two", rig.Meta.CurrentState);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Chat"));
        rig.Step(2);
        Assert.Equal("Two", rig.Meta.CurrentState);
        rig.Step(4);
        Assert.Equal("Default", rig.Meta.CurrentState);
        Assert.Contains(rig.Meta.Log, l => l.Contains("Default → Two"));
    }

    [Fact]
    public void A_rule_fires_once_each_time_its_state_is_entered()
    {
        // As in a real setup state: say something once, wait for the answer, and repeat by entering the state again.
        var rig = new Rig(File(
            ("Default", 1, I(0), 2, S("ask")),
            ("Default", 1, I(0), 2, S("ask more")),
            ("Default", 4, S("^answer"), 1, S("Next")),
            ("Default", 6, I(5), 1, S("Default")),
            ("Next", 0, I(0), 0, I(0))));
        int Asked() => rig.Host.Sent.Count(s => s == "Chat ask");
        rig.Step(); rig.Step(); rig.Step();
        Assert.Equal(1, Asked());
        Assert.Contains("Chat ask more", rig.Host.Sent); // the rules below an Always have their turn too
        rig.Step(3); rig.Step(0.5);
        Assert.Equal(2, Asked());
        rig.Host.Say(new ChatLine(ChatMessageType.System, "", "answer"));
        rig.Step(0.5);
        Assert.Equal("Next", rig.Meta.CurrentState);
    }

    [Fact]
    public void Stopping_and_starting_lets_the_rules_fire_again_but_keeps_the_place_on_the_route()
    {
        string nav = "uTank2 NAV 1.2\r\n1\r\n2\r\n0\r\n10\r\n20\r\n0\r\n0\r\n0\r\n10.1\r\n20.1\r\n0\r\n0\r\n";
        var rig = new Rig(File(("Default", 1, I(0), 4, Ba("Loop.nav\r\n0\r\n" + nav)), ("Default", 1, I(0), 2, S("hi"))));
        rig.Step(); rig.Step();
        var route = rig.Nav.Route;
        Assert.Single(rig.Host.Sent, s => s == "Chat hi");
        rig.Engine.Stop();
        rig.Step();
        rig.Nav.SetEnableNav(false);
        rig.Engine.Start();
        rig.Step(); rig.Step();
        Assert.Equal(2, rig.Host.Sent.Count(s => s == "Chat hi"));
        Assert.Same(route, rig.Nav.Route);
        Assert.True(rig.Nav.Settings.EnableNav);
    }

    [Theory, InlineData("/ub myquests"), InlineData("/myquests")]
    public void Quest_data_asked_for_is_announced_as_UtilityBelt_does(string ask)
    {
        var rig = new Rig(File(
            ("Default", 1, I(0), 2, S(ask)),
            ("Default", 4, S(@"\[UB\] Quest data updated"), 1, S("Next")),
            ("Next", 0, I(0), 0, I(0))));
        var log = rig.Host.ExprQuests = new AcClient.Core.World.Quests.QuestLog();
        rig.Step(); rig.Step();
        Assert.Equal("Default", rig.Meta.CurrentState); // the list isn't in yet
        log.Offer(new ChatLine(ChatMessageType.System, "", "Quest list is empty."), DateTimeOffset.Now);
        rig.Step();
        Assert.Equal("Next", rig.Meta.CurrentState);
    }

    [Fact]
    public void Setting_the_same_state_resets_only_the_plain_timer()
    {
        var rig = new Rig(File(
            ("Default", 22, I(4), 2, S("persist")),
            ("Default", 6, I(2), 1, S("Default"))));
        rig.Step(1.5); rig.Step(1.5); // plain timer at 3 s: re-set to Default, which resets it
        Assert.DoesNotContain("Chat persist", rig.Host.Sent);
        rig.Step(1.5);                 // persistent timer is at 4.5 s
        Assert.Contains("Chat persist", rig.Host.Sent);
    }

    [Fact]
    public void Call_and_return()
    {
        var rig = new Rig(File(
            ("Default", 1, I(0), 5, Kv(("st", S("Sub")), ("ret", S("Back")))),
            ("Sub", 1, I(0), 6, I(0)),
            ("Back", 1, I(0), 2, S("done"))));
        rig.Step();
        Assert.Equal(("Sub", 1), (rig.Meta.CurrentState, rig.Meta.CallDepth));
        rig.Step();
        Assert.Equal(("Back", 0), (rig.Meta.CurrentState, rig.Meta.CallDepth));
        rig.Step();
        Assert.Contains("Chat done", rig.Host.Sent);
    }

    [Fact]
    public void Options_chat_commands_and_vt_commands()
    {
        var rig = new Rig(File(
            ("Default", 1, I(0), 3, Kids(
                (12, Kv(("o", S("enablenav")), ("v", S("True")))),
                (2, S("/vt opt set EnableCombat false")),
                (2, S("/vt opt set SomethingElse 7")),
                (11, Kv(("o", S("SomethingElse")), ("v", S("copy")))),
                (2, S("/f hello fellows")),
                (2, S("/vt setmetastate Next")))),
            ("Next", 0, I(0), 0, I(0))));
        rig.Step();
        Assert.True(rig.Nav.Settings.EnableNav);
        Assert.Equal("7", rig.Expr.Vars["copy"]);
        Assert.Contains("Chat /f hello fellows", rig.Host.Sent);
        Assert.Equal("Next", rig.Meta.CurrentState);
        Assert.Contains(rig.Meta.Log, l => l.Contains("SomethingElse"));
    }

    [Fact]
    public void Chat_capture_sets_capture_group_variables_for_expressions()
    {
        var rig = new Rig(File(
            ("Default", 28, Kv(("p", S("^(?<name>.*) tells you, \"(?<trigger>.*)\"$")), ("c", S(""))), 1, S("Got")),
            ("Got", 26, Kv(("e", S("getvar[capturegroup_trigger]==primary"))), 8, Kv(("e", S("`/t Bob, ok`"))))));
        rig.Step();
        Assert.Equal("Default", rig.Meta.CurrentState);
        rig.Host.Say(new ChatLine(ChatMessageType.Tell, "Bob", "primary"));
        rig.Step();
        Assert.Equal("Got", rig.Meta.CurrentState);
        Assert.Equal("Bob", rig.Expr.Vars["capturegroup_name"]);
        rig.Step();
        Assert.Contains("Chat /t Bob, ok", rig.Host.Sent);
    }

    [Fact]
    public void Chat_counts_once()
    {
        var rig = new Rig(File(("Default", 4, S("^hello"), 2, S("heard"))));
        rig.Host.Say(new ChatLine(ChatMessageType.System, "", "hello there"));
        rig.Step();
        rig.Step();
        Assert.Single(rig.Host.Sent, s => s == "Chat heard");
    }

    [Fact]
    public void The_watchdog_fires_when_the_character_stands_still_and_clears_on_a_state_change()
    {
        var rig = new Rig(File(
            ("Default", 1, I(0), 9, Kv(("s", S("Stuck")), ("r", D(2)), ("t", D(5)))),
            ("Stuck", 0, I(0), 0, I(0))));
        for (int i = 0; i < 4; i++) rig.Step();
        Assert.Equal("Default", rig.Meta.CurrentState);
        // Moving resets it.
        var p = rig.Host.Player!.Position!.Value;
        rig.Host.PlacePlayer(p with { Local = p.Local + new Vector3(5, 0, 0) });
        for (int i = 0; i < 4; i++) rig.Step();
        Assert.Equal("Default", rig.Meta.CurrentState);
        for (int i = 0; i < 3; i++) rig.Step();
        Assert.Equal("Stuck", rig.Meta.CurrentState);
        Assert.Null(rig.Meta.WatchdogText);
    }

    [Fact]
    public void Embed_nav_loads_the_route_and_turns_nav_on()
    {
        string nav = "uTank2 NAV 1.2\r\n1\r\n2\r\n0\r\n10\r\n20\r\n0\r\n0\r\n0\r\n10.1\r\n20.1\r\n0\r\n0\r\n";
        var rig = new Rig(File(("Default", 1, I(0), 4, Ba("Loop.nav\r\n0\r\n" + nav)), ("Default", 1, I(0), 0, I(0))));
        rig.Step();
        Assert.Equal(2, rig.Nav.Route.Count);
        Assert.Equal("Loop.nav", rig.Nav.Route.Name);
        Assert.Equal(NavType.Loop, rig.Nav.Settings.NavType);
        Assert.True(rig.Nav.Settings.EnableNav);
    }

    [Fact]
    public void Conditions_read_the_game()
    {
        var rig = new Rig(File(("Default", 0, I(0), 0, I(0))));
        var ctx = rig.Engine.Context;
        var me = rig.Host.Player!;
        var at = me.Position!.Value;
        rig.Host.Add(new WorldObject(0x80000001) { Name = "Drudge Skulker", Type = ItemType.Creature, DescriptionFlags = AcClient.Core.World.Interaction.ObjectDescriptionFlags.Attackable, Position = at with { Local = at.Local + new Vector3(5, 0, 0) } });
        rig.Host.Add(new WorldObject(0x80000002) { Name = "Mana Stone", ContainerId = FakeBotHost.Me, Details = { StackSize = 3 } });

        MetaCondition C(string data, int type) => Parse(File(("Default", type, data, 0, I(0)))).Rules[0].Condition;
        Assert.True(rig.Meta.Check(ctx, C(Kv(("n", S("Drudge.*")), ("c", I(1)), ("r", D(10))), 13)));
        Assert.False(rig.Meta.Check(ctx, C(Kv(("n", S("Drudge.*")), ("c", I(1)), ("r", D(3))), 13)));
        Assert.False(rig.Meta.Check(ctx, C(Kv(("r", D(10))), 16)));
        Assert.True(rig.Meta.Check(ctx, C(Kv(("n", S("Mana Stone")), ("c", I(3))), 12)));
        Assert.True(rig.Meta.Check(ctx, C(Kv(("n", S("Mana Stone")), ("c", I(2))), 11)) is false);
        Assert.True(rig.Meta.Check(ctx, C(I(unchecked((int)(at.Cell & 0xFFFF0000))), 17)));
        Assert.True(rig.Meta.Check(ctx, C(I(unchecked((int)at.Cell)), 18)));
        Assert.True(rig.Meta.Check(ctx, C(I(0), 7))); // route empty
        Assert.True(rig.Meta.Check(ctx, C(Kids((1, I(0)), (21, Kids((0, I(0))))), 2)));
        Assert.False(rig.Meta.Check(ctx, C(I(0), 9)));
        rig.Host.MetaVendorOpen = true;
        Assert.True(rig.Meta.Check(ctx, C(I(0), 9)));
        Assert.Equal(101, MetaModule.MainPackSlots(rig.Host));
    }

    [Fact]
    public void Portal_and_death_events()
    {
        var rig = new Rig(File(
            ("Default", 19, I(0), 1, S("In")),
            ("In", 20, I(0), 1, S("Out")),
            ("Out", 8, I(0), 1, S("Dead"))));
        rig.Host.NavTeleporting = true;
        rig.Step();
        Assert.Equal("In", rig.Meta.CurrentState);
        rig.Host.NavTeleporting = false;
        rig.Step();
        Assert.Equal("Out", rig.Meta.CurrentState);
        rig.Host.RaiseCombatNotice(new AcClient.Core.World.Combat.CombatNotice(AcClient.Core.World.Combat.CombatNoticeKind.YouDied, "You died."));
        rig.Step();
        Assert.Equal("Dead", rig.Meta.CurrentState);
    }

    [Fact]
    public void Lt_meta_commands()
    {
        var rig = new Rig(File(("Default", 0, I(0), 0, I(0)), ("Other", 0, I(0), 0, I(0))));
        var replies = new List<string>();
        Assert.True(rig.Meta.TryCommand(rig.Engine.Context, "meta", ["state", "Other"], replies.Add));
        Assert.Equal("Other", rig.Meta.CurrentState);
        Assert.True(rig.Meta.TryCommand(rig.Engine.Context, "meta", ["off"], replies.Add));
        Assert.False(rig.Meta.Settings.Enabled);
        Assert.True(rig.Meta.TryCommand(rig.Engine.Context, "vt", ["opt", "set", "EnableLooting", "true"], replies.Add));
        Assert.False(rig.Meta.TryCommand(rig.Engine.Context, "nope", [], replies.Add));
    }
}
