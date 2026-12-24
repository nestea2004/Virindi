using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

/// <summary>The buff bar's options: hiding item spells (never vitae), the vitae penalty, and the expiry blink.</summary>
public class BuffBarFilterTests
{
    private static ActiveEnchantment Active(ushort spell, ushort category, double duration, bool good, float value = 0, long order = 0) =>
        new(new Enchantment(spell, 1, category, 100, 0, duration, 0x50000001, good ? Enchantment.BeneficialFlag : 0, 1, value, 0),
            duration < 0 ? double.PositiveInfinity : duration, order);

    private static ActiveEnchantment Vitae(float value) =>
        new(new Enchantment(Enchantment.VitaeSpell, 0, 204, 0, 0, -1, 0, 0, 0, value, 0), double.PositiveInfinity, 99);

    [Fact]
    public void HidingItemSpellsKeepsTimedSpellsAndVitae()
    {
        var all = new[] { Active(2, 7, 1800, good: true), Active(3, 8, -1, good: true), Active(4, 9, 600, good: false), Vitae(0.9f) };

        var shown = BuffList.Visible(all, showItemSpells: false).Select(a => a.Spell.SpellId).ToList();
        Assert.Equal(new ushort[] { 2, 4, Enchantment.VitaeSpell }, shown);
        Assert.Equal(4, BuffList.Visible(all, showItemSpells: true).Count());

        var (buffs, debuffs) = BuffList.Group(BuffList.Visible(all, showItemSpells: false));
        Assert.Single(buffs);
        Assert.True(debuffs[0].Spell.IsVitae); // vitae first among debuffs
    }

    [Fact]
    public void TheSpellTableDecidesBuffOrDebuffWhenTheServerLeavesTheBitOff()
    {
        // Spell 2 arrives without the beneficial bit, but the spell table calls it a buff;
        // spell 5 isn't in the table, so its own bit decides. Vitae stays a debuff.
        var all = new[] { Active(2, 7, 1800, good: false), Active(4, 9, 600, good: false), Active(5, 10, 300, good: true), Vitae(0.9f) };
        bool? table(ushort id) => id switch { 2 => true, 4 => false, Enchantment.VitaeSpell => true, _ => null };

        var (buffs, debuffs) = BuffList.Group(all, table);
        Assert.Equal(new ushort[] { 2, 5 }, buffs.Select(b => b.Spell.SpellId).OrderBy(i => i).ToArray());
        Assert.Equal(new ushort[] { Enchantment.VitaeSpell, 4 }, debuffs.Select(b => b.Spell.SpellId).ToArray());
    }

    [Fact]
    public void VitaeIsNeverFoldedAway()
    {
        var all = new[] { Active(4, 9, 600, good: false), Active(5, 10, 300, good: false), Active(6, 11, 60, good: false), Vitae(0.85f) };
        var (_, debuffs) = BuffList.Group(all);
        var (shown, folded) = BuffList.Fold(debuffs, 2);
        Assert.Contains(shown, b => b.Spell.IsVitae);
        Assert.DoesNotContain(folded, b => b.Spell.IsVitae);
    }

    [Fact]
    public void VitaeIsNotAnItemSpell()
    {
        Assert.False(Vitae(0.95f).Spell.IsItemSpell);
        Assert.True(Vitae(0.95f).Spell.IsPermanent);
        Assert.True(Active(3, 8, -1, good: true).Spell.IsItemSpell);
        Assert.False(Active(2, 7, 1800, good: true).Spell.IsItemSpell);
    }

    [Theory]
    [InlineData(0.95f, 5)]
    [InlineData(0.6f, 40)]
    [InlineData(1f, 0)]
    public void VitaePenaltyInWholePercent(float statMod, int percent) =>
        Assert.Equal(percent, Vitae(statMod).Spell.VitaePenaltyPercent);

    [Fact]
    public void OnlyVitaeHasAPenalty() => Assert.Equal(0, Active(2, 7, 1800, good: false, value: 0.5f).Spell.VitaePenaltyPercent);

    [Theory]
    [InlineData(14.9, true)]
    [InlineData(0.5, true)]
    [InlineData(15, false)]
    [InlineData(600, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void ExpiringInTheLastFifteenSeconds(double remaining, bool expiring) =>
        Assert.Equal(expiring, BuffList.IsExpiring(remaining));
}
