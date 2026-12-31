namespace AcClient.Core.Servers;

/// <summary>
/// The level chart servers such as Infinite Leaftide use past 275: each level costs 1.4234603% more than the one
/// before it, starting from the step from 274 to 275.
/// </summary>
public static class EndlessLevels
{
    public const double Growth = 1.014234603;
    /// <summary>Total experience at level 275 on the retail chart, which the growth starts from.</summary>
    public const ulong RetailTop = 191_226_310_247;

    /// <summary>
    /// The totals by level (index = level), up to the last one a long holds (level 1510). Null when
    /// <paramref name="retail"/> isn't the retail chart, as the growth then says nothing.
    /// </summary>
    public static ulong[]? Levels(IReadOnlyList<ulong> retail)
    {
        if (retail.Count != 276 || retail[275] != RetailTop) return null;
        var levels = retail.ToList();
        // In doubles, as the published chart was made: its totals come out the same to within rounding.
        double step = levels[275] - levels[274], total = levels[275];
        while ((total += step *= Growth) < long.MaxValue) levels.Add((ulong)total);
        return levels.ToArray();
    }
}
