using AcClient.Core.World.Character;

namespace AcClient.Core.World.Combat;

/// <summary>
/// The player's attributes and skills with the spells in effect, worked out the way the server does:
/// attribute spells change what a skill's formula gives, then skill spells multiply and add, and vitae
/// multiplies the skill. Only the strongest spell of each kind counts.
/// </summary>
public static class BuffedSkills
{
    private const uint SkillFlag = 0x10, MultipleStatFlag = 0x2000;

    private static List<Enchantment> Counting(EnchantmentRegistry registry)
    {
        var (buffs, debuffs) = BuffList.Group(registry.Snapshot());
        return buffs.Concat(debuffs).Select(b => b.Spell).ToList();
    }

    private static double Apply(double value, uint flag, uint key, List<Enchantment> spells)
    {
        double times = 1, plus = 0;
        foreach (var e in spells)
        {
            uint t = e.StatModType;
            if (e.IsVitae || (t & BuffedVitals.VitaeFlag) != 0 || (t & flag) == 0) continue;
            if (e.StatModKey != key && !(e.StatModKey == 0 && (t & MultipleStatFlag) != 0)) continue;
            if ((t & BuffedVitals.MultiplicativeFlag) != 0) times *= e.StatModValue;
            else if ((t & BuffedVitals.AdditiveFlag) != 0) plus += e.StatModValue;
        }
        return value * times + plus;
    }

    private static uint Attribute(CharacterStats stats, AttributeId id, List<Enchantment> spells) =>
        (uint)Math.Max(1, Math.Round(Apply(stats.Attribute(id).Base, BuffedVitals.AttributeFlag, (uint)id, spells)));

    public static uint Attribute(CharacterStats stats, AttributeId id, EnchantmentRegistry registry) => Attribute(stats, id, Counting(registry));

    public static uint Skill(CharacterStats stats, uint id, SkillInfo? info, EnchantmentRegistry registry)
    {
        var spells = Counting(registry);
        double value = stats.SkillBase(id, info);
        if (info is not null && value > 0)
            value += (double)info.Formula.Evaluate(a => Attribute(stats, a, spells)) - info.Formula.Evaluate(a => stats.Attribute(a).Base);
        double vitae = spells.FirstOrDefault(e => e.IsVitae)?.StatModValue ?? 1;
        return (uint)Math.Max(0, Math.Round(Apply(value, SkillFlag, id, spells) * vitae));
    }
}
