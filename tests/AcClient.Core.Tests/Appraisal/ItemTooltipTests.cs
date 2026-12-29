using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Appraisal;

/// <summary>The hover tooltip: quality colours, requirement checks and the lines it shows.</summary>
public class ItemTooltipTests
{
    private const uint Legendary = 1, Epic = 2, Major = 3, Plain = 4;

    private static string? Spell(uint id) => id switch
    {
        Legendary => "Legendary Focus", Epic => "Epic Willpower", Major => "Major Sprint", Plain => "Strength Self VI", _ => null,
    };

    private static ItemAppraisal Appraisal(params (uint Key, int Value)[] ints)
    {
        var a = new ItemAppraisal { Guid = 0x80000001, Success = true };
        foreach (var (k, v) in ints) a.Ints[k] = v;
        return a;
    }

    private sealed class Me : IWielderStats
    {
        public int Level { get; init; } = 50;
        public int Heritage => 1;
        public uint? Skill(uint id, bool buffed) => buffed ? 250u : 200u;
        public uint? Attribute(int id, bool buffed) => 100;
        public uint? Vital(int id, bool buffed) => 150;
        public SkillTraining Training(uint id) => id == 44 ? SkillTraining.Trained : SkillTraining.Untrained;
    }

    [Fact]
    public void Mundane_items_stay_common_whatever_their_workmanship()
    {
        var d = new ItemDetails { Workmanship = 9 };
        Assert.Equal(ItemQuality.Common, ItemTooltips.Quality(d, null, Spell));
    }

    [Theory]
    [InlineData(3, ItemQuality.Uncommon)]
    [InlineData(6, ItemQuality.Rare)]
    [InlineData(9, ItemQuality.Epic)]
    public void Magical_items_are_graded_by_workmanship(float work, ItemQuality expected)
    {
        var d = new ItemDetails { Workmanship = work, UiEffects = UiEffects.Magical };
        Assert.Equal(expected, ItemTooltips.Quality(d, null, Spell));
    }

    [Fact]
    public void Cantrips_sets_and_rares_lift_the_quality()
    {
        var d = new ItemDetails { Workmanship = 2, UiEffects = UiEffects.Magical };
        var major = Appraisal();
        major.Spells.Add(Major);
        Assert.Equal(ItemQuality.Rare, ItemTooltips.Quality(d, major, Spell));

        var legendary = Appraisal();
        legendary.Spells.Add(Legendary);
        Assert.Equal(ItemQuality.Legendary, ItemTooltips.Quality(d, legendary, Spell));

        // An enchantment cast on the item is not one of its spells.
        var buffed = Appraisal();
        buffed.Spells.Add(Legendary | ItemAppraisal.ActiveEnchantment);
        Assert.Equal(ItemQuality.Uncommon, ItemTooltips.Quality(d, buffed, Spell));

        Assert.Equal(ItemQuality.Epic, ItemTooltips.Quality(d, Appraisal((Prop.Int.EquipmentSetId, 16)), Spell));
        Assert.Equal(ItemQuality.Legendary, ItemTooltips.Quality(new ItemDetails(), Appraisal((ItemTooltips.RareId, 1234)), Spell));
    }

    [Fact]
    public void Requirements_are_checked_against_the_character()
    {
        var a = Appraisal(
            (Prop.Int.WieldRequirements, 2), (Prop.Int.WieldSkillType, 44), (Prop.Int.WieldDifficulty, 300), // base Heavy Weapons 300
            (Prop.Int.WieldRequirements2, 7), (Prop.Int.WieldDifficulty2, 40), // level 40
            (Prop.Int.ItemDifficulty, 250)); // arcane lore 250 (buffed)

        var checks = ItemTooltips.CheckRequirements(a, new Me());
        Assert.Equal(new ItemTooltips.CheckedRequirement("Base Heavy Weapons 300", false), checks[0]);
        Assert.Equal(new ItemTooltips.CheckedRequirement("Level 40", true), checks[1]);
        Assert.Equal(new ItemTooltips.CheckedRequirement("Arcane Lore 250 to activate", true), checks[2]);

        // Nobody to check against: every requirement is unknown, so none is drawn red.
        Assert.All(ItemTooltips.CheckRequirements(a, null), c => Assert.Null(c.Met));
    }

    [Fact]
    public void Training_requirements_compare_the_training_level()
    {
        var trained = Appraisal((Prop.Int.WieldRequirements, 8), (Prop.Int.WieldSkillType, 44), (Prop.Int.WieldDifficulty, 2));
        var specialized = Appraisal((Prop.Int.WieldRequirements, 8), (Prop.Int.WieldSkillType, 44), (Prop.Int.WieldDifficulty, 3));
        Assert.True(ItemTooltips.CheckRequirements(trained, new Me())[0].Met);
        Assert.False(ItemTooltips.CheckRequirements(specialized, new Me())[0].Met);
        Assert.Equal("Specialized Heavy Weapons", ItemTooltips.CheckRequirements(specialized, new Me())[0].Text);
    }

    [Fact]
    public void Tooltip_shows_spells_unmet_requirements_and_the_footer()
    {
        var item = new WorldObject(0x80000001) { Name = "Battle Axe", Type = ItemType.MeleeWeapon };
        item.Details.ValidLocations = EquipMask.MeleeWeapon;
        item.Details.Value = 800;
        item.Details.Burden = 450;
        var a = Appraisal((Prop.Int.ItemType, (int)ItemType.MeleeWeapon), (Prop.Int.WeaponType, 3),
            (Prop.Int.WieldRequirements, 2), (Prop.Int.WieldSkillType, 44), (Prop.Int.WieldDifficulty, 300),
            (Prop.Int.EquipmentSetId, 16));
        a.Spells.Add(Plain);
        a.Spells.Add(Major | ItemAppraisal.ActiveEnchantment);

        var tip = ItemTooltips.Build(item, a, Spell, new Me());
        Assert.Equal("Battle Axe", tip.Name);
        Assert.True(tip.Appraised);
        Assert.Contains(new TooltipLine("One-handed", "Axe"), tip.Lines);
        Assert.Contains(new TooltipLine("Strength Self VI", "", TooltipStyle.Spell), tip.Lines);
        Assert.DoesNotContain(tip.Lines, l => l.Style == TooltipStyle.Spell && l.Left == "Major Sprint"); // an enchantment, not its spell
        Assert.Contains(new TooltipLine("Requires Base Heavy Weapons 300", "", TooltipStyle.Unmet), tip.Lines);
        Assert.Contains(new TooltipLine("Set #16: Defender's", "", TooltipStyle.Set), tip.Lines);
        // Value and burden from the CreateObject when the appraisal leaves them out, last.
        Assert.Equal(new TooltipLine("Value 800", "Burden 450", TooltipStyle.Dim), tip.Lines[^1]);
    }

    [Fact]
    public void Unappraised_stacks_show_the_basics()
    {
        var coins = new WorldObject(0x80000002) { Name = "Pyreal", Type = ItemType.Money };
        coins.Details.StackSize = 500;
        coins.Details.MaxStackSize = 25000;
        coins.Details.PluralName = "Pyreals";
        coins.Details.Value = 500;
        coins.Details.Burden = 0;

        var tip = ItemTooltips.Build(coins, null, Spell, null);
        Assert.Equal("500 Pyreals", tip.Name);
        Assert.False(tip.Appraised);
        Assert.Equal(ItemQuality.Common, tip.Quality);
        Assert.Contains(new TooltipLine("Stack", "500 / 25,000", TooltipStyle.Dim), tip.Lines);
    }

    [Fact]
    public void Binding_words_follow_the_name()
    {
        var ring = new WorldObject(0x80000003) { Name = "Ring" };
        var a = Appraisal((Prop.Int.Attuned, 1), (Prop.Int.Bonded, 1), (Prop.Int.Unique, 1));
        var tip = ItemTooltips.Build(ring, a, Spell, null);
        Assert.Equal(new[] { "Attuned", "Bonded", "Unique" }, tip.Lines.Take(3).Select(l => l.Left));
        Assert.All(tip.Lines.Take(3), l => Assert.Equal(TooltipStyle.Binding, l.Style));
    }
}
