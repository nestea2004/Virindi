using AcClient.Core.World.Map;
using Xunit;

namespace AcClient.Core.Tests.Sound;

public class MusicMoodTests
{
    [Fact]
    public void A_place_counts_once_you_stay()
    {
        var m = new MusicMood();
        Assert.Equal(MusicPlace.Login, m.Place);
        m.At(MusicPlace.Town, 100); // into the world: at once
        Assert.Equal(MusicPlace.Town, m.Place);
        m.At(MusicPlace.Wilderness, 200); m.At(MusicPlace.Wilderness, 203);
        m.At(MusicPlace.Town, 204); // back over the edge
        m.At(MusicPlace.Wilderness, 205); m.At(MusicPlace.Wilderness, 208);
        Assert.Equal(MusicPlace.Town, m.Place);
        m.At(MusicPlace.Wilderness, 209);
        Assert.Equal(MusicPlace.Wilderness, m.Place);
        m.At(MusicPlace.Login, 210);
        Assert.Equal(MusicPlace.Login, m.Place);
    }

    [Fact]
    public void A_fight_lasts_until_it_has_been_quiet()
    {
        var m = new MusicMood();
        m.At(MusicPlace.Dungeon, 10);
        Assert.False(m.Fighting(10));
        m.Fought(11);
        Assert.True(m.Fighting(11));
        m.Fought(20);
        Assert.True(m.Fighting(31));
        Assert.False(m.Fighting(32));
        m.Fought(40);
        m.At(MusicPlace.Login, 41);
        Assert.False(m.Fighting(41));
    }

    [Fact]
    public void Every_track_plays_before_one_repeats()
    {
        var deck = new MusicDeck(new Random(3));
        string[] tracks = ["a", "b", "c", "d"];
        string? last = null;
        for (int round = 0; round < 50; round++)
        {
            var heard = new HashSet<string>();
            for (int i = 0; i < 4; i++)
            {
                string t = deck.Next(tracks)!;
                Assert.NotEqual(last, t);
                Assert.True(heard.Add(t));
                last = t;
            }
        }
        Assert.Equal("z", deck.Next(["z"]));
        Assert.Equal("z", deck.Next(["z"])); // the only one: again
        Assert.Null(deck.Next([]));
    }
}
