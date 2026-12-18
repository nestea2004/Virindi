using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.World;
using Xunit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class ScrollModuleTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    private static WorldObject Scroll(uint guid, string name, uint spell)
    {
        var o = new WorldObject(guid) { Name = name, Type = ItemType.Writable };
        o.Details.SpellId = (ushort)spell;
        return o;
    }

    private static (FakeBotHost Host, BotEngine Engine, ScrollModule Scrolls, Action<double> Run) Make()
    {
        var host = new FakeBotHost();
        var scrolls = new ScrollModule();
        var engine = new BotEngine(host, new BotModule[] { scrolls });
        scrolls.Settings.LearnScrolls = true;
        var now = T0;
        return (host, engine, scrolls, s => { for (double t = 0; t < s; t += 0.1) engine.Tick(now = now.AddSeconds(0.1)); });
    }

    [Fact]
    public void Reads_an_unknown_scroll_and_counts_it_learned()
    {
        var (host, engine, scrolls, run) = Make();
        var scroll = host.Carry(Scroll(0x80007001, "Scroll of Strength Self VI", 1328));
        engine.Start();
        run(0.3);
        Assert.Equal(MacroState.LearnScrolls, engine.State);
        Assert.Contains($"Use {scroll.Guid:X}", host.Sent);

        host.Spellbook.Learn(1328); // the server's MagicUpdateSpell
        host.RaiseUseDone();
        run(1);
        Assert.Equal(1, scrolls.Learned);
        Assert.Single(host.Sent, s => s.StartsWith("Use "));
    }

    [Fact]
    public void Known_spells_and_plain_items_are_left_alone()
    {
        var (host, engine, _, run) = Make();
        host.Spellbook.Learn(1328);
        host.Carry(Scroll(0x80007002, "Scroll of Strength Self VI", 1328));
        host.Carry(new WorldObject(0x80007003) { Name = "Mana Stone" });
        engine.Start();
        run(5);
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Use "));
    }

    [Fact]
    public void A_scroll_that_teaches_nothing_is_not_read_again()
    {
        var (host, engine, _, run) = Make();
        var scroll = host.Carry(Scroll(0x80007004, "Scroll of Fire Bolt VII", 2128));
        engine.Start();
        run(0.3);
        host.RaiseUseDone(); // "You are not skilled enough..."; no spell comes
        run(15);
        Assert.Single(host.Sent, s => s == $"Use {scroll.Guid:X}");
        Assert.Contains(engine.LogLines, l => l.Text.Contains("Couldn't learn"));
    }

    [Fact]
    public void Off_by_default()
    {
        var host = new FakeBotHost();
        var engine = new BotEngine(host, new BotModule[] { new ScrollModule() });
        host.Carry(Scroll(0x80007005, "Scroll of Armor Self I", 24));
        engine.Start();
        for (int i = 0; i < 30; i++) engine.Tick(T0.AddSeconds(i * 0.1));
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("Use "));
    }
}
