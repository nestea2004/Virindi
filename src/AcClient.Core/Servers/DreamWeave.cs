namespace AcClient.Core.Servers;

/// <summary>What the client has to know about the DreamWeave server: its levels go on past 275.</summary>
public static class DreamWeave
{
    public static bool Is(string? host, string? world)
    {
        string h = host?.Trim().TrimEnd('.') ?? "", w = world?.Trim() ?? "";
        return h.Equals("acdreamweave.com", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".acdreamweave.com", StringComparison.OrdinalIgnoreCase)
            || w.Equals("DreamWeave", StringComparison.OrdinalIgnoreCase) || w.Equals("Dream Weave", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The server's level totals: the retail chart, then each level's step grown by the ratio of the chart's
    /// last two steps (an exact fraction), until a total would pass half of what a long holds.
    /// </summary>
    public static ulong[] Levels(IReadOnlyList<ulong> retail)
    {
        var levels = retail.ToList();
        if (levels.Count < 3) return levels.ToArray();
        const ulong most = long.MaxValue / 2;
        ulong step = levels[^1] - levels[^2], before = levels[^2] - levels[^3];
        if (step == 0) return levels.ToArray();
        var (up, down) = before == 0 || step <= before ? (1ul, 1ul) : (step, before);
        while (true)
        {
            step = Math.Max(step, (ulong)((UInt128)step * up / down));
            if (step > most - levels[^1]) return levels.ToArray();
            levels.Add(levels[^1] + step);
        }
    }
}
