using AcClient.Core.Dat;
using AcClient.Core.Net;

namespace AcClient.Core.World.Character;

/// <summary>
/// The experience table (portal.dat 0x0E000018). Every list is cumulative: entry n is the total
/// experience that must have been spent to reach rank (or level) n, so the cost of a raise is
/// the difference between the target entry and what has been spent so far.
/// </summary>
public sealed class XpTable
{
    public const uint FileId = 0x0E000018;

    private XpTable(uint[] attribute, uint[] vital, uint[] trained, uint[] specialized, ulong[] level, uint[] credits)
    {
        Attribute = attribute;
        Vital = vital;
        TrainedSkill = trained;
        SpecializedSkill = specialized;
        Level = level;
        LevelSkillCredits = credits;
    }

    public IReadOnlyList<uint> Attribute { get; }
    public IReadOnlyList<uint> Vital { get; }
    public IReadOnlyList<uint> TrainedSkill { get; }
    public IReadOnlyList<uint> SpecializedSkill { get; }
    /// <summary>Total experience to reach each character level (index = level).</summary>
    public IReadOnlyList<ulong> Level { get; }
    /// <summary>Skill credits granted on reaching each level.</summary>
    public IReadOnlyList<uint> LevelSkillCredits { get; }

    public int MaxLevel => Level.Count - 1;

    public static XpTable? Load(DatDatabase portal) => portal.Read(FileId) is { } data ? Parse(data) : null;

    /// <summary>Id, five counts (attribute, vital, trained, specialized, level), then each list with count + 1 entries.</summary>
    public static XpTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // file id
        int attributes = r.ReadInt32(), vitals = r.ReadInt32(), trained = r.ReadInt32(), specialized = r.ReadInt32();
        int levels = (int)r.ReadUInt32();
        uint[] UInts(ref PacketReader rr, int n) { var a = new uint[n + 1]; for (int i = 0; i <= n; i++) a[i] = rr.ReadUInt32(); return a; }
        var a = UInts(ref r, attributes);
        var v = UInts(ref r, vitals);
        var t = UInts(ref r, trained);
        var s = UInts(ref r, specialized);
        var l = new ulong[levels + 1];
        for (int i = 0; i <= levels; i++) l[i] = r.ReadUInt64();
        var c = UInts(ref r, levels);
        return new XpTable(a, v, t, s, l, c);
    }

    /// <summary>The rank table a skill advances on, or null if it cannot be raised (untrained, inactive).</summary>
    public IReadOnlyList<uint>? SkillTable(SkillTraining training) => training switch
    {
        SkillTraining.Trained => TrainedSkill,
        SkillTraining.Specialized => SpecializedSkill,
        _ => null,
    };

    /// <summary>
    /// Experience needed to go up <paramref name="ranks"/> ranks from <paramref name="current"/>
    /// with <paramref name="spent"/> already spent, capped at the table's last rank. Null when
    /// already at the cap (or the table is empty).
    /// </summary>
    public static uint? Cost(IReadOnlyList<uint>? table, uint current, uint spent, int ranks = 1)
    {
        if (table is null || table.Count == 0 || current >= table.Count - 1) return null;
        long target = Math.Min((long)current + Math.Max(ranks, 1), table.Count - 1);
        long cost = (long)table[(int)target] - spent;
        return (uint)Math.Max(cost, 0);
    }

    /// <summary>
    /// The most ranks that <paramref name="available"/> experience buys (up to <paramref name="limit"/>),
    /// and what they cost. (0, 0) when not even one is affordable.
    /// </summary>
    public static (int Ranks, uint Cost) Affordable(IReadOnlyList<uint>? table, uint current, uint spent, long available, int limit)
    {
        int best = 0; uint bestCost = 0;
        for (int n = 1; n <= limit; n++)
        {
            if (Cost(table, current, spent, n) is not { } cost || cost > available) break;
            if (current + n > table!.Count - 1) break;
            best = n; bestCost = cost;
            if (current + n == table.Count - 1) break;
        }
        return (best, bestCost);
    }

    private ulong[]? _longLevels;

    /// <summary>
    /// Where a character is between its level and the next: (xp into level, xp the level spans); span 0 at max level.
    /// <paramref name="goOn"/>: on a server whose levels go on past the table (DreamWeave).
    /// </summary>
    public (long Into, long Span) LevelProgress(int level, long totalXp, bool goOn = false)
    {
        var levels = goOn ? _longLevels ??= Servers.DreamWeave.Levels(Level) : Level;
        if (level < 1 || level >= levels.Count - 1) return (0, 0);
        long start = (long)levels[level], next = (long)levels[level + 1];
        return (Math.Clamp(totalXp - start, 0, next - start), next - start);
    }
}
