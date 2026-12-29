using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using Xunit;

namespace AcClient.Core.Tests.Character;

public class SocietyTests
{
    [Theory]
    [InlineData(0, SocietyRank.None, 1)]
    [InlineData(1, SocietyRank.Initiate, 94)]
    [InlineData(95, SocietyRank.Initiate, 0)]
    [InlineData(100, SocietyRank.Initiate, 0)]
    [InlineData(101, SocietyRank.Adept, 194)]
    [InlineData(300, SocietyRank.Adept, 0)]
    [InlineData(301, SocietyRank.Knight, 294)]
    [InlineData(601, SocietyRank.Lord, 394)]
    [InlineData(1000, SocietyRank.Lord, 0)]
    [InlineData(1001, SocietyRank.Master, 0)]
    [InlineData(1500, SocietyRank.Master, 0)]
    public void Standing_gives_the_rank_and_what_is_left(int standing, SocietyRank rank, int toTest)
    {
        var s = new Society("Radiant Blood", standing);
        Assert.Equal(rank, s.Rank);
        Assert.Equal(toTest, s.ToTest);
        Assert.InRange(s.Progress, 0f, 1f);
    }

    [Fact]
    public void Membership_comes_from_the_properties()
    {
        static Society? With(params (uint Key, int Value)[] all) => Society.From(k => all.Any(a => a.Key == k) ? all.First(a => a.Key == k).Value : null);
        Assert.Null(With());
        Assert.Null(With((Society.EldrytchWebProperty, 0)));
        // The faction decides, even with standing left over from another society.
        Assert.Equal("Eldrytch Web, Knight", With((Society.FactionProperty, 2), (Society.CelestialHandProperty, 900), (Society.EldrytchWebProperty, 345))!.Title);
        Assert.Equal("Radiant Blood, Initiate", With((Society.RadiantBloodProperty, 12))!.Title);
        Assert.Equal("Celestial Hand", With((Society.FactionProperty, 1))!.Title);
    }

    [Fact]
    public void A_change_in_standing_refreshes_the_sheet()
    {
        var stats = new CharacterStats();
        Assert.True(stats.SetPropertyInt(Society.CelestialHandProperty, 50));
        Assert.Equal(SocietyRank.Initiate, Society.From(stats.Int)!.Rank);
    }
}
