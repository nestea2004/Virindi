using AcClient.Core.Messages;
using AcClient.Core.World.Quests;

namespace AcClient.Core.Tests.Quests;

[Collection("QuestWords")]
public class QuestLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static ChatLine Server(string text) => new(ChatMessageType.Broadcast, "", text);

    // The exact shape of ACE's HandleQuests line: name - N solves (unix)"message" max delta
    private static string AceLine(string name, int solves, DateTimeOffset last, string message, int max, int delta) =>
        $"{name} - {solves} solves ({last.ToUnixTimeSeconds()})\"{message}\" {max} {delta}";

    [Fact]
    public void Parses_an_ace_myquests_line()
    {
        var q = QuestLog.ParseLine(AceLine("academyexittoken", 1, T0, "Received the Academy exit token", 1, 0))!;
        Assert.Equal("academyexittoken", q.Name);
        Assert.Equal(1, q.Solves);
        Assert.Equal(T0, q.LastSolved);
        Assert.Equal("Received the Academy exit token", q.Title);
        Assert.Equal(QuestStatus.Finished, q.StatusAt(T0));
        Assert.Null(QuestLog.ParseLine("You say, \"hello\""));
    }

    [Fact]
    public void A_servers_own_stamps_are_hidden_with_the_rest_but_not_kept()
    {
        const string text = "difficulty-nightmare:award_level275 - 1 solves (1793045783) [custom / no world definition]";
        Assert.True(QuestLog.IsStampLine(text));
        Assert.True(QuestLog.IsStampLine(AceLine("oldquest", 1, T0, "", 1, 0)));
        Assert.False(QuestLog.IsStampLine("You have solved 3 puzzles (well done)"));
        var log = new QuestLog();
        Assert.False(log.Offer(Server(text), T0)); // someone else asked
        log.BeginRefresh(T0);
        Assert.True(log.Offer(Server(text), T0));
        Assert.Empty(log.Quests);
    }

    [Fact]
    public void Cooldown_runs_out()
    {
        var q = QuestLog.ParseLine(AceLine("bloodypillagerkill", 3, T0, "", -1, 3600))!;
        Assert.Equal("Bloodypillagerkill", q.Title);
        Assert.Equal(QuestStatus.Cooldown, q.StatusAt(T0.AddMinutes(30)));
        Assert.Equal(QuestStatus.Ready, q.StatusAt(T0.AddMinutes(61)));
        Assert.Equal(T0.AddHours(1), q.NextSolveAt);
    }

    [Fact]
    public void Own_refresh_lines_are_hidden_and_a_new_quest_is_credited_to_the_last_speaker()
    {
        var log = new QuestLog();
        log.BeginRefresh(T0);
        Assert.True(log.Offer(Server(AceLine("oldquest", 1, T0.AddDays(-3), "", 1, 0)), T0));
        log.Tick(T0.AddSeconds(5));
        Assert.False(log.Refreshing);
        Assert.Null(log.Find("oldquest")!.Giver); // the first look: old quests get no giver

        log.RecordSpeech("Jonathan", "Take this token to the portal.", "Training Academy", T0.AddMinutes(1));
        Assert.False(log.Offer(Server(AceLine("newquest", 0, DateTimeOffset.FromUnixTimeSeconds(0), "", 1, 0)), T0.AddMinutes(2)));
        var fresh = log.Find("newquest")!;
        Assert.Equal("Jonathan", fresh.Giver);
        Assert.Equal("Training Academy", fresh.Place);
        Assert.Single(fresh.Notes);
        Assert.Null(fresh.LastSolved);
        Assert.Equal(QuestStatus.Ready, fresh.StatusAt(T0));
    }

    [Fact]
    public void Disabled_server_is_noticed()
    {
        var log = new QuestLog();
        log.BeginRefresh(T0);
        Assert.True(log.Offer(Server("The command \"myquests\" is not currently enabled on this server."), T0));
        Assert.True(log.ServerDisabled);
        Assert.False(log.Refreshing);
    }

    [Fact]
    public void Round_trips_through_json()
    {
        var log = new QuestLog();
        log.Offer(Server(AceLine("q", 2, T0, "A quest", 5, 60)), T0);
        log.SetTracked("q", true);
        log.RecordSpeech("Ella", "Hello", null, T0);
        var back = QuestLog.FromJson(log.ToJson());
        Assert.True(back.Find("q")!.Tracked);
        Assert.Equal(2, back.Find("q")!.Solves);
        Assert.Single(back.Conversations["Ella"]);
        Assert.Empty(QuestLog.FromJson("not json").Quests);
    }

    [Theory]
    [InlineData("efllcentermanafieldused", "Used Aligned Mana Stone in EF Lower Level Center Aetheria Mana Field", "Aetheria Quest", null)]
    [InlineData("difficulty-torment-iii:fachubcolierportal_flag", "Player is flagged to use the Colier portal", "Colier Portal Access", "Torment III")]
    [InlineData("difficulty-expert:lugianassaultstarted_0913", "quest timer", "Lugianassaultstarted", "Expert")]
    [InlineData("fachubmitemaze", "PERMANENT - FC Branith's Stolen Possessions Quest", "Branith's Stolen Possessions Quest", null)]
    [InlineData("killtaskumbraldrudgecompleted99800193", "", "Killtaskumbraldrudgecompleted", null)]
    [InlineData("spokenbrighteyes", "TBD", "Spokenbrighteyes", null)]
    [InlineData("drudgeplan_start", "Player has started Drudge Plan Quest", "Drudge Plan (Started)", null)]
    [InlineData("lostlorestarted_0712", "Player has starte The Lost Lore Quest", "Lost Lore (Started)", null)]
    [InlineData("oncowtipquest", "Player is on the Cow Tipping quest", "Cow Tipping (In Progress)", null)]
    [InlineData("fachubmosswartcampportal_flag", "Player is flagged to use Mosswart Camp portal", "Mosswart Camp Portal Access", null)]
    [InlineData("ancientgobletpickup", "You have picked up an Ancient Goblet.", "Picked up an Ancient Goblet", null)]
    [InlineData("orbenergycrystal", "Player has been given the new Energy Crystal", "Given the new Energy Crystal", null)]
    [InlineData("fachubcolier", "PERMANENT - FC Colier Mines Quest", "Colier Mines Quest", null)]
    [InlineData("holtburgafrincorn1204", "Retreive Alfrin's Bag of Corn Seed", "Retrieve Alfrin's Bag of Corn Seed", null)]
    [InlineData("loyaltoshade", "LoyalToShade", "Loyaltoshade", null)]
    [InlineData("sanamarunbiddendoor", "The Unbidden Door, Sanamar - repeatable every 20 hours.", "The Unbidden Door, Sanamar", null)]
    [InlineData("killtaskbrassgromniecompleted99800041", "Brass Gromnie Kill Task (NPC 99800041)", "Brass Gromnie Kill Task", null)]
    public void Titles_are_readable(string name, string message, string title, string? realm)
    {
        var q = new QuestEntry { Name = name, Message = message };
        Assert.Equal(title, q.Title);
        Assert.Equal(realm, q.Realm);
    }

    [Fact]
    public void Word_lists_split_run_together_flags()
    {
        try
        {
            QuestWords.Load("serpent\t50\nburial\t40\ngrounds\t60\nstarted\t900\nbluespire\t30\nriketura\t20\nbounty\t80\ns\t100\ncompleted\t500\nhunt\t300\ncount\t400\nsouth\t500\ngolem\t200\ntask\t700\n",
                            "# names\nSerpent Burial Grounds\n");
            Assert.Equal("Serpent Burial Grounds (Started)", new QuestEntry { Name = "difficulty-hard:serpentburialgroundsstarted_0612", Message = "quest timer" }.Title);
            Assert.Equal("Hunt Count South Golem Task", new QuestEntry { Name = "huntcount_southgolemtask" }.Title);
            Assert.Equal("Facility Hub Golem", new QuestEntry { Name = "fachubgolem" }.Title);
            Assert.Equal("Bluespire Riketura's Bounty", new QuestEntry { Name = "bluespireriketurasbounty" }.Title);
            Assert.Equal("End of Days Started", new QuestEntry { Name = "eodstarted_1013" }.Title);
            Assert.Equal("Rynthid Tentacle Weapons Completed", new QuestEntry { Name = "rtwcompleted_1013" }.Title);
            Assert.Equal("ABC Started", new QuestEntry { Name = "abcstarted" }.Title);
            QuestWords.Describe(["Opened a ChestQuestUnlockedLow."]);
            Assert.Equal("Chest Quest Unlocked Low", new QuestEntry { Name = "chestquestunlockedlow" }.Title);
            Assert.Equal("A good description", new QuestEntry { Name = "goldenwhatever", Message = "A good description" }.Title);
        }
        finally { QuestWords.Load(null, null); }
    }
}
