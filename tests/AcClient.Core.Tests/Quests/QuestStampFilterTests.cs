using AcClient.Core.World.Quests;

namespace AcClient.Core.Tests.Quests;

public class QuestStampFilterTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("/myquests", true)]
    [InlineData("@MyQuests ", true)]
    [InlineData("myquests", false)]
    [InlineData("/say /myquests", false)]
    [InlineData("/", false)]
    [InlineData("", false)]
    public void Knows_the_command(string text, bool request) => Assert.Equal(request, QuestStampFilter.IsRequest(text));

    [Fact]
    public void Stamps_a_meta_asked_for_are_hidden_unless_always_shown()
    {
        var f = new QuestStampFilter();
        Assert.True(f.Hides(ours: false, showAll: false, T0));
        Assert.False(f.Hides(ours: false, showAll: true, T0));
        Assert.True(f.Hides(ours: true, showAll: true, T0));
    }

    [Fact]
    public void Stamps_the_player_asked_for_are_shown_for_a_while()
    {
        var f = new QuestStampFilter();
        f.PlayerTyped("hello", T0);
        Assert.True(f.Hides(false, false, T0));
        f.PlayerTyped("/myquests", T0);
        Assert.False(f.Hides(false, false, T0.AddSeconds(2)));
        Assert.False(f.Hides(true, false, T0.AddSeconds(2))); // even while the journal refreshes too
        Assert.True(f.Hides(false, false, T0.AddSeconds(11)));
    }
}
