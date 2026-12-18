using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// How a route is travelled (LifeTank's eNavigationType for routes): <see cref="Normal"/> goes to
/// the last waypoint once and stops, <see cref="Loop"/> goes round from the last back to the first,
/// <see cref="Reverse"/> walks it back and forth (last, then back to the first, ...).
/// </summary>
public enum NavType { Normal, Loop, Reverse }

/// <summary>What happens at a waypoint: walk to it, or (an addition to LifeTank) use a portal there or cast a recall.</summary>
public enum NavWaypointKind { Point, Portal, Recall }

/// <summary>
/// One waypoint (LifeTank's clsNavWaypoint): a position kept as AC keeps it, the cell id and the
/// offset in its landblock, so it works outdoors, in buildings and in dungeons alike.
/// </summary>
public sealed class NavWaypoint
{
    public string Name { get; set; } = "Waypoint";
    public uint Cell { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public NavWaypointKind Kind { get; set; } = NavWaypointKind.Point;
    /// <summary>Portal: the name of the portal object to use near this waypoint.</summary>
    public string Target { get; set; } = "";
    /// <summary>Recall: the spell to cast (e.g. 1635 Lifestone Recall, 2645 Portal Recall).</summary>
    public uint SpellId { get; set; }
    /// <summary>Seconds to wait on arriving (LifeTank's PauseTime).</summary>
    public double Pause { get; set; }

    [JsonIgnore] public Position Position => new(Cell, new Vector3(X, Y, Z), Quaternion.Identity);
    [JsonIgnore] public string Coords => NavGeometry.Coords(Position);

    public static NavWaypoint At(Position p, string name) => new() { Name = name, Cell = p.Cell, X = p.Local.X, Y = p.Local.Y, Z = p.Local.Z };

    public NavWaypoint Clone() => (NavWaypoint)MemberwiseClone();

    /// <summary>What the waypoint list shows in its kind column.</summary>
    [JsonIgnore]
    public string KindText => Kind switch
    {
        NavWaypointKind.Portal => "Portal " + Target,
        NavWaypointKind.Recall => "Recall " + SpellId,
        _ => Pause > 0 ? $"Wait {Pause:0.#}s" : "",
    };
}

/// <summary>A named list of waypoints (LifeTank's clsNavRoute), saved as JSON.</summary>
public sealed class NavRoute
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Name { get; set; } = "Default Route";
    public List<NavWaypoint> Waypoints { get; set; } = new();

    [JsonIgnore] public int Count => Waypoints.Count;

    /// <summary>Adds a waypoint at <paramref name="p"/>, named "WP&lt;n&gt;" unless given a name (LifeTank's AddCurLoc).</summary>
    public NavWaypoint Add(Position p, string? name = null)
    {
        var wp = NavWaypoint.At(p, string.IsNullOrWhiteSpace(name) ? "WP" + Waypoints.Count : name.Trim());
        Waypoints.Add(wp);
        return wp;
    }

    public void Clear() => Waypoints.Clear();

    /// <summary>The waypoints in the opposite order (LifeTank's ReverseWaypoints).</summary>
    public void Reverse() => Waypoints.Reverse();

    /// <summary>The index of the waypoint nearest <paramref name="p"/>, or -1 if there are none (LifeTank's FindNearestWP).</summary>
    public int Nearest(Position p)
    {
        int best = -1;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < Waypoints.Count; i++)
        {
            float d = NavGeometry.Distance2D(p, Waypoints[i].Position);
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }

    public NavRoute Clone() => new() { Name = Name, Waypoints = Waypoints.Select(w => w.Clone()).ToList() };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a route; null if the text is not one.</summary>
    public static NavRoute? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<NavRoute>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>A route name made safe for a file name (letters, digits, space, - and _).</summary>
    public static string FileName(string name)
    {
        var safe = string.Concat(name.Trim().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
        return safe.Length == 0 ? "route" : safe;
    }
}
