using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

/// <summary>The buff bar's collapsed form: one row, item spells and the overflow folded into a "+N" icon.</summary>
public class BuffFoldTests
{
    private static BuffList.Buff Timed(ushort spell, double remaining, bool good = true) => Make(spell, remaining, remaining, good);

    private static BuffList.Buff Item(ushort spell) => Make(spell, -1, double.PositiveInfinity, good: true);

    private static BuffList.Buff Vitae() =>
        new(new ActiveEnchantment(new Enchantment(Enchantment.VitaeSpell, 0, 204, 0, 0, -1, 0, 0, 0, 0.95f, 0), double.PositiveInfinity, 99),
            Array.Empty<ActiveEnchantment>());

    private static BuffList.Buff Make(ushort spell, double duration, double remaining, bool good) =>
        new(new ActiveEnchantment(new Enchantment(spell, 1, spell, 100, 0, duration, 0x50000001, good ? Enchantment.BeneficialFlag : 0, 1, 0, 0), remaining, spell),
            Array.Empty<ActiveEnchantment>());

    private static ushort[] Ids(IEnumerable<BuffList.Buff> list) => list.Select(b => b.Spell.SpellId).ToArray();

    [Fact]
    public void NothingFoldsWhenItFits()
    {
        var list = new[] { Timed(1, 600), Timed(2, 300), Item(3) };
        var (shown, folded) = BuffList.Fold(list, 4);
        Assert.Equal(new ushort[] { 1, 2, 3 }, Ids(shown));
        Assert.Empty(folded);
    }

    [Fact]
    public void TwoOrMoreItemSpellsFoldEvenWhenTheyFit()
    {
        var list = new[] { Timed(1, 600), Item(2), Item(3) };
        var (shown, folded) = BuffList.Fold(list, 12);
        Assert.Equal(new ushort[] { 1 }, Ids(shown));
        Assert.Equal(new ushort[] { 2, 3 }, Ids(folded));
    }

    [Fact]
    public void OverflowKeepsTheSoonestToRunOutInCastOrder()
    {
        var list = new[] { Timed(1, 2000), Timed(2, 40), Timed(3, 900), Timed(4, 10), Timed(5, 3000) };
        var (shown, folded) = BuffList.Fold(list, 4); // three icons and the "+N"
        Assert.Equal(new ushort[] { 2, 3, 4 }, Ids(shown));
        Assert.Equal(new ushort[] { 1, 5 }, Ids(folded));
    }

    [Fact]
    public void ItemSpellsFoldBeforeTimedOnes()
    {
        var list = new[] { Item(1), Timed(2, 3000), Item(3), Timed(4, 100), Timed(5, 200) };
        var (shown, folded) = BuffList.Fold(list, 3);
        Assert.Equal(new ushort[] { 4, 5 }, Ids(shown));
        Assert.Equal(new ushort[] { 1, 2, 3 }, Ids(folded));
    }

    [Fact]
    public void VitaeIsKeptWhenDebuffsFold()
    {
        var list = new[] { Timed(1, 50, good: false), Timed(2, 500, good: false), Timed(3, 20, good: false), Vitae() };
        var (shown, folded) = BuffList.Fold(list, 3);
        // Two kept beside the fold tab: vitae, then the one running out soonest.
        Assert.Equal(new ushort[] { 3, Enchantment.VitaeSpell }, Ids(shown));
        Assert.Equal(new ushort[] { 1, 2 }, Ids(folded));

        var (all, none) = BuffList.Fold(list, 4);
        Assert.Equal(4, all.Count);
        Assert.Empty(none);
    }

    [Fact]
    public void OneSlotFoldsEverything()
    {
        var list = new[] { Timed(1, 50), Timed(2, 60) };
        var (shown, folded) = BuffList.Fold(list, 1);
        Assert.Empty(shown);
        Assert.Equal(2, folded.Count);
    }
}
