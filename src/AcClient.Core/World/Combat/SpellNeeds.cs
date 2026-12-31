using AcClient.Core.Dat.Spells;

namespace AcClient.Core.World.Combat;

/// <summary>What a spell asks of its caster: the magic skill of its school, and components in the pack.</summary>
public static class SpellNeeds
{
    /// <summary>The Prismatic Taper's number in formulas.</summary>
    public const uint PrismaticTaper = 188;

    /// <summary>The magic skill a school is cast with; 0 for none.</summary>
    public static uint SkillOf(MagicSchool school) => school switch
    {
        MagicSchool.Creature => 31, MagicSchool.Item => 32, MagicSchool.Life => 33, MagicSchool.War => 34, MagicSchool.Void => 43, _ => 0,
    };

    /// <summary>The augmentation (PropertyInt) that stands in for the school's foci; 0 for none.</summary>
    public static uint InfusionOf(MagicSchool school) => school switch
    {
        MagicSchool.Creature => 294, MagicSchool.Item => 295, MagicSchool.Life => 296, MagicSchool.War => 297, MagicSchool.Void => 328, _ => 0,
    };

    private static string FociOf(MagicSchool school) => school switch
    {
        MagicSchool.Creature => "Foci of Enchantment", MagicSchool.Item => "Foci of Artifice", MagicSchool.Life => "Foci of Verdancy",
        MagicSchool.War => "Foci of Strife", MagicSchool.Void => "Foci of Shadow", _ => "",
    };

    /// <summary>
    /// The components of <paramref name="spell"/> that are certainly not carried, by name. With the school's
    /// foci (or its augmentation, <paramref name="infused"/>) a spell takes its scarabs and Prismatic Tapers;
    /// without, its whole formula. The coloured tapers differ from account to account, so those are
    /// never named. Empty when nothing is known to be missing, which is no promise that all is there.
    /// </summary>
    public static IReadOnlyList<string> Missing(SpellInfo spell, IReadOnlyDictionary<uint, SpellComponentInfo>? components,
        IReadOnlyCollection<WorldObject> carried, bool infused = false)
    {
        if (components is null || components.Count == 0 || spell.Formula.Count == 0) return [];
        bool foci = infused || carried.Any(o => o.Name.Equals(FociOf(spell.School), StringComparison.OrdinalIgnoreCase));
        var wanted = new List<SpellComponentInfo>();
        foreach (uint id in spell.Formula)
            if (components.GetValueOrDefault(id) is { } c && (c.Kind == ComponentKind.Scarab || (!foci && c.Kind != ComponentKind.Taper))) wanted.Add(c);
        if (foci && components.GetValueOrDefault(PrismaticTaper) is { } taper) wanted.Add(taper);
        return wanted.GroupBy(c => c.Wcid)
            .Where(g => carried.Where(o => o.WeenieClassId == g.Key).Sum(o => Math.Max(1, o.Details.StackSize ?? 1)) < g.Count())
            .Select(g => g.First().Name).ToList();
    }

    /// <summary>
    /// The server's refusal with the spell named, and what it lacks where that is known. It starts with the
    /// server's own words, which macros and chat filters look for.
    /// </summary>
    public static string Refusal(string spellName, IReadOnlyList<string> missing) =>
        $"You don't have all the components for this spell: {spellName}" + (missing.Count > 0 ? $" (missing {string.Join(", ", missing)})." : ".");
}
