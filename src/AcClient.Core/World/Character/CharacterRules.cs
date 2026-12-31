using AcClient.Core.Dat;

namespace AcClient.Core.World.Character;

/// <summary>
/// The dat tables behind the character window, and the questions it asks of them: what a raise
/// costs, whether it is affordable, what training costs. Thread-safe (read-only tables).
/// </summary>
public sealed class CharacterRules(SkillTable skills, XpTable xp)
{
    public SkillTable SkillTable { get; } = skills;
    public XpTable Xp { get; } = xp;

    /// <summary>Loads both tables from the portal dat; null if either is missing.</summary>
    public static CharacterRules? Load(DatDatabase portal) =>
        SkillTable.Load(portal) is { } s && XpTable.Load(portal) is { } x ? new CharacterRules(s, x) : null;

    public SkillInfo? Skill(uint id) => SkillTable.Get(id);

    /// <summary>Experience for <paramref name="ranks"/> more ranks of an attribute; null at the cap.</summary>
    public uint? AttributeCost(AttributeStat a, int ranks = 1) => XpTable.Cost(Xp.Attribute, a.Ranks, a.XpSpent, ranks);

    public uint? VitalCost(VitalStat v, int ranks = 1) => XpTable.Cost(Xp.Vital, v.Ranks, v.XpSpent, ranks);

    /// <summary>Experience for more ranks of a skill; null if untrained (cannot be raised) or at the cap.</summary>
    public uint? SkillCost(SkillStat s, int ranks = 1) => XpTable.Cost(Xp.SkillTable(s.Training), s.Ranks, s.XpSpent, ranks);

    public int AttributeMaxRank => Xp.Attribute.Count - 1;
    public int VitalMaxRank => Xp.Vital.Count - 1;
    public int SkillMaxRank(SkillTraining training) => (Xp.SkillTable(training)?.Count ?? 1) - 1;

    /// <summary>Credits needed to train a skill (its TrainedCost); null if not trainable (already trained, unknown).</summary>
    public int? TrainCost(SkillStat s) =>
        s.Training == SkillTraining.Untrained && Skill(s.Id) is { TrainedCost: > 0 } info ? info.TrainedCost : null;

    /// <summary>Shorthand for a level's XP bar.</summary>
    public (long Into, long Span) LevelProgress(CharacterStats stats) => Xp.LevelProgress(stats.Level, stats.TotalXp, stats.LevelsGoOn);

    /// <summary>Experience earned past the table's last level (275) when the next level's cost isn't known; else 0.</summary>
    public long XpPastTable(CharacterStats stats) => Xp.PastTable(stats.Level, stats.TotalXp, stats.LevelsGoOn);
}
