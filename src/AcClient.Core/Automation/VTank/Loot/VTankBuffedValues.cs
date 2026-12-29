using System.Text.RegularExpressions;
using AcClient.Core.Automation.Loot;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.VTank.Loot;

/// <summary>
/// VTClassic's "buffed" item values: the item's own value plus what its spells add once it is
/// wielded (Blood Drinker and Blood Thirst on damage, Heart Seeker and Heart Thirst on attack,
/// Defender on melee defence, Hermetic Link on mana conversion, Spirit Drinker and Spirit Thirst on
/// damage against monsters, Impenetrability on armour). The amounts are the retail spell values
/// by level (I-VIII, and Minor / Major / Epic / Legendary for cantrips); spells not listed add
/// nothing.
/// </summary>
public static class VTankBuffedValues
{
    private static readonly Regex Leveled = new(@"^(?:Incantation of )?(?<family>[A-Za-z' ]+?)(?: Other| Self)?(?: (?<level>I|II|III|IV|V|VI|VII|VIII))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Cantrip = new(@"^(?<tier>Minor|Major|Epic|Legendary) (?<family>.+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Bonus by level I..VIII.
    private static readonly int[] DamageByLevel = { 2, 4, 8, 12, 16, 20, 22, 24 };
    private static readonly int[] PercentByLevel = { 3, 5, 8, 10, 13, 15, 17, 20 };
    private static readonly int[] ManaCByLevel = { 10, 20, 30, 40, 50, 60, 70, 80 };
    private static readonly int[] SpiritByLevel = { 1, 2, 3, 4, 5, 6, 7, 8 };
    private static readonly int[] ArmorByLevel = { 20, 50, 75, 100, 150, 200, 220, 240 };

    // Cantrip bonus by tier Minor, Major, Epic, Legendary.
    private static readonly int[] DamageByTier = { 2, 4, 7, 10 };
    private static readonly int[] PercentByTier = { 3, 5, 7, 9 };
    private static readonly int[] ManaCByTier = { 5, 10, 15, 20 };
    private static readonly int[] SpiritByTier = { 1, 3, 5, 7 };
    private static readonly int[] ArmorByTier = { 20, 40, 60, 80 };

    private enum Stat { None, Damage, Attack, MeleeDefense, ManaC, Spirit, Armor }

    private static Stat LeveledFamily(string family) => family switch
    {
        "Blood Drinker" => Stat.Damage,
        "Heart Seeker" => Stat.Attack,
        "Defender" => Stat.MeleeDefense,
        "Hermetic Link" => Stat.ManaC,
        "Spirit Drinker" => Stat.Spirit,
        "Impenetrability" => Stat.Armor,
        _ => Stat.None,
    };

    private static Stat CantripFamily(string family) => family switch
    {
        "Blood Thirst" => Stat.Damage,
        "Heart Thirst" => Stat.Attack,
        "Defender" => Stat.MeleeDefense,
        "Hermetic Link" => Stat.ManaC,
        "Spirit Thirst" => Stat.Spirit,
        "Impenetrability" => Stat.Armor,
        _ => Stat.None,
    };

    private static int Level(string roman) => roman switch
    {
        "I" => 1, "II" => 2, "III" => 3, "IV" => 4, "V" => 5, "VI" => 6, "VII" => 7, "VIII" => 8, _ => 0,
    };

    /// <summary>The best bonus the item's spells give a stat (spells of one family don't stack: the strongest counts), cantrips added on top.</summary>
    private static int Bonus(LootItem item, Stat stat)
    {
        int leveled = 0, cantrip = 0;
        foreach (string name in item.Spells)
        {
            var c = Cantrip.Match(name);
            if (c.Success && CantripFamily(c.Groups["family"].Value) == stat)
            {
                int tier = c.Groups["tier"].Value switch { "Minor" => 0, "Major" => 1, "Epic" => 2, _ => 3 };
                cantrip = Math.Max(cantrip, Table(stat, tier: true)[tier]);
                continue;
            }
            var m = Leveled.Match(name);
            if (!m.Success || LeveledFamily(m.Groups["family"].Value) != stat) continue;
            int level = name.StartsWith("Incantation of ", StringComparison.Ordinal) ? 8 : Level(m.Groups["level"].Value);
            if (level == 0) continue;
            leveled = Math.Max(leveled, Table(stat, tier: false)[level - 1]);
        }
        return leveled + cantrip;
    }

    private static int[] Table(Stat stat, bool tier) => stat switch
    {
        Stat.Damage => tier ? DamageByTier : DamageByLevel,
        Stat.Attack or Stat.MeleeDefense => tier ? PercentByTier : PercentByLevel,
        Stat.ManaC => tier ? ManaCByTier : ManaCByLevel,
        Stat.Spirit => tier ? SpiritByTier : SpiritByLevel,
        Stat.Armor => tier ? ArmorByTier : ArmorByLevel,
        _ => new int[8],
    };

    /// <summary>A long value with the item's spells: MaxDamage and ArmorLevel get buffs, others are as is.</summary>
    public static int Long(LootItem item, uint key)
    {
        int value = VTankLootKeys.Long(item, key) ?? 0;
        return key switch
        {
            VTankLootKeys.MaxDamage => value + Bonus(item, Stat.Damage),
            28 => value + Bonus(item, Stat.Armor),
            _ => value,
        };
    }

    /// <summary>A double value with the item's spells: attack, melee defence, mana conversion and damage vs monsters.</summary>
    public static double Double(LootItem item, uint key)
    {
        double value = VTankLootKeys.Double(item, key) ?? 0;
        return key switch
        {
            VTankLootKeys.AttackBonus => value + Bonus(item, Stat.Attack) / 100.0,
            29 => value + Bonus(item, Stat.MeleeDefense) / 100.0,
            144 => value + Bonus(item, Stat.ManaC) / 100.0,
            152 => value + Bonus(item, Stat.Spirit) / 100.0,
            _ => value,
        };
    }

    /// <summary>The middle of the buffed damage range: max × (1 − variance / 2).</summary>
    public static double MedianDamage(LootItem item)
    {
        double max = Long(item, VTankLootKeys.MaxDamage);
        double variance = VTankLootKeys.Double(item, VTankLootKeys.Variance) ?? 0;
        return max * (1 - variance / 2);
    }

    /// <summary>
    /// VTClassic's buffed missile damage of a bow, crossbow or atlatl: buffed max damage, plus the
    /// damage modifier's percentage over 1 divided by 3, plus the elemental bonus. -1 for anything
    /// that isn't a launcher.
    /// </summary>
    public static double MissileDamage(LootItem item)
    {
        double mod = VTankLootKeys.Double(item, VTankLootKeys.DamageBonus) ?? 0;
        if (mod <= 0) return -1;
        return Long(item, VTankLootKeys.MaxDamage) + (mod - 1) * 100 / 3 + (item.Appraisal?.Int(Prop.Int.ElementalDamageBonus) ?? 0);
    }

    private const int BloodDrinker = 24;

    /// <summary>Damage over time as VTClassic figures it: one hit in ten is a critical for double.</summary>
    private static double OverTime(double max, double variance) => max * (0.9 * (2 - variance) / 2 + 0.2);

    /// <summary>Tinks still to spend: 10 less those done, one kept for an imbue it lacks; none on an item without a material.</summary>
    private static int TinksLeft(LootItem item)
    {
        if ((VTankLootKeys.Long(item, 131) ?? 0) == 0) return 0;
        int left = 10 - (VTankLootKeys.Long(item, 171) ?? 0) - ((VTankLootKeys.Long(item, 179) ?? 0) == 0 ? 1 : 0);
        return Math.Max(0, left);
    }

    /// <summary>The damage over time under Blood Drinker once each tink went where it helps most: iron (+1) or granite (variance × 0.8).</summary>
    private static double Tinked(LootItem item, int tinks)
    {
        int max = Long(item, VTankLootKeys.MaxDamage);
        if (max <= 0) return -1;
        double variance = VTankLootKeys.Double(item, VTankLootKeys.Variance) ?? 0;
        for (; tinks > 0; tinks--)
        {
            if (OverTime(max + 1 + BloodDrinker, variance) >= OverTime(max + BloodDrinker, variance * 0.8)) max++;
            else variance *= 0.8;
        }
        return OverTime(max + BloodDrinker, variance);
    }

    /// <summary>VTClassic's calculated tinked damage: all the tinks left go on damage.</summary>
    public static double TinkedDamage(LootItem item) => Tinked(item, TinksLeft(item));

    /// <summary>
    /// VTClassic's tinked target melee: whether the tinks left can bring melee defence (brass) and
    /// attack (velvet), 0.01 each, to their targets and the damage over time to its own with the rest.
    /// </summary>
    public static bool ReachesTargets(LootItem item, double damage, double defense, double attack)
    {
        const double close = 1e-6;
        int tinks = TinksLeft(item);
        tinks -= Needed(Double(item, 29), defense) + Needed(Double(item, VTankLootKeys.AttackBonus), attack);
        return tinks >= 0 && Tinked(item, tinks) >= damage - close;

        static int Needed(double have, double target) => Math.Max(0, (int)Math.Ceiling((target - have) * 100 - close * 100));
    }

    /// <summary>The sum of the item's gear ratings (damage, damage resist, crit, crit resist, crit damage, crit damage resist, healing, vitality).</summary>
    public static int TotalRatings(LootItem item)
    {
        if (item.Appraisal is not { } a) return 0;
        uint[] keys =
        {
            Prop.Int.GearDamage, Prop.Int.GearDamageResist, Prop.Int.GearCrit, Prop.Int.GearCritResist,
            Prop.Int.GearCritDamage, Prop.Int.GearCritDamageResist, Prop.Int.GearHealingBoost, Prop.Int.GearMaxHealth,
        };
        return keys.Sum(k => a.Int(k) ?? 0);
    }
}
