using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Servers;
using AcClient.Core.World.Combat;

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

    // Without the words of the spells in "but": they are compared on their own.
    private static string[] Lines(SpellTable table, IReadOnlySet<uint>? but = null) => table.Spells.Values.OrderBy(s => s.Id).Select(s => string.Join(" | ",
        s.Id, s.Name, but?.Contains(s.Id) == true ? "" : s.Description, s.School, s.IconId, s.Category, s.Flags, s.BaseMana, s.Power, s.Type, s.TargetMask,
        s.DisplayOrder, s.Level, string.Join(",", s.Formula), s.BaseRange, s.RangePerSkill, s.Duration, s.Economy, s.FormulaVersion, s.CasterEffect, s.TargetEffect)).ToArray();

    /// <summary>With the game's file as it was beside the one NinthCircle's patcher wrote: the same spells, field for field.</summary>
    [Fact]
    public void AnUnpatchedFileComesOutAsThePatcherWouldWriteIt()
    {
        if (Table("client_portal.dat.before-ninthcircle") is not { } original || Table("client_portal.dat") is not { } patched || patched.Get(9161) is null) return;
        Assert.Null(original.Get(9001));
        SpellTable fromOriginal = original.For("Tethana"), fromPatched = patched.For("Tethana");
        var texts = original.Spells.Values.Where(s => fromOriginal.Get(s.Id)!.Description != s.Description).Select(s => s.Id).ToHashSet();
        // A file patched by an earlier version has older words on the Fellowship spells; Virindi's are the list's.
        if (patched.Get(9126)!.Description != fromOriginal.Get(9126)!.Description) texts.UnionWith(Enumerable.Range(9126, 36).Select(i => (uint)i));

        Assert.Equal(original.Count + 161, patched.Count);
        Assert.Equal(Lines(patched, texts), Lines(fromOriginal, texts));
        Assert.Equal(Lines(fromOriginal), Lines(fromPatched));
        foreach (string? world in new[] { "DreamWeave", null })
        {
            Assert.Equal(Lines(original), Lines(original.For(world)));
            Assert.Equal(Lines(original), Lines(patched.For(world)));
        }
    }

    [Fact]
    public void TheGamesFellowshipBuffsShowWhatTheyAddOnTethana()
    {
        if (Table("client_portal.dat") is not { } file) return;
        SpellTable here = file.For("Tethana"), elsewhere = file.For("DreamWeave");
        string Text(uint id) => here.Get(id)!.Description;
        Assert.Equal("Enhances the Strength of all Fellowship members by 10 points for 30 minutes, on top of normal buffs.", Text(3175));
        Assert.Equal("Enhances the War Magic skill of all Fellowship members by 30 points for 60 minutes, on top of normal buffs.", Text(4374));
        Assert.Equal("Reduces damage all fellowship members take from acid by 15%, on top of normal protection.", Text(4357));
        Assert.EndsWith("receive a 20% increase to their natural health recovery rate, on top of normal buffs.", Text(3476));
        Assert.Equal("Increases the Strength of all fellowship members by 40 points, on top of normal buffs.", Text(9131)); // level IX's comes from the mod
        // Inferno Ward is of the plain Enchantment type, so the server leaves it as it was.
        Assert.Equal("Reduces damage all fellowship members take from fire by 50%.", Text(3337));

        var changed = elsewhere.Spells.Values.Where(s => Text(s.Id) != s.Description).ToList();
        Assert.Equal(119, changed.Count); // 24 kinds, levels IV to VIII, less Inferno Ward
        Assert.All(changed, s => Assert.True(s.Type == SpellType.FellowEnchantment && s.IsBeneficial && s.Level is >= 4 and <= 8, s.ToString()));
        Assert.Equal(file.Get(3175)!.Description, elsewhere.Get(3175)!.Description);
    }

    /// <summary>The server gives Fellowship buffs kinds of their own (1000 and up), and only in what it sends.</summary>
    [Fact]
    public void ANormalAndAFellowshipBuffOfOneStatStandSideBySide()
    {
        const ushort self = 9001, fellow = 9131, weaker = 4356;
        ActiveEnchantment Active(ushort spell, ushort category, float value, long order) =>
            new(new Enchantment(spell, 1, category, 400, 0, 3600, 0x50000001, Enchantment.BeneficialFlag, 1, value, 0), 3600, order);
        var (buffs, debuffs) = BuffList.Group([Active(self, 1, 80, 1), Active(weaker, 1001, 30, 2), Active(fellow, 1001, 40, 3)]);
        Assert.Empty(debuffs);
        Assert.Equal(new[] { self, fellow }, buffs.Select(b => b.Spell.SpellId));
        Assert.Equal(weaker, Assert.Single(buffs[1].Surpassed).Spell.SpellId); // two Fellowship ones don't add up
    }
}
