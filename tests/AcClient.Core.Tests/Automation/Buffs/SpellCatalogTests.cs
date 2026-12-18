using AcClient.Core.Automation.Buffs;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class SpellCatalogTests
{
    [Fact]
    public void Groups_levels_into_families_with_the_lore_names()
    {
        var catalog = new SpellCatalog(Spells().Values);
        var strength = catalog.Family("Strength Self")!;
        Assert.Equal(new[] { Str1, Str6, Str7, Str8 }, strength.Members.Select(m => m.Id).Order());
        Assert.True(strength.Self);
        Assert.Equal(new[] { StrOther1, StrOther6 }, catalog.Family("Strength Other")!.Members.Select(m => m.Id).Order());
        Assert.Same(strength, catalog.FamilyOf(Str7));
        Assert.Contains(catalog.Family(VitalSpells.StaminaToMana)!.Members, m => m.Id == S2M7); // Meditative Trance
        Assert.Contains(catalog.Family(VitalSpells.HealSelf)!.Members, m => m.Id == HealSelf7);
    }

    [Theory]
    [InlineData("Strength Self VI", "Strength Self", true)]
    [InlineData("Incantation of Strength Self", "Strength Self", true)]
    [InlineData("Might of the Lugians", "Might of the Lugians", false)]
    public void Strips_numerals_and_incantations(string spell, string family, bool numbered)
    {
        Assert.Equal(family, SpellCatalog.BaseName(spell, out bool n));
        Assert.Equal(numbered, n);
    }

    [Fact]
    public void Picks_the_highest_level_known_at_or_under_the_cap()
    {
        var kit = new BuffsTestKit();
        var catalog = SpellCatalog.For(kit.Host);
        var book = kit.Host.Spellbook;
        Assert.Equal(Str8, catalog.Best("Strength Self", book, 8)!.Id);
        Assert.Equal(Str7, catalog.Best("Strength Self", book, 7)!.Id);
        Assert.Equal(Str6, catalog.Best("Strength Self", book, 6)!.Id);
        Assert.Equal(Str1, catalog.Best("Strength Self", book, 5)!.Id);

        kit.Forget(Str7, Str8);
        Assert.Equal(Str6, catalog.Best("Strength Self", book, 8)!.Id);
        kit.Forget(Str1, Str6);
        Assert.Null(catalog.Best("Strength Self", book, 8));
    }
}
