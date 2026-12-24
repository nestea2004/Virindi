using AcClient.Core.World.Quests;

namespace AcClient.Core.Tests.Quests;

public class QuestCatalogTests
{
    private const string Csv =
        "QuestFlag,Server,Verified Conquest,Verified Levistras,Quest,Url,Info,Hint,Repeatable\n" +
        "thrungusstart,,Verified,,Death's Allure,https://x,Hand lifestone chips to Baby Thrungus.,\"Speak with Hermit 94.2N 43.0W - Thrungus Hole 94.2N 43.0W - hand Bag of Life Stone Chips to six Baby Thrungus\",TRUE\n" +
        "thrunguswait,,,,Death's Allure,https://x,Timer,,TRUE\n" +
        "graveflag,,,,Geraine's Hosts,https://x,\"Flagged to enter, see Mhoire Soldier.\",Graveyard 65.4S 44.0W - Speak with Mhoire Soldier,FALSE\n" +
        "serveronly,Conquest,,,Server Quest,https://x,Only there,,FALSE\n";

    [Fact]
    public void Groups_flags_into_quests_and_reads_the_walkthrough()
    {
        var catalog = QuestCatalog.Parse(Csv);
        Assert.Equal(2, catalog.Quests.Count);
        var allure = catalog.ForFlag("difficulty-hard:thrunguswait")!;
        Assert.Equal("Death's Allure", allure.Name);
        Assert.Equal(["thrungusstart", "thrunguswait"], allure.Flags);
        Assert.True(allure.Repeatable);
        Assert.Null(allure.Place);
        Assert.Equal("94.2N 43.0W", allure.Coordinates);
        Assert.Equal("Hand Bag of Life Stone Chips to six Baby Thrungus", allure.Steps[2]);
        var hosts = catalog.ForFlag("graveflag")!;
        Assert.Equal("Graveyard", hosts.Place);
        Assert.Equal("65.4S 44.0W", hosts.Coordinates);
        Assert.Equal("Flagged to enter, see Mhoire Soldier.", hosts.Info);
    }

    [Fact]
    public void A_quest_is_picked_up_when_any_of_its_flags_is_held_in_any_realm()
    {
        var catalog = QuestCatalog.Parse(Csv);
        Assert.Equal(["Death's Allure", "Geraine's Hosts"], catalog.NotPickedUp([]).Select(q => q.Name));
        Assert.Equal(["Geraine's Hosts"], catalog.NotPickedUp(["difficulty-torment:thrunguswait"]).Select(q => q.Name));
    }
}
