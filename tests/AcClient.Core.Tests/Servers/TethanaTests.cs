using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Servers;

namespace AcClient.Core.Tests.Servers;

public class TethanaTests
{
    private static SpellInfo Spell(uint id, string name, string description, uint mana, uint order, double duration = 0, uint icon = 0x06001234) =>
        new(id, name, description, MagicSchool.Creature, icon, 1, SpellFlags.Beneficial | SpellFlags.SelfTargeted, mana, 400, SpellType.Enchantment,
            SpellInfo.CreatureTarget, order, 8, new uint[] { 193, 5, 64 }) { Duration = duration };

    // Strength Self VII and VIII, and a spell in the place after them.
    private static Dictionary<uint, SpellInfo> Game() => new[]
    {
        Spell(2087, "Might of the Lugians", "Increases the caster's Strength by 40 points.", 70, 10, 3600),
        Spell(4325, "Incantation of Strength Self", "Increases the caster's Strength by 45 points.", 80, 11, 5400),
        Spell(5000, "Something Else", "", 1, 12),
    }.ToDictionary(s => s.Id);

    [Theory]
    [InlineData("Tethana", true)]
    [InlineData(" tethana ", true)]
    [InlineData("Tethana Test", false)]
    [InlineData("DreamWeave", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void KnownByTheNameItGivesItself(string? world, bool tethana) => Assert.Equal(tethana, Tethana.Is(world));

    [Fact]
    public void AddsItsSpellsOnTethanaOnly()
    {
        var game = Game();
        var spells = Tethana.SpellsFor("Tethana", game);
        var nine = spells[9001];
        Assert.Equal(("Strength Self IX", "Increases the caster's Strength by 80 points.", 90u, 9), (nine.Name, nine.Description, nine.BaseMana, nine.Level));
        Assert.Equal((10800.0, 13u, 400u), (nine.Duration, nine.DisplayOrder, nine.Power)); // 12 is taken
        Assert.Equal(4, spells.Count);

        foreach (string? world in new[] { "DreamWeave", "", null }) Assert.Equal(game, Tethana.SpellsFor(world, game));
        Assert.Equal(3, game.Count); // the file's own table is left alone
    }

    [Fact]
    public void ALeftoverPatchIsHiddenElsewhereButAnotherServersOwnSpellIsNot()
    {
        var game = Game();
        var patched = new Dictionary<uint, SpellInfo>(game) { [9001] = Spell(9001, "Strength Self IX", "Older words", 1, 40) };
        Assert.Equal(game, Tethana.SpellsFor("DreamWeave", patched));
        Assert.Equal(90u, Tethana.SpellsFor("Tethana", patched)[9001].BaseMana);
        Assert.Equal(4, Tethana.SpellsFor("Tethana", patched).Count);

        var theirs = new Dictionary<uint, SpellInfo>(game) { [9001] = Spell(9001, "Dragon's Breath", "Theirs", 1, 40) };
        Assert.Equal(theirs, Tethana.SpellsFor("DreamWeave", theirs));
        Assert.Equal("Strength Self IX", Tethana.SpellsFor("Tethana", theirs)[9001].Name);
    }

    private static SpellTable? Table(string file)
    {
        if (!File.Exists(TestDats.File(file))) return null;
        using var dat = new DatDatabase(TestDats.File(file));
        return SpellTable.Load(dat);
    }

    private static string[] Lines(SpellTable table) => table.Spells.Values.OrderBy(s => s.Id).Select(s => string.Join(" | ",
        s with { Formula = [] }, s.Description, s.IconId, s.Category, s.Flags, s.BaseMana, s.Power, s.Type, s.TargetMask, s.DisplayOrder, s.Level,
        string.Join(",", s.Formula), s.BaseRange, s.RangePerSkill, s.Duration, s.Economy, s.FormulaVersion, s.CasterEffect, s.TargetEffect)).ToArray();

    /// <summary>With the game's file as it was beside the one NinthCircle's patcher wrote: the same spells, field for field.</summary>
    [Fact]
    public void AnUnpatchedFileComesOutAsThePatcherWouldWriteIt()
    {
        if (Table("client_portal.dat.before-ninthcircle") is not { } original || Table("client_portal.dat") is not { } patched || patched.Get(9161) is null) return;
        Assert.Null(original.Get(9001));
        string[] game = Lines(original), all = Lines(patched);
        Assert.Equal(game.Length + 161, all.Length);

        Assert.Equal(all, Lines(original.For("Tethana")));
        Assert.Equal(all, Lines(patched.For("Tethana")));
        Assert.Equal(game, Lines(original.For("DreamWeave")));
        Assert.Equal(game, Lines(patched.For("DreamWeave")));
        Assert.Equal(game, Lines(patched.For(null)));
    }
}
