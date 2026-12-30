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

/// <summary>
/// What happens at a waypoint: walk to it, or (additions to LifeTank, most of them from
/// VirindiTank's waypoint types) do something there. Saved by name, so routes saved before a
/// kind was added still read.
/// </summary>
public enum NavWaypointKind
{
    Point,
    /// <summary>Use the portal named <see cref="NavWaypoint.Target"/> (of <see cref="NavWaypoint.ObjectClass"/>, if set) and wait for the teleport.</summary>
    Portal,
    /// <summary>Cast <see cref="NavWaypoint.SpellId"/> and wait for the teleport.</summary>
    Recall,
    /// <summary>Send <see cref="NavWaypoint.Text"/> as if typed in the chat box (commands included).</summary>
    Chat,
    /// <summary>Use (talk to) the NPC named <see cref="NavWaypoint.Target"/> and wait for the use to finish.</summary>
    NpcTalk,
    /// <summary>Use the vendor <see cref="NavWaypoint.ObjectId"/> (or named <see cref="NavWaypoint.Target"/>) to open its window.</summary>
    OpenVendor,
    /// <summary>Face <see cref="NavWaypoint.Heading"/> and jump, held <see cref="NavWaypoint.HoldMs"/> ms (<see cref="NavWaypoint.Shift"/>: in place).</summary>
    Jump,
    /// <summary>Just a point (VirindiTank's checkpoint).</summary>
    Checkpoint,
    /// <summary>Stand still <see cref="NavWaypoint.Pause"/> seconds.</summary>
    Pause,
    /// <summary>Use the portal with object id <see cref="NavWaypoint.ObjectId"/> (VirindiTank's old portal waypoints) and wait for the teleport.</summary>
    PortalById,
}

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
    /// <summary>Chat: the line sent.</summary>
    public string Text { get; set; } = "";
    /// <summary>PortalById / OpenVendor: the object's id (it changes when the server restarts).</summary>
    public uint ObjectId { get; set; }
    /// <summary>Portal / NpcTalk: Decal's object class of <see cref="Target"/> (14 portal, 37 NPC, 25 vendor); 0 = any.</summary>
    public int ObjectClass { get; set; }
    /// <summary>Jump: the heading to face, degrees clockwise from north.</summary>
    public double Heading { get; set; }
    /// <summary>Jump: shift held (a jump in place instead of a running one).</summary>
    public bool Shift { get; set; }
    /// <summary>Jump: how long the jump key is held, in milliseconds (1000 = a full jump).</summary>
    public double HoldMs { get; set; }

    /// <summary>
    /// Portal / NpcTalk: the place a VirindiTank route file gives after the name (map units: east-west, north-south, height).
    /// Not used here, only kept for writing the file again.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double[]? VTankTarget { get; set; }

    [JsonIgnore] public Position Position => new(Cell, new Vector3(X, Y, Z), Quaternion.Identity);
    [JsonIgnore] public string Coords => NavGeometry.Coords(Position);

    public static NavWaypoint At(Position p, string name) => new() { Name = name, Cell = p.Cell, X = p.Local.X, Y = p.Local.Y, Z = p.Local.Z };

    public NavWaypoint Clone() => (NavWaypoint)MemberwiseClone();

    /// <summary>What the waypoint list shows in its kind column.</summary>
    [JsonIgnore]
    public string KindText => Kind switch
    {
        NavWaypointKind.Portal => "Portal " + Target,
        NavWaypointKind.PortalById => $"Portal 0x{ObjectId:X8}",
        NavWaypointKind.Recall => "Recall " + SpellId,
        NavWaypointKind.Chat => "Chat " + Text,
        NavWaypointKind.NpcTalk => "Talk to " + Target,
        NavWaypointKind.OpenVendor => "Vendor " + (Target.Length > 0 ? Target : $"0x{ObjectId:X8}"),
        NavWaypointKind.Jump => $"Jump {Heading:0}°" + (Shift ? " in place" : ""),
        NavWaypointKind.Checkpoint => "Checkpoint",
        NavWaypointKind.Pause => $"Wait {Pause:0.#}s",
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
    /// <summary>
    /// Start the walk at the first waypoint instead of the nearest (VirindiTank's "Once" routes,
    /// which are walked from the top, as metas use them to go somewhere).
    /// </summary>
    public bool StartAtFirst { get; set; }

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

    public NavRoute Clone() => new() { Name = Name, StartAtFirst = StartAtFirst, Waypoints = Waypoints.Select(w => w.Clone()).ToList() };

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
