using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using Xunit;

namespace AcClient.Core.Tests.Appraisal;

/// <summary>The mouse-over card's lines for things in the world.</summary>
public class HoverInfoTests
{
    [Fact]
    public void MonsterWithoutAnAssessShowsUnknownLevelAndHealth()
    {
        var drudge = new WorldObject(0x80001234) { Name = "Drudge Skulker", Type = ItemType.Creature };
        var lines = HoverInfo.Build(drudge, null, 0.2f, fellow: false, self: false);
        Assert.Equal(("Drudge Skulker", HoverTone.Name), (lines[0].Text, lines[0].Tone));
        Assert.Contains(lines, l => l.Text == "Level ??");
        Assert.Contains(lines, l => l.Text == "Health 20%" && l.Tone == HoverTone.Bad);
        Assert.Contains(lines, l => l.Tone == HoverTone.Hint && l.Text == "Right-click to inspect");
    }

    [Fact]
    public void ItemOnTheGroundShowsKindStackAndValue()
    {
        var coins = new WorldObject(0x80005678) { Name = "Pyreal", Type = ItemType.Money };
        coins.Details.StackSize = 500;
        coins.Details.Value = 500;
        coins.Details.Burden = 0;
        var lines = HoverInfo.Build(coins, null, null, fellow: false, self: false);
        Assert.Contains(lines, l => l.Text == "Money  x500");
        Assert.Contains(lines, l => l.Text == "Value 500" && l.Tone == HoverTone.Dim);
    }

    [Fact]
    public void YourselfHasNoClickHint()
    {
        var me = new WorldObject(0x50000001) { Name = "+Tycel", Type = ItemType.Creature };
        var lines = HoverInfo.Build(me, null, null, fellow: false, self: true);
        Assert.DoesNotContain(lines, l => l.Tone == HoverTone.Hint);
        Assert.Contains(lines, l => l.Text == "You");
    }

    [Theory]
    [InlineData(ItemType.MeleeWeapon, "Weapon")]
    [InlineData(ItemType.Armor, "Armor")]
    [InlineData(ItemType.SpellComponents, "Spell component")]
    [InlineData(ItemType.None, "")]
    public void TypeNames(ItemType type, string name) => Assert.Equal(name, HoverInfo.TypeName(type));
}
