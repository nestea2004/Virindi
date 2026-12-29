using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Tests.Combat;

public class SpellBarSetTests
{
    private static SpellInfo Spell(uint id, string name, int level, uint category, SpellFlags flags = SpellFlags.Beneficial, SpellType type = SpellType.Enchantment, uint icon = 1) =>
        new(id, name, "", MagicSchool.Creature, icon, category, flags, 10, (uint)level * 50, type, 0x10, 0, level, Array.Empty<uint>());

    private static readonly Dictionary<uint, SpellInfo> Table = new[]
    {
        Spell(1, "Strength Self I", 1, 1), Spell(6, "Strength Self VI", 6, 1), Spell(8, "Incantation of Strength Self", 8, 1),
        Spell(20, "Flame Bolt VI", 6, 121, SpellFlags.None, SpellType.Projectile),
        Spell(21, "Flame Arc VI", 6, 121, SpellFlags.NonTrackingProjectile, SpellType.Projectile),
        Spell(30, "Lifestone Recall", 5, 200, type: SpellType.PortalRecall), Spell(31, "Portal Recall", 6, 200, type: SpellType.PortalRecall),
    }.ToDictionary(s => s.Id);

    private static Spellbook Book(uint[] known, params uint[][] bars)
    {
        var book = new Spellbook();
        book.Reset(known, bars);
        return book;
    }

    /// <summary>Runs a plan as the server does.</summary>
    private static void Run(SpellBarPlan plan, Spellbook book)
    {
        foreach (var s in plan.Steps)
            if (s.Position is { } at) Assert.Equal(at, book.PlaceOnBar(s.Bar, at, s.SpellId));
            else Assert.True(book.RemoveFromBar(s.Bar, s.SpellId));
    }

    [Fact]
    public void SavedBarsLoadOnAnotherCharacter()
    {
        var set = SpellBarSet.FromJson(SpellBarSet.Of("Mage", Book([1, 6, 20, 30], [6, 20], [], [30, 6])).ToJson())!;
        Assert.Equal("Mage", set.Name);
        Assert.Equal(4, set.Count);

        var other = Book([1, 6, 20, 30, 31], [6, 31, 1], [31]);
        var plan = SpellBarPlan.For(set, other, Table);
        Assert.Empty(plan.Missing);
        Run(plan, other);
        Assert.Equal(new uint[] { 6, 20 }, other.Bar(0));
        Assert.Empty(other.Bar(1));
        Assert.Equal(new uint[] { 30, 6 }, other.Bar(2));
        Assert.Empty(SpellBarPlan.For(set, other, Table).Steps); // already right: nothing to send
    }

    [Fact]
    public void AnUnknownSpellBecomesTheBestKnownLevelOfIt()
    {
        var set = new SpellBarSet("x", [[8, 21, 30]]);
        var book = Book([1, 6, 20, 31]);
        var plan = SpellBarPlan.For(set, book, Table);
        Assert.Equal([(8u, 6u)], plan.Swapped);
        Assert.Equal([21u, 30u], plan.Missing); // a bolt is not an arc, one recall is not another
        Run(plan, book);
        Assert.Equal(new uint[] { 6 }, book.Bar(0));
    }

    [Fact]
    public void ASwapNeverPutsASpellOnTheBarTwice()
    {
        var book = Book([1, 6]);
        Run(SpellBarPlan.For(new SpellBarSet("x", [[8, 6, 1]]), book, Table), book);
        Assert.Equal(new uint[] { 6, 1 }, book.Bar(0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("{}")]
    [InlineData("[1]")]
    public void OtherFilesAreNotSets(string json) => Assert.Null(SpellBarSet.FromJson(json));

    [Fact]
    public void NamesBecomeSafeFileNames()
    {
        Assert.Equal("War mage", SpellBarSet.FileName(" War mage? "));
        Assert.Equal("etc", SpellBarSet.FileName("../../etc"));
        Assert.Equal("", SpellBarSet.FileName("..."));
    }

    private static readonly string Portal = TestDats.File("client_portal.dat");

    [Fact]
    public void LevelsOfOneSpellMatchInTheRealTable()
    {
        if (!File.Exists(Portal)) return;
        using var dat = new DatDatabase(Portal);
        var spells = SpellTable.Load(dat)!.Spells.Values.ToList();
        bool Same(string a, string b) => spells.Any(x => x.Name == a && spells.Any(y => y.Name == b && SpellBarPlan.IsSameSpell(x, y)));
        Assert.True(Same("Strength Self VI", "Might of the Lugians"));
        Assert.True(Same("Strength Self I", "Incantation of Strength Self"));
        Assert.True(Same("Flame Bolt I", "Incantation of Flame Bolt"));
        Assert.False(Same("Flame Bolt VI", "Flame Arc VI"));
        Assert.False(Same("Stamina to Mana Self VI", "Stamina to Health Self VI"));
        Assert.False(Same("Heal Self VI", "Heal Other VI"));
        Assert.False(Same("Strength Self VI", "Endurance Self VI"));
    }
}
