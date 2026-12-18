using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Chat;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Xunit;

namespace AcClient.Core.Tests.Automation.MagTools;

public class ChatChannelTests
{
    [Theory]
    [InlineData(ChatMessageType.Tell, "Tell", LoggedChannel.Tells)]
    [InlineData(ChatMessageType.Speech, null, LoggedChannel.Area)]
    [InlineData(ChatMessageType.Emote, null, LoggedChannel.Emotes)]
    [InlineData(ChatMessageType.Channel, "Trade", LoggedChannel.Trade)]
    [InlineData(ChatMessageType.Channel, "LFG", LoggedChannel.Lfg)]
    [InlineData(ChatMessageType.Channel, "Fellowship", LoggedChannel.Fellowship)]
    [InlineData(ChatMessageType.Channel, "Patron", LoggedChannel.Allegiance)]
    [InlineData(ChatMessageType.Fellowship, null, LoggedChannel.Fellowship)]
    [InlineData(ChatMessageType.Spellcasting, null, LoggedChannel.None)]
    [InlineData(ChatMessageType.Combat, null, LoggedChannel.None)]
    public void Sorts_lines_into_channels(ChatMessageType type, string? channel, LoggedChannel expected) =>
        Assert.Equal(expected, ChatChannels.Of(new ChatLine(type, "Someone", "hello", channel, SenderGuid: 0x50000002)));

    [Fact]
    public void What_npcs_say_is_not_chat() =>
        Assert.Equal(LoggedChannel.None, ChatChannels.Of(new ChatLine(ChatMessageType.Speech, "Town Crier", "Hear ye!", SenderGuid: 0x7A9B0001)));
}

public class ChatLoggerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "virindi-chatlog-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        ChatLoggerModule.RootFolder = null;
    }

    private (FakeBotHost Host, ChatLoggerModule Logger) Make()
    {
        ChatLoggerModule.RootFolder = _folder;
        var logger = new ChatLoggerModule();
        var host = new FakeBotHost();
        host.Sheet.Name = "Aerin";
        _ = new BotEngine(host, [logger]);
        return (host, logger);
    }

    [Fact]
    public void Logs_conversation_to_a_file_per_day_and_reads_it_back()
    {
        var (host, logger) = Make();
        host.Say(new ChatLine(ChatMessageType.Tell, "Mira", "Want to run Aerlinthe, then?", "Tell", SenderGuid: 0x50000002));
        host.Say(new ChatLine(ChatMessageType.Combat, "", "You hit the drudge for 30 points of slashing damage!"));
        host.Say(new ChatLine(ChatMessageType.Channel, "Torvald", "WTB salvaged steel", "Trade"));

        Assert.Equal(2, logger.Log.Count);
        string file = ChatLog.FileFor(Path.Combine(_folder, "Aerin"), DateTime.Today);
        var written = File.ReadAllLines(file);
        Assert.Equal(2, written.Length);
        Assert.EndsWith(",Tells,Mira,Want to run Aerlinthe, then?", written[0]);

        var again = new ChatLog { Folder = Path.Combine(_folder, "Aerin") };
        Assert.Equal(2, again.LoadRecent(DateTime.Today, 1));
        Assert.Equal("Want to run Aerlinthe, then?", again.Snapshot()[0].Text);
    }

    [Fact]
    public void Leaves_out_channels_that_are_off()
    {
        var (host, logger) = Make();
        logger.Settings.Channels = LoggedChannel.All & ~LoggedChannel.Trade;
        host.Say(new ChatLine(ChatMessageType.Channel, "Torvald", "WTB salvaged steel", "Trade"));
        Assert.Equal(0, logger.Log.Count);
    }

    [Fact]
    public void Search_by_channel_words_and_date()
    {
        var log = new ChatLog();
        var today = DateTime.Today.AddHours(12);
        log.Add(new LoggedChat(today, LoggedChannel.Trade, "Torvald", "WTB steel"), write: false);
        log.Add(new LoggedChat(today.AddDays(-3), LoggedChannel.Tells, "Mira", "steel is cheap"), write: false);
        log.Add(new LoggedChat(today, LoggedChannel.Tells, "Mira", "hello"), write: false);

        Assert.Equal(2, log.Find(new ChatSearch(Text: "STEEL")).Count);
        Assert.Single(log.Find(new ChatSearch(LoggedChannel.Tells, "steel")));
        Assert.Equal(2, log.Find(new ChatSearch(From: DateTime.Today)).Count);
        Assert.Single(log.Find(new ChatSearch(Text: "mira", From: DateTime.Today)));
    }

    [Fact]
    public void Reads_mag_tools_logs_new_and_old_style()
    {
        var a = MagToolsChatImport.ParseLine("241103201544,32,Torvald says, \"WTB steel, 50k\"")!;
        Assert.Equal(new DateTime(2024, 11, 3, 20, 15, 44), a.Time);
        Assert.Equal(LoggedChannel.Trade, a.Channel);
        Assert.Equal("Torvald says, \"WTB steel, 50k\"", a.Text);

        var b = MagToolsChatImport.ParseLine("12/05/17 09:30:00,Tells,Mira tells you, \"hi\"")!;
        Assert.Equal(LoggedChannel.Tells, b.Channel);
        Assert.Null(MagToolsChatImport.ParseLine("not a log line"));
    }

    [Fact]
    public void Imports_a_mag_tools_folder()
    {
        var (_, logger) = Make();
        string server = Path.Combine(_folder, "MagTools", "My Server");
        Directory.CreateDirectory(server);
        File.WriteAllLines(Path.Combine(server, "Aerin.ChatLogger.txt"), ["241103201544,2,Mira tells you, \"hi\"", "241103201600,4,[Fellowship] Mira says, \"go\""]);
        Assert.Equal(2, logger.Import(Path.Combine(_folder, "MagTools"), "Aerin"));
        Assert.Equal(LoggedChannel.Fellowship, logger.Log.Snapshot()[1].Channel);
    }
}

public class ChatFilterTests
{
    private static bool Hides(ChatFilterSettings s, ChatLine line, SpeakerKind kind = SpeakerKind.Unknown) =>
        ChatFilterRules.Hides(s, line, "Aerin", FakeBotHost.Me, (_, _) => kind);

    private static ChatLine System(string text, ChatMessageType type = ChatMessageType.System) => new(type, "", text);

    [Fact]
    public void Nothing_is_hidden_by_default()
    {
        var s = new ChatFilterSettings();
        Assert.False(Hides(s, System("Drudge Slinker evaded your attack.", ChatMessageType.CombatSelf)));
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Spellcasting, "Aerin", "Zojak Equin", SenderGuid: FakeBotHost.Me)));
    }

    [Fact]
    public void Combat_and_magic_spam()
    {
        var s = new ChatFilterSettings { AttackEvades = true, DefenseResists = true, Fizzles = true, SpellsExpiring = true, MySpellWords = true };
        Assert.True(Hides(s, System("Drudge Slinker evaded your attack.", ChatMessageType.CombatSelf)));
        Assert.True(Hides(s, System("You resist the spell cast by Drudge Slinker", ChatMessageType.Magic)));
        Assert.True(Hides(s, System("Your spell fizzled.")));
        Assert.True(Hides(s, System("The spell Defender VI on Brass Sceptre has expired.")));
        Assert.False(Hides(s, System("Prodigal Strength has expired.")), "rare expiries stay");
        Assert.True(Hides(s, new ChatLine(ChatMessageType.Spellcasting, "Aerin", "Zojak Equin", SenderGuid: FakeBotHost.Me)));
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Spellcasting, "Mira", "Zojak Equin", SenderGuid: 0x50000002)), "others' words are their own option");
    }

    [Fact]
    public void Text_rules_never_touch_what_people_say()
    {
        var s = new ChatFilterSettings { AttackEvades = true, Fizzles = true };
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Tell, "Mira", "Your spell fizzled. lol", "Tell")));
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Speech, "Mira", "the drudge evaded your attack.")));
    }

    [Fact]
    public void Vendor_tells_and_npc_chatter_by_who_said_them()
    {
        var s = new ChatFilterSettings { VendorTells = true, NpcChatter = true };
        Assert.True(Hides(s, new ChatLine(ChatMessageType.Tell, "Thoran the Grocer", "Come back soon!", "Tell"), SpeakerKind.Vendor));
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Tell, "Mira", "Come back soon!", "Tell"), SpeakerKind.Player));
        Assert.True(Hides(s, new ChatLine(ChatMessageType.Speech, "Town Crier", "Hear ye!"), SpeakerKind.Npc));
    }

    [Fact]
    public void Others_emotes_and_patterns()
    {
        var s = new ChatFilterSettings { OthersEmotes = true, Patterns = ["^WTS ", "[unclosed"] };
        Assert.True(Hides(s, new ChatLine(ChatMessageType.Emote, "Mira", "waves.")));
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Emote, "Aerin", "waves.")));
        Assert.False(Hides(s, new ChatLine(ChatMessageType.Channel, "Torvald", "WTS armor", "Trade")), "patterns see the line as shown: [Trade] Torvald: ...");
        Assert.True(Hides(s, new ChatLine(ChatMessageType.Speech, "", "WTS armor")));
        Assert.Null(ChatFilterRules.Pattern("[unclosed"));
    }

    [Fact]
    public void The_module_looks_up_who_spoke()
    {
        var filter = new ChatFilterModule();
        var host = new FakeBotHost();
        _ = new BotEngine(host, [filter]);
        filter.Settings.VendorTells = true;
        host.Add(new WorldObject(0x7A000001) { Name = "Thoran the Grocer", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Vendor });
        Assert.True(filter.Hides(new ChatLine(ChatMessageType.Tell, "Thoran the Grocer", "Come back soon!", "Tell", SenderGuid: 0x7A000001)));
        Assert.Equal(1, filter.Hidden);
    }

    [Theory]
    [InlineData(0, 0, true, 0)]
    [InlineData(10, 0, true, 20)]
    [InlineData(60, 15, false, 15)]
    [InlineData(60, 0, false, 60)]
    public void Frame_caps(int max, int unfocused, bool focused, int expected) =>
        Assert.Equal(expected, MagClientModule.FpsFor(new MagClientSettings { MaxFps = max, UnfocusedFps = unfocused }, focused));
}
