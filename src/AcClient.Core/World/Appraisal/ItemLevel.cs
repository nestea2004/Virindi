namespace AcClient.Core.World.Appraisal;

/// <summary>
/// The level of an item that earns experience while it is worn: Aetheria, cloaks and whatever else
/// the server gives a base XP and a maximum level (paragon weapons, for one).
/// </summary>
/// <param name="Level">Its level now, 0 before the first.</param>
/// <param name="Xp">All the XP it has earned.</param>
/// <param name="From">The total at which this level began.</param>
/// <param name="Next">The total that brings the next level; at the maximum level, the total that brought it.</param>
public readonly record struct ItemLevel(int Level, int Max, long Xp, long From, long Next)
{
    /// <summary>PropertyInt64: earned and base XP. PropertyInt: how the levels' costs grow.</summary>
    public const uint TotalXp = 4, BaseXp = 5, XpStyle = 320;

    public bool IsMax => Level >= Max;

    /// <summary>How far through the level, 0 to 1 (1 at the maximum).</summary>
    public float Progress => IsMax || Next <= From ? 1 : Math.Clamp((float)((Xp - From) / (double)(Next - From)), 0, 1);

    /// <summary>XP still to earn for the next level; 0 at the maximum.</summary>
    public long ToGo => IsMax ? 0 : Math.Max(0, Next - Xp);

    /// <summary>For a chat line: "Item Level 3/5, Item XP 11,400,000,000/15,000,000,000".</summary>
    public string Text => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Item Level {Level}/{Max}, Item XP {Xp:N0}/{Next:N0}");

    /// <summary>What an appraisal says of an item's level; null for things that have none.</summary>
    public static ItemLevel? Of(ItemAppraisal a)
    {
        if (a.Int(Prop.Int.ItemMaxLevel) is not (int max and > 0) || !a.Int64s.TryGetValue(BaseXp, out long unit) || unit <= 0) return null;
        long xp = Math.Max(0, a.Int64s.GetValueOrDefault(TotalXp));
        int style = a.Int(XpStyle) ?? 0, level = 0;
        while (level < max && xp >= Total(level + 1, unit, style)) level++;
        return new ItemLevel(level, max, xp, Total(level, unit, style), Total(Math.Min(level + 1, max), unit, style));
    }

    /// <summary>The total XP for a level (ACE's three styles): even steps, each twice the last, or even steps with one extra after the first.</summary>
    private static long Total(int level, long unit, int style)
    {
        double total = level <= 0 ? 0 : level == 1 ? unit : style switch
        {
            1 => (double)level * unit,
            3 => (double)level * unit + unit,
            _ => (Math.Pow(2, level) - 1) * unit,
        };
        return total >= long.MaxValue ? long.MaxValue : (long)total;
    }
}
