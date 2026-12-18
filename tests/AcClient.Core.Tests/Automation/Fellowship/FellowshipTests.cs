using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.FellowCommands;
using AcClient.Core.Automation.Options;
using AcClient.Core.World;
using AcClient.Core.World.Social;
using Xunit;

namespace AcClient.Core.Tests.Automation.FellowCommands;

public class FellowshipTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);
    private const uint Bob = 0x50000002;

    private static Fellow F(uint guid, string name) => new(guid, name, 100, new Vital(100, 100), new Vital(100, 100), new Vital(100, 100), true);

    private static AcClient.Core.World.Social.Fellowship Fellows(int count)
    {
        var members = new List<Fellow> { F(FakeBotHost.Me, "Tester") };
        for (int i = 1; i < count; i++) members.Add(F(0x50000100 + (uint)i, "Member" + i));
        return new("Hunters", FakeBotHost.Me, true, true, false, false, members);
    }

    private static (FakeBotHost Host, BotEngine Engine, FellowCommandModule Fellow) Setup(float bobDistance = 5, params BotModule[] more)
    {
        var host = new FakeBotHost();
        host.Add(new WorldObject(Bob) { Name = "Bob", Type = ItemType.Creature, Position = new Position(0xA9B40011, new Vector3(10 + bobDistance, 10, 0), Quaternion.Identity) });
        var fellow = new FellowCommandModule();
        var engine = new BotEngine(host, [fellow, .. more]);
        fellow.Settings.EnableAutoFellow = true;
        fellow.Settings.FellowPassword = "xp";
        engine.Start();
        engine.Tick(T0);
        return (host, engine, fellow);
    }

    [Fact]
    public void The_password_gets_a_player_recruited()
    {
        var (host, engine, fellow) = Setup();
        host.SocialFellowship = Fellows(3);
        host.TellMe("Bob", "XP", Bob);
        Assert.Contains(host.Sent, s => s.StartsWith("Tell Bob: Your fellowship request has been received"));

        engine.Tick(T0.AddSeconds(0.5));
        Assert.Equal(MacroState.FellowCommand, engine.State);
        Assert.Contains(host.Sent, s => s.StartsWith("Tell Bob: Hi Bob !"));
        engine.Tick(T0.AddSeconds(2));
        Assert.Contains($"Recruit {Bob:X}", host.Sent);
        engine.Tick(T0.AddSeconds(7));
        Assert.Contains(host.Sent, s => s.StartsWith("Tell Bob: Ok, you should have been recruited"));
        Assert.Null(fellow.PendingRecruit);
    }

    [Fact]
    public void Nothing_is_answered_while_the_macro_is_stopped_or_turned_off()
    {
        var (host, engine, fellow) = Setup();
        host.SocialFellowship = Fellows(3);
        engine.Stop();
        host.TellMe("Bob", "xp", Bob);
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Tell"));

        engine.Start();
        fellow.Settings.EnableAutoFellow = false;
        host.TellMe("Bob", "xp", Bob);
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Tell"));
    }

    [Fact]
    public void Without_a_fellowship_or_when_full_the_player_is_told_why()
    {
        var (host, _, fellow) = Setup();
        host.TellMe("Bob", "xp", Bob);
        Assert.Contains("Tell Bob: Sorry Bob, but I'm not part of a fellowship right now.", host.Sent);

        host.SocialFellowship = Fellows(9);
        fellow.Settings.AutoFellowList = true;
        host.TellMe("Bob", "xp", Bob);
        Assert.Contains(host.Sent, s => s.StartsWith("Tell Bob: Sorry Bob, but the fellowship is currently full (max : 9)"));
        Assert.Contains("Tell Bob: You have been added to list (# 1 of 1)", host.Sent);
        Assert.True(fellow.List.IsOnList("bob"));

        host.TellMe("Bob", "list", Bob);
        Assert.Contains("Tell Bob: Bob", host.Sent);
        host.TellMe("Bob", "remove", Bob);
        Assert.Equal(0, fellow.List.Count);
    }

    [Fact]
    public void A_far_away_player_is_asked_to_come_closer()
    {
        var (host, engine, _) = Setup(bobDistance: 40);
        host.SocialFellowship = Fellows(3);
        host.TellMe("Bob", "xp", Bob);
        engine.Tick(T0.AddSeconds(0.5));
        Assert.Contains("Tell Bob: I can't reach you ! Please stand closer to me.", host.Sent);
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Recruit"));
    }

    [Fact]
    public void A_fellow_leaving_starts_the_crash_check_and_the_list_moves_on()
    {
        var (host, engine, fellow) = Setup();
        fellow.Settings.AutoFellowList = true;
        host.SocialFellowship = Fellows(9);
        engine.Tick(T0.AddSeconds(1));
        fellow.List.Add("Carl");

        host.SocialFellowship = host.SocialFellowship.Without(0x50000101); // Member1 left
        engine.Tick(T0.AddSeconds(2));
        Assert.Contains(host.Sent, s => s.StartsWith("Fellow Member1 left fellow. If a crash or relog"));
        Assert.True(fellow.List.WaitingForCrash);

        host.FellowSays("Member2", "!crash");
        Assert.Equal(["Member1", "Carl"], fellow.List.Names);
        engine.Tick(T0.AddSeconds(40));
        Assert.Contains("Tell Member1: Your spot in the fellow is open. You have 5 mins to join fellow", host.Sent);

        // Member1 doesn't come back in time: removed, and Carl is next.
        engine.Tick(T0.AddSeconds(40 + 301));
        Assert.Contains("Tell Member1: Sorry, your 2 mins is up, removing you from the list", host.Sent);
        Assert.Contains("Tell Carl: Your spot in the fellow is open. You have 2 mins to join fellow", host.Sent);
        Assert.Equal(["Carl"], fellow.List.Names);

        host.FellowSays("Member2", "!list please");
        Assert.Contains("Fellow Carl", host.Sent);
    }

    [Fact]
    public void Without_a_crash_message_the_next_in_line_is_called()
    {
        var host = new FakeBotHost();
        var list = new FellowList((n, t) => host.Sent.Add($"Tell {n}: {t}"), t => host.Sent.Add("Fellow " + t), _ => { });
        list.Add("Ann");
        list.StartCrashTest("Zed", T0);
        list.Update(T0.AddSeconds(29), 8);
        Assert.DoesNotContain("Fellow No !crash message, so recruiting next person in line", host.Sent);
        list.Update(T0.AddSeconds(31), 8);
        Assert.Contains("Fellow No !crash message, so recruiting next person in line", host.Sent);
        Assert.Contains("Tell Ann: Your spot in the fellow is open. You have 2 mins to join fellow", host.Sent);
        list.Move(0, 1); // nothing to swap with
        Assert.Equal(["Ann"], list.Names);
    }

    private sealed class Healer : BotModule, IFellowRequestHandler
    {
        public override MacroState State => MacroState.FellowHeal;
        public override int Priority => 85;
        public List<FellowRequest> Taken { get; } = new();
        public bool Accept(BotContext ctx, FellowRequest request)
        {
            if (request.Kind != FellowRequestKind.Heal) return false;
            Taken.Add(request);
            return true;
        }
    }

    [Fact]
    public void Fellows_asking_for_heals_go_to_the_healing_module()
    {
        var healer = new Healer();
        var (host, _, fellow) = Setup(5, healer);
        fellow.Settings.AnswerRequests = true;
        host.SocialFellowship = Fellows(3).With(F(Bob, "Bob"));

        host.TellMe("Bob", "heal", Bob);
        Assert.Single(healer.Taken);
        Assert.Contains("Tell Bob: Ok Bob, I'll heal you as soon as I can.", host.Sent);

        host.TellMe("Bob", "buffs", Bob); // too soon after the last request
        Assert.DoesNotContain(host.Sent, s => s.Contains("can't do that"));

        host.TellMe("Stranger", "heal", 0x50000999); // not a fellow
        Assert.Single(healer.Taken);
        Assert.True(fellow.IsCommand("heal"));
    }
}
