using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

public class CastTrackerTests
{
    private static SpellInfo Spell(int level, SpellFlags flags = SpellFlags.None, uint targets = 0x10, SpellType type = SpellType.Enchantment) =>
        new(1, "Test Spell", "", MagicSchool.Creature, 0, 1, flags, 10, 1, type, targets, 0, level, Array.Empty<uint>());

    [Fact]
    public void Fill_follows_the_estimate_and_holds_short_of_full_until_the_answer()
    {
        var t = new CastTracker();
        t.Begin(1, "Strength Self I", 2.0);
        t.Tick(1.0);
        Assert.Equal(0.5, t.Progress, 3);
        t.Tick(2.0);
        Assert.Equal(CastTracker.HoldFraction, t.Progress, 3);
        Assert.Equal(CastPhase.Casting, t.Phase);
        Assert.True(t.Awaiting);
    }

    [Fact]
    public void A_clean_UseDone_is_a_success_and_ends_the_wait()
    {
        var t = new CastTracker();
        t.Begin(1, "x", 2.0);
        Assert.True(t.OnUseDone(0));
        Assert.Equal(CastPhase.Succeeded, t.Phase);
        Assert.Equal(1, t.Progress);
        Assert.False(t.Awaiting);
        Assert.False(t.OnUseDone(0)); // a later use's UseDone is not ours
    }

    [Fact]
    public void A_you_cast_notice_succeeds_at_once_but_still_waits_for_UseDone()
    {
        var t = new CastTracker();
        t.Begin(1, "x", 2.0);
        Assert.True(t.OnNotice("You cast Strength Self I on yourself"));
        Assert.Equal(CastPhase.Succeeded, t.Phase);
        Assert.True(t.Awaiting);
        t.OnUseDone(0);
        Assert.False(t.Awaiting);
        Assert.Equal(CastPhase.Succeeded, t.Phase);
    }

    [Fact]
    public void A_fizzle_notice_fails_and_a_following_clean_UseDone_does_not_undo_it()
    {
        var t = new CastTracker();
        t.Begin(1, "x", 2.0);
        t.Tick(1.0);
        Assert.True(t.OnNotice("Your spell fizzled."));
        t.OnUseDone(0);
        Assert.Equal(CastPhase.Failed, t.Phase);
        Assert.Equal(CastFailure.Fizzled, t.Failure);
        Assert.Equal(0.5, t.Progress, 3); // the bar stops where it was
    }

    [Theory]
    [InlineData(0x0401u, CastFailure.NotEnoughMana)]
    [InlineData(0x0400u, CastFailure.MissingComponents)]
    [InlineData(0x0402u, CastFailure.Fizzled)]
    [InlineData(0x0406u, CastFailure.OutOfRange)]
    [InlineData(0x040Au, CastFailure.NotReady)]
    [InlineData(0x001Du, CastFailure.Busy)]
    public void UseDone_errors_name_the_failure(uint error, CastFailure expected)
    {
        var t = new CastTracker();
        t.Begin(1, "x", 2.0);
        t.OnUseDone(error);
        Assert.Equal(CastPhase.Failed, t.Phase);
        Assert.Equal(expected, t.Failure);
        Assert.NotEqual("", t.FailureText);
    }

    [Fact]
    public void Unrelated_chat_is_ignored_and_nothing_is_read_when_idle()
    {
        var t = new CastTracker();
        Assert.False(t.OnNotice("Your spell fizzled."));
        t.Begin(1, "x", 2.0);
        Assert.False(t.OnNotice("Drudge Skulker says, \"Grr\""));
        Assert.Equal(CastPhase.Casting, t.Phase);
    }

    [Fact]
    public void Resists_and_disruption_are_failures()
    {
        Assert.Equal(CastFailure.Resisted, CastTracker.FailureOf("Drudge Skulker resists your spell"));
        Assert.Equal(CastFailure.Interrupted, CastTracker.FailureOf("Your movement disrupted spell casting!"));
        Assert.Equal(CastFailure.None, CastTracker.FailureOf("You cast Flame Bolt I"));
    }

    [Fact]
    public void No_answer_gives_up_quietly()
    {
        var t = new CastTracker();
        t.Begin(1, "x", 1.0);
        t.Tick(CastTracker.MinimumTimeout + 0.1);
        Assert.False(t.Awaiting);
        Assert.Equal(CastPhase.Idle, t.Phase);
    }

    [Fact]
    public void Higher_levels_take_longer_and_fast_cast_is_quick()
    {
        Assert.True(CastTracker.EstimateSeconds(Spell(7)) > CastTracker.EstimateSeconds(Spell(1)));
        Assert.True(CastTracker.EstimateSeconds(Spell(7, SpellFlags.FastCast)) < CastTracker.EstimateSeconds(Spell(1)));
    }

    [Fact]
    public void Roman_levels_and_targets()
    {
        Assert.Equal("VII", SpellText.Roman(7));
        Assert.Equal("", SpellText.Roman(0));
        Assert.Equal("Self", SpellText.Targets(Spell(1, SpellFlags.SelfTargeted | SpellFlags.Beneficial)));
        Assert.Equal("Hostile creature", SpellText.Targets(Spell(1)));
        Assert.Equal("Creature (yourself or another)", SpellText.Targets(Spell(1, SpellFlags.Beneficial)));
        Assert.Equal("Weapon or caster", SpellText.Targets(Spell(1, SpellFlags.Beneficial, 0x8101)));
        Assert.Equal("None (portal magic)", SpellText.Targets(Spell(1, SpellFlags.SelfTargeted, 0, SpellType.PortalRecall)));
    }

    [Fact]
    public void Usability_flags_unknown_spells_then_low_mana()
    {
        Assert.Equal(SpellUsability.NotKnown, SpellUse.Check(false, 10, 100));
        Assert.Equal(SpellUsability.LowMana, SpellUse.Check(true, 50, 49));
        Assert.Equal(SpellUsability.Ready, SpellUse.Check(true, 50, 50));
        Assert.Equal(SpellUsability.Ready, SpellUse.Check(true, 0, 0));
    }
}
