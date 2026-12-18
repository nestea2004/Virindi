using AcClient.Core.Automation;
using AcClient.Core.Automation.FellowCommands;
using Xunit;

namespace AcClient.Core.Tests.Automation.FellowCommands;

public class AutoResponseTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    private static (FakeBotHost Host, BotEngine Engine, AutoResponseModule Ar) Setup()
    {
        var host = new FakeBotHost();
        var ar = new AutoResponseModule();
        var engine = new BotEngine(host, [ar, new FellowCommandModule()]);
        engine.Start();
        engine.Tick(T0);
        return (host, engine, ar);
    }

    [Fact]
    public void Nothing_is_sent_unless_turned_on()
    {
        var (host, engine, _) = Setup();
        host.TellMe("Bob", "hi there", 0x50000002);
        engine.Tick(T0.AddSeconds(30));
        Assert.Empty(host.Sent);
    }

    [Fact]
    public void A_keyword_rule_answers_after_its_delay_and_then_rests()
    {
        var (host, engine, ar) = Setup();
        ar.Settings.EnableAutoResponse = true;
        ar.Settings.Rules = [new AutoResponseRule { Regex = "\\blevel\\b,what lvl", Response = "I'm level [numbers], [name]", Delay = 5, Repeat = 1 }];

        host.TellMe("Bob", "Are you level 80 yet?", 0x50000002);
        engine.Tick(T0.AddSeconds(4));
        Assert.Empty(host.Sent);
        engine.Tick(T0.AddSeconds(6));
        Assert.Equal(["Tell Bob: I'm level 80, Bob"], host.Sent);

        // The rule rests for the cooldown (TALK_DELAY, 180 s).
        host.TellMe("Bob", "what lvl?", 0x50000002);
        engine.Tick(T0.AddSeconds(20));
        Assert.Single(host.Sent);
    }

    [Fact]
    public void The_away_message_goes_once_per_sender_and_never_to_npcs_or_fellow_commands()
    {
        var (host, engine, ar) = Setup();
        ar.Settings.EnableAwayMessage = true;
        ar.Settings.AwayMessage = "brb";
        engine.Module<FellowCommandModule>().Settings.EnableAutoFellow = true;

        host.TellMe("Town Crier", "Hear ye", 0x80001234); // an NPC
        host.TellMe("Bob", "xp", 0x50000002); // the fellowship password: not ours to answer
        engine.Tick(T0.AddSeconds(5));
        Assert.DoesNotContain(host.Sent, s => s.Contains("brb"));

        host.TellMe("Bob", "you there?", 0x50000002);
        engine.Tick(T0.AddSeconds(10));
        host.TellMe("Bob", "hello??", 0x50000002);
        engine.Tick(T0.AddSeconds(15));
        Assert.Single(host.Sent, s => s == "Tell Bob: brb");
    }

    [Fact]
    public void Only_while_running_by_default()
    {
        var (host, engine, ar) = Setup();
        ar.Settings.EnableAwayMessage = true;
        engine.Stop();
        host.TellMe("Bob", "you there?", 0x50000002);
        engine.Tick(T0.AddSeconds(5));
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Tell"));

        ar.Settings.OnlyWhileRunning = false;
        host.TellMe("Bob", "you there?", 0x50000002);
        engine.Tick(T0.AddSeconds(10));
        Assert.Contains(host.Sent, s => s.StartsWith("Tell Bob: "));
    }

    [Fact]
    public void Tags_are_filled_in()
    {
        Assert.Equal("say: hello world", AutoResponseModule.Expand("say: [repeat]", "repeat after me: Hello World", "Bob"));
        Assert.Equal("Monday", AutoResponseModule.Expand("[date]", "what day", "Bob", new DateTime(2026, 12, 14)));
        Assert.Equal("12 for Bob", AutoResponseModule.Expand("[numbers] for [name]", "got 12 of 30", "Bob"));
    }

    [Fact]
    public void Repeat_sends_the_answer_several_times()
    {
        var (host, engine, ar) = Setup();
        ar.Settings.EnableAutoResponse = true;
        ar.Settings.Rules = [new AutoResponseRule { Regex = "ping", Response = "pong", Delay = 1, Repeat = 2 }, new AutoResponseRule { Regex = "(", Response = "bad" }];
        host.TellMe("Bob", "ping", 0x50000002);
        engine.Tick(T0.AddSeconds(1.5));
        engine.Tick(T0.AddSeconds(3));
        Assert.Equal(["Tell Bob: pong", "Tell Bob: pong"], host.Sent);
        Assert.Null(ar.Match("nothing like it"));
    }
}
