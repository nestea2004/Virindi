using AcClient.Core.World.Character;
using Xunit;

namespace AcClient.Core.Tests.World.Character;

public class CharacterInfoTests
{
    private static CharacterStats Sheet()
    {
        var s = new CharacterStats();
        s.SetPropertyInt(CharacterInfo.CreationTimestamp, 1797273779); // 2026-12-14 18:42:59 UTC
        s.SetPropertyInt(CharacterStats.PropAge, 1 * 86400 + 11 * 3600 + 22 * 60 + 4);
        s.SetPropertyInt(CharacterStats.PropDeaths, 13);
        s.SetPropertyInt(CharacterInfo.Enlightenment, 5);
        s.SetPropertyInt(CharacterInfo.ChessRank, 1400);
        s.SetPropertyInt(CharacterInfo.FishingSkill, 0);
        s.SetPropertyInt(CharacterInfo.MeleeMastery, 2);
        s.SetPropertyInt(CharacterInfo.RangedMastery, 12);
        s.SetPropertyInt(231, 3); // fewer items dropped on death
        s.SetPropertyInt(333, 5); // Aura of Valor
        s.SetPropertyInt(339, 5); // Aura of Mana Flow: 5 points, a rating of 25
        s.SetAttribute(AttributeId.Strength, 290, 10, 0);
        s.SetAttribute(AttributeId.Endurance, 200, 100, 0);
        return s;
    }

    private static List<string> Lines(CharacterStats s, (int, int)? burden = null) =>
        CharacterInfo.Paragraphs(s, TimeZoneInfo.Utc, burden).SelectMany(p => p).ToList();

    [Fact]
    public void Birth_time_played_deaths_and_enlightenment()
    {
        var lines = Lines(Sheet());
        Assert.Contains("You were born on 12/14/2026 6:42:59 PM.", lines);
        Assert.Contains("You have played for 1 day 11 hours 22 minutes 4 seconds.", lines);
        Assert.Contains("You have died 13 times.", lines);
        Assert.Contains("Enlightenment Tiers: 5", lines);
    }

    [Fact]
    public void Innate_attributes_games_and_masteries()
    {
        var lines = Lines(Sheet());
        Assert.Contains("Innate Strength: 10", lines);
        Assert.Contains("Innate Endurance: 100", lines);
        Assert.Contains("Chess Rank: 1,400", lines);
        Assert.Contains("Fishing Skill: 0", lines);
        Assert.Contains("Your melee mastery is Swords.", lines);
        Assert.Contains("Your ranged mastery is Magical Spells.", lines);
    }

    [Fact]
    public void Augmentations_and_luminance_auras_with_what_they_do()
    {
        var lines = Lines(Sheet());
        Assert.Contains("You drop fewer items on death (3).", lines);
        Assert.Contains("Aura of Valor. Your damage rating is increased by 5.", lines);
        Assert.Contains("Aura of Mana Flow. Your items use less mana, by a rating of 25.", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("Aura of Glory"));
    }

    [Theory]
    [InlineData(100u, 100u, "Poor")]
    [InlineData(150u, 120u, "Mediocre")]
    [InlineData(300u, 200u, "Indomitable")]
    public void Resistance_grades_come_from_strength_and_endurance(uint strength, uint endurance, string grade) =>
        Assert.Equal(grade, CharacterInfo.ResistanceGrade(strength, endurance));

    [Fact]
    public void Regeneration_counts_endurance_twice()
    {
        Assert.Equal("Poor", CharacterInfo.RegenerationGrade(100, 50));
        Assert.Equal("Indomitable", CharacterInfo.RegenerationGrade(300, 290));
        Assert.Contains("Regeneration Bonus: Indomitable", Lines(Sheet())); // 300 + 2 x 300
    }

    [Fact]
    public void Burden_shows_when_known_and_unsent_things_are_left_out()
    {
        Assert.Contains("Burden: 4,500 of 6,000 (75%)", Lines(Sheet(), (4500, 6000)));
        var empty = Lines(new CharacterStats());
        Assert.DoesNotContain(empty, l => l.StartsWith("You were born") || l.StartsWith("Chess") || l.StartsWith("Luminance"));
    }
}
