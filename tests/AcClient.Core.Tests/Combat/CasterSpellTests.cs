using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

public class CasterSpellTests
{
    private const uint Me = 0x50000001, Foe = 0x80000001;

    private static SpellInfo Spell(SpellFlags flags, uint targets) =>
        new(1, "Test", "", MagicSchool.War, 0, 0, flags, 0, 0, SpellType.Projectile, targets, 0, 1, Array.Empty<uint>());

    [Theory]
    [InlineData(0, -1, 3, true, CasterSpell.Index)]
    [InlineData(CasterSpell.Index, 1, 3, true, 0)]
    [InlineData(CasterSpell.Index, -1, 3, true, 2)]
    [InlineData(2, 1, 3, true, CasterSpell.Index)]
    [InlineData(1, 1, 3, true, 2)]
    [InlineData(2, 1, 3, false, 0)]
    [InlineData(0, -1, 3, false, 2)]
    [InlineData(-1, 1, 3, true, 0)]
    [InlineData(-1, -1, 3, true, 2)]
    [InlineData(-1, 1, 0, true, CasterSpell.Index)]
    [InlineData(CasterSpell.Index, 1, 0, true, CasterSpell.Index)]
    [InlineData(-1, 1, 0, false, -1)]
    public void Steps_through_the_caster_spell_and_the_bar(int current, int step, int count, bool has, int expected) =>
        Assert.Equal(expected, CasterSpell.Step(current, step, count, has, 0));

    [Fact]
    public void Aims_by_the_kind_of_spell()
    {
        var harm = Spell(0, 0x10);
        var help = Spell(SpellFlags.Beneficial, 0x10);
        var self = Spell(SpellFlags.SelfTargeted, 0x10);
        var recall = Spell(0, 0);
        Assert.Equal(Foe, CasterSpell.Target(harm, Me, Foe));
        Assert.Null(CasterSpell.Target(harm, Me, null));
        Assert.Equal(Me, CasterSpell.Target(help, Me, null));
        Assert.Equal(Me, CasterSpell.Target(self, Me, Foe));
        Assert.Equal(Me, CasterSpell.Target(recall, Me, Foe));
        Assert.Null(CasterSpell.Target(null, Me, null));
    }

    [Fact]
    public void Finds_only_a_caster_the_player_wields()
    {
        var mine = new WorldObject(1) { Type = ItemType.Caster, WielderId = Me };
        WorldObject[] others = { new(2) { Type = ItemType.Caster, ContainerId = Me }, new(3) { Type = ItemType.Caster, WielderId = Foe }, new(4) { Type = ItemType.MeleeWeapon, WielderId = Me } };
        Assert.Null(CasterSpell.Wielded(others, Me));
        Assert.Same(mine, CasterSpell.Wielded(others.Append(mine), Me));
    }
}
