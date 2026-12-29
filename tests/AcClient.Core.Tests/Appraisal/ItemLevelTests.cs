using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using Xunit;

namespace AcClient.Core.Tests.Appraisal;

public class ItemLevelTests
{
    private static ItemAppraisal Item(int max, int style, long unit, long? xp)
    {
        var a = new ItemAppraisal { Guid = 1, Success = true };
        (a.Ints[Prop.Int.ItemMaxLevel], a.Ints[ItemLevel.XpStyle], a.Int64s[ItemLevel.BaseXp]) = (max, style, unit);
        if (xp is { } x) a.Int64s[ItemLevel.TotalXp] = x;
        return a;
    }

    [Theory]
    // Each level twice the last: 1, 3, 7, 15, 31 thousand.
    [InlineData(2, 5, 0, 0, 1000)]
    [InlineData(2, 5, 999, 0, 1000)]
    [InlineData(2, 5, 1000, 1, 3000)]
    [InlineData(2, 5, 2999, 1, 3000)]
    [InlineData(2, 5, 3000, 2, 7000)]
    [InlineData(2, 5, 15000, 4, 31000)]
    [InlineData(2, 5, 31000, 5, 31000)]
    // Even steps.
    [InlineData(1, 5, 2999, 2, 3000)]
    [InlineData(1, 5, 5000, 5, 5000)]
    // Even steps with one extra after the first.
    [InlineData(3, 5, 2999, 1, 3000)]
    [InlineData(3, 5, 3000, 2, 4000)]
    public void Level_and_next_total(int style, int max, long xp, int level, long next)
    {
        var l = ItemLevel.Of(Item(max, style, 1000, xp))!.Value;
        Assert.Equal((level, next), (l.Level, l.Next));
        Assert.Equal(level == max, l.IsMax);
        Assert.Equal(level == max ? 0 : next - xp, l.ToGo);
        Assert.InRange(l.Progress, 0f, 1f);
    }

    [Fact]
    public void Big_numbers_and_missing_ones()
    {
        // A red Aetheria-sized item: a billion, doubling.
        var l = ItemLevel.Of(Item(5, 2, 1_000_000_000, 11_000_000_000))!.Value;
        Assert.Equal((3, 15_000_000_000L, 0.5f), (l.Level, l.Next, l.Progress));
        Assert.Equal(0, ItemLevel.Of(Item(5, 2, 1000, null))!.Value.Level); // nothing earned yet: ACE sends no total
        Assert.Equal(long.MaxValue, ItemLevel.Of(Item(200, 2, 1_000_000_000, long.MaxValue - 1))!.Value.Next);
        Assert.Null(ItemLevel.Of(Item(0, 2, 1000, 5)));
        Assert.Null(ItemLevel.Of(new ItemAppraisal { Guid = 2 }));
    }

    [Theory]
    [InlineData(35, "Sigil of Defense")]
    [InlineData(49, "Weave of Alchemy")]
    [InlineData(57, "#57")]
    [InlineData(76, "Weave of Heavy Weapons")]
    [InlineData(82, "Weave of Weapon Tinkering")]
    [InlineData(88, "Weave of Sneak Attack")]
    [InlineData(94, "Minor Stinging Shrouded Soul")]
    [InlineData(111, "Major Sparking Darkened Mind")]
    [InlineData(129, "Blackfire Shivering Clouded Spirit")]
    [InlineData(16, "Defender's")]
    public void Set_names(int id, string name) => Assert.Equal(name, AppraisalSheet.SetName(id));

    [Fact]
    public void Sets_keep_their_number()
    {
        Assert.Equal("Set #35: Sigil of Defense", AppraisalSheet.SetLabel(35));
        Assert.Equal("Set #57", AppraisalSheet.SetLabel(57));
    }

    [Fact]
    public void Tooltip_and_chat_line_say_it()
    {
        var a = Item(5, 2, 1000, 3500);
        var tip = ItemTooltips.Build(new WorldObject(1) { Name = "Cloak" }, a, _ => null, null);
        Assert.Contains(new TooltipLine("Item Level", "2 / 5", TooltipStyle.Stat), tip.Lines);
        Assert.Contains(new TooltipLine("Item XP", "3,500 / 7,000", TooltipStyle.Dim), tip.Lines);
        Assert.Contains(new TooltipLine("To level 3", "3,500", TooltipStyle.Dim), tip.Lines);
        Assert.Contains("Item Level 2/5, Item XP 3,500/7,000", AppraisalText.Summary(a, "Cloak", _ => null));
        var full = ItemTooltips.Build(new WorldObject(1) { Name = "Cloak" }, Item(5, 2, 1000, 31000), _ => null, null);
        Assert.Contains(new TooltipLine("Item Level", "5 / 5 (max)", TooltipStyle.Stat), full.Lines);
    }
}
