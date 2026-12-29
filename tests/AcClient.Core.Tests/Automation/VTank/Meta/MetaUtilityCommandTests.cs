using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Commands;
using AcClient.Core.Automation.MagTools.Macros;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Quests;
using static AcClient.Core.Tests.Automation.VTank.Meta.Met;

namespace AcClient.Core.Tests.Automation.VTank.Meta;

public class MetaUtilityCommandTests
{
    private readonly FakeBotHost _host = new();
    private readonly MetaModule _meta = new();
    private readonly BotEngine _engine;
    private static readonly DateTime Start = new(2026, 1, 1);

    public MetaUtilityCommandTests()
    {
        _engine = new BotEngine(_host, [_meta, new MagCommandsModule(), new AutoConfirmModule()]);
        _engine.Tick(Start);
        _meta.Load(Parse(File(("Default", 0, I(0), 0, I(0)))));
        _engine.Start();
    }

    private void Run(string command) => _meta.Command(_engine.Context, "/ub " + command);
    private WorldObject Carry(uint id, string name) => _host.Add(new WorldObject(id)
        { Name = name, ContainerId = FakeBotHost.Me, Type = ItemType.Misc });
    private WorldObject World(uint id, string name, float x = 15, ItemType type = ItemType.Creature) =>
        _host.Add(new WorldObject(id) { Name = name, Type = type, Position = new Position(0xA9B40011, new Vector3(x, 10, 0), Quaternion.Identity) });

    [Fact]
    public void Commands_real_metas_send_reach_LifeTank()
    {
        var engine = new BotEngine(_host);
        var meta = engine.Module<MetaModule>();
        engine.Tick(Start);
        var ctx = engine.Context;
        meta.Command(ctx, "/vt forcebuff");
        meta.Command(ctx, "/vt cancelforcebuff");
        meta.Command(ctx, "/vt setattackbar .9");
        Assert.Equal(0.9f, engine.Module<AcClient.Core.Automation.Combat.CombatModule>().Settings.AttackPower);
        meta.Command(ctx, "/vt addnavpt 12.5N, 30.2E");
        var nav = engine.Module<AcClient.Core.Automation.Nav.NavModule>();
        Assert.Equal(1, nav.Route.Count);
        Assert.False(nav.RouteDone);
        Assert.StartsWith("12.5", AcClient.Core.Automation.Nav.NavGeometry.Coords(nav.Route.Waypoints[0].Position));
        meta.Command(ctx, "/ub follow Someone Else");
        Assert.True(nav.Settings.EnableFollow);
        Assert.Equal("Someone Else", nav.Settings.FollowName);
        meta.Expressions!.Evaluate("uboptset[`Looter.EnableChests`,True]");
        Assert.True(engine.Module<AcClient.Core.Automation.MagTools.Items.ContainerLooterModule>().ChestsForMeta);
        meta.Command(ctx, "/ub opt set Looter.EnableChests false");
        Assert.False(engine.Module<AcClient.Core.Automation.MagTools.Items.ContainerLooterModule>().ChestsForMeta);
        Assert.DoesNotContain(engine.LogLines, l => l.Level == BotLogLevel.Warning);
    }

    [Fact]
    public void Chat_reaches_a_meta_in_the_games_own_words()
    {
        static string First(ChatLine l) => MetaModule.ChatTexts(l, "Me").First();
        Assert.Equal("[Fellowship] You say, \"!start\"", First(new ChatLine(ChatMessageType.Channel, "You", "!start", "Fellowship")));
        Assert.Equal("You say, \"Malar Zhavik\"", First(new ChatLine(ChatMessageType.Speech, "Me", "Malar Zhavik")));
        Assert.Equal("You think, \"go\"", First(new ChatLine(ChatMessageType.Tell, "Me", "go", "Tell")));
        Assert.Equal("Bob waves.", First(new ChatLine(ChatMessageType.Emote, "Bob", "waves.")));
        Assert.Equal("Monroe tells you, \"Hi\"", First(new ChatLine(ChatMessageType.Tell, "Monroe", "Hi", "Tell", SenderGuid: 0x80001234)));
        Assert.Contains("<Tell:IIDString:1342177297:Bob>Bob<\\Tell> tells you, \"buff\"",
            MetaModule.ChatTexts(new ChatLine(ChatMessageType.Tell, "Bob", "buff", "Tell", SenderGuid: 0x50000011), "Me"));
    }

    [Fact]
    public void Partial_use_selection_and_targeting_respect_inventory_and_landscape()
    {
        Carry(0xA, "Ivory Key");
        World(0xB, "Ivory Key");
        World(0xC, "Locked Chest");
        Run("useip Ivory on Chest");
        Run("usepl Ivory");
        Run("selecti Ivory Key");
        Run("selectlp Chest");
        Run("usei Ivory"); // no p suffix: no exact match
        _meta.Command(_engine.Context, "/utilitybelt use Ivory Key on Locked Chest");
        Assert.Equal(new[] { "UseWith A C", "Use B", "Select A", "Select C", "UseWith A C" }, _host.Sent);
    }

    [Fact]
    public void Meta_route_and_direct_utilitybelt_use_are_consistent()
    {
        World(0xA, "Gateway", type: ItemType.Portal);
        Carry(0xB, "Gateway");
        Run("portal Gateway");
        Assert.True(VTankChatCommands.TryRun(_engine.Context, "/ub uselp Gate", _ => { }));
        _meta.Ub(_engine.Context, "useip Gate");
        Assert.Equal(new[] { "Use A", "Use A", "Use B" }, _host.Sent);
    }

    private double _seconds;
    private void Wait(double seconds)
    {
        for (double end = _seconds + seconds; _seconds < end;) _engine.Tick(Start.AddSeconds(_seconds += 0.25));
    }

    [Fact]
    public void Give_without_a_count_hands_over_every_match_one_at_a_time()
    {
        Carry(0xA, "Expert Shard").Details.StackSize = 10;
        Carry(0xB, "Expert Shard");
        Carry(0xC, "Expert Shard Bag");
        World(0xD, "Curator");
        Run("give Expert Shard to Curator");
        Run("give Expert Shard to Curator"); // the rule fires again meanwhile
        Assert.Equal(new[] { "Give A x10 to D" }, _host.Sent);
        _host.Remove(0xA);
        Wait(0.5);
        Assert.Equal(new[] { "Give A x10 to D", "Give B x1 to D" }, _host.Sent);
        _host.Remove(0xB);
        Wait(5);
        Assert.Equal(2, _host.Sent.Count);
    }

    [Fact]
    public void Give_counts_single_items_across_stacks()
    {
        Carry(0xA, "Snow Tusker Blood Sample").Details.StackSize = 4;
        Carry(0xB, "Snow Tusker Blood Sample").Details.StackSize = 10;
        World(0xC, "Archmage Ichihiri");
        Run("givep 6 Tusker Blood to Archmage Ichihiri");
        _host.Remove(0xA);
        Wait(0.5);
        Assert.Equal(new[] { "Give A x4 to C", "Give B x2 to C" }, _host.Sent);
    }

    [Fact]
    public void A_gift_that_is_not_taken_is_tried_again_then_passed_over()
    {
        Carry(0xA, "Odd Token");
        Carry(0xB, "Other Token");
        World(0xC, "Nalicana");
        Run("givep Token to Nalicana");
        Wait(5);
        Assert.Equal(new[] { "Give A x1 to C", "Give A x1 to C", "Give A x1 to C", "Give B x1 to C" }, _host.Sent.Take(4));
        Run("give stop");
        int sent = _host.Sent.Count;
        Wait(5);
        Assert.Equal(sent, _host.Sent.Count);
    }

    [Fact]
    public void Only_a_capital_p_matches_part_of_the_receivers_name()
    {
        Carry(0xA, "Note");
        World(0xB, "Archmage Ichihiri", x: 18);
        World(0xC, "Archmage Ichihiri", x: 12);
        Run("givep Note to Archmage");
        Assert.Empty(_host.Sent);
        Run("giveP Note to Archmage"); // the nearer of the two
        Assert.Equal("Give A x1 to C", Assert.Single(_host.Sent));
    }

    [Fact]
    public void Gift_rejects_players_wielded_equipment_and_distant_npcs()
    {
        World(0x50000002, "Player");
        World(0xB, "Far", x: 75);
        World(0xC, "Town Crier");
        _host.Add(new WorldObject(1) { Name = "Sword", WielderId = FakeBotHost.Me });
        Carry(0xA, "Shard");
        Run("give Shard to Player");
        Run("give Shard to Far");
        Run("give Sword to Town Crier");
        Run("give -1 Shard to Town Crier");
        Assert.Empty(_host.Sent);
    }

    [Fact]
    public void Quest_refresh_begins_capture_and_coalesces_requests()
    {
        _host.ExprQuests = new QuestLog();
        Run("myquests");
        Run("myquests");
        Assert.True(_host.ExprQuests.Refreshing);
        Assert.Equal("Say @myquests", Assert.Single(_host.Sent));
    }

    [Fact]
    public void Vendor_queues_quantity_first_or_defaults_to_one_and_forgets_a_closed_shop()
    {
        var stock = new WorldObject(0xA01) { Name = "Mana Scarab" };
        _host.MagVendor = new VendorInfo(0xA00, ItemType.Misc, 0, 1000, true, 1, 1, 0, 0, "", [new VendorItem(-1, stock)]);
        Run("vendor addbuy 3 mana scarab");
        Run("vendor addbuy Mana Scarab");
        Run("vendor buyall");
        Run("vendor buyall");
        Run("vendor addbuy 1 Mana Scarab");
        _host.MagVendor = _host.MagVendor with { Guid = 0xB00 };
        Run("vendor buyall");
        Assert.Equal("Buy 4xA01", Assert.Single(_host.Sent));
    }

    [Fact]
    public void Prepared_click_only_answers_one_yes_no_dialog_inside_the_window()
    {
        Run("prepclick no 10");
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.Fellowship, 1, "Join?"));
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 2, "Accept?"));
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 3, "Again?"));
        Run("prepclick yes 5");
        _engine.Tick(Start.AddSeconds(6));
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 4, "Expired"));
        Assert.Equal("Confirm 2 no", Assert.Single(_host.Sent));
    }

    [Fact]
    public void Prepared_click_is_cancelled_on_pause_stop_or_unload()
    {
        Run("prepclick yes 5");
        _engine.Pause();
        _engine.Start();
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 1, "Paused"));
        Run("prepclick yes 5");
        _engine.Stop();
        _engine.Start();
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 2, "Stopped"));
        Run("prepclick yes 5");
        _meta.Unload();
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 3, "Unloaded"));
        Assert.Empty(_host.Sent);
    }

    [Fact]
    public void Sample_meta_can_prepare_a_dialog_before_using_an_item()
    {
        Carry(0xA, "Dangerous Portal Device");
        _meta.Load(Parse(File(("Default", 1, I(0), 3, Kids((2, S("/ub prepclick yes 5")), (2, S("/ub use Dangerous Portal Device")))))));
        _engine.Tick(Start.AddSeconds(1));
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 7, "Use?"));
        Assert.Equal(new[] { "Use A", "Confirm 7 yes" }, _host.Sent);
    }
}
