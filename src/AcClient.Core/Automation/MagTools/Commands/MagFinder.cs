using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Commands;

/// <summary>Where a name is looked for: carried items, the open container(s), the world around.</summary>
[Flags]
public enum MagSearch
{
    Inventory = 1,
    OpenContainer = 2,
    Landscape = 4,
    All = Inventory | OpenContainer | Landscape,
}

/// <summary>
/// Finding objects by name the way Mag-Tools' commands do: an exact name (ignoring case) first,
/// carried items before the open container before the nearest one in the world; then, for the
/// partial ("p") commands, names that start with the text, then names that contain it.
/// </summary>
public static class MagFinder
{
    public static WorldObject? Find(IBotHost host, string name, MagSearch where, bool partial, uint skip = 0, float maxDistance = float.MaxValue)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        var candidates = Candidates(host, where, skip, maxDistance);
        foreach (var match in partial ? [Match.Exact, Match.Start, Match.Contains] : new[] { Match.Exact })
            foreach (var group in candidates)
                if (group.FirstOrDefault(o => Matches(o.Name, name, match)) is { } found) return found;
        return null;
    }

    /// <summary>The nearest object in the world of a Decal object class (closestnpc, closestvendor, closestportal).</summary>
    public static WorldObject? Closest(IBotHost host, VTankObjectClass objectClass) =>
        Landscape(host, 0, float.MaxValue).FirstOrDefault(o => VTankLootKeys.ObjectClass(o, o.Type) == objectClass);

    private enum Match { Exact, Start, Contains }

    private static bool Matches(string candidate, string name, Match match) => match switch
    {
        Match.Exact => candidate.Equals(name, StringComparison.OrdinalIgnoreCase),
        Match.Start => candidate.StartsWith(name, StringComparison.OrdinalIgnoreCase),
        _ => candidate.Contains(name, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>The places searched, in order, each already sorted (the world by distance).</summary>
    private static List<List<WorldObject>> Candidates(IBotHost host, MagSearch where, uint skip, float maxDistance)
    {
        var groups = new List<List<WorldObject>>();
        if ((where & MagSearch.Inventory) != 0)
            groups.Add(Belongings.Items(host).Where(o => o.Guid != skip).ToList());
        if ((where & MagSearch.OpenContainer) != 0)
        {
            var open = host.MagOpenContainers.ToHashSet();
            groups.Add(host.Objects.Where(o => o.Guid != skip && open.Contains(o.ContainerId)).ToList());
        }
        if ((where & MagSearch.Landscape) != 0) groups.Add(Landscape(host, skip, maxDistance));
        return groups;
    }

    private static List<WorldObject> Landscape(IBotHost host, uint skip, float maxDistance)
    {
        var me = host.NavPosition ?? host.Player?.Position;
        return host.Objects
            .Where(o => o.IsInWorld && o.Guid != skip && o.Guid != host.PlayerGuid)
            .Select(o => (o, d: me is { } p && o.Position is { } op ? NavGeometry.Distance2D(p, op) : maxDistance == float.MaxValue ? 1e6f : maxDistance))
            .Where(x => x.d <= maxDistance)
            .OrderBy(x => x.d)
            .Select(x => x.o)
            .ToList();
    }
}
