using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AcClient.Core.World.Map;

/// <summary>What a place on the map is, most important first (the order names get room in).</summary>
public enum PlaceKind { Town, Dungeon, Lifestone, Portal, Vendor, Npc }

/// <summary>Where a portal sends you: a spot on the surface, or else the dungeon whose landblock it is.</summary>
public sealed record PortalExit(MapCoordinates? Surface, uint Dungeon = 0);

/// <summary>A named place on the surface of Dereth.</summary>
public sealed record MapPlace(PlaceKind Kind, string Name, MapCoordinates Coordinates, string Description = "",
    string Destination = "", int MinLevel = 0, int MaxLevel = 0, bool Quest = false, uint Landblock = 0, bool Major = true)
{
    public Vector2 Global => Coordinates.Global;
    /// <summary>The room it is in when inside a building, else 0.</summary>
    public uint Room { get; init; }
    /// <summary>A portal stands here: it is one, or a dungeon entered by one.</summary>
    public bool HasPortal { get; init; } = Kind == PlaceKind.Portal;

    /// <summary>Where the portal sends you; null for other places, and when the list doesn't say.</summary>
    public PortalExit? Exit { get; init; }

    /// <summary>
    /// What RynthNav's go and arrow take for this place: "21.54S, 1.70W Deep Hole". The name says which
    /// place is meant there, and the second decimal keeps it within a few metres (one alone is 24 m).
    /// </summary>
    public string TravelTarget => $"{Coordinates.Exact} {Name}";
}

/// <summary>Something in a dungeon's room.</summary>
public sealed record RoomMark(PlaceKind Kind, string Name, uint Cell)
{
    /// <summary>Where a portal here sends you, when the list says.</summary>
    public PortalExit? Exit { get; init; }
}

/// <summary>
/// The places the map shows: <see cref="Towns"/>, and RynthNav's own list when it is there
/// (NavData's locations.json: dungeons, portals, lifestones, vendors and people). Only places on
/// the surface have a spot on the map; those inside dungeons are left out.
/// </summary>
public static partial class MapPlaces
{
    public static List<MapPlace> TownsOnly() =>
        Towns.All.Select(t => new MapPlace(PlaceKind.Town, t.Name, t.Coordinates, Major: t.Major)).ToList();

    /// <summary>The towns and everything in the locations file's text.</summary>
    public static List<MapPlace> Parse(string json)
    {
        var places = TownsOnly();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("locations", out var list) || list.ValueKind != JsonValueKind.Array) return places;
        var portals = new List<(MapPlace Place, uint To)>();
        var entrances = new HashSet<(uint, int, int)>();
        foreach (var e in list.EnumerateArray())
        {
            if (Number(e, "ns") is not { } ns || Number(e, "ew") is not { } ew || Text(e, "name") is not { Length: > 0 } name) continue;
            PlaceKind? kind = Text(e, "type") switch
            {
                "Town" or "Landmark" => PlaceKind.Town,
                "Dungeon" => PlaceKind.Dungeon,
                "Lifestone" => PlaceKind.Lifestone,
                "Portal" => PlaceKind.Portal,
                "Vendor" => PlaceKind.Vendor,
                "NPC" => PlaceKind.Npc,
                _ => null,
            };
            if (kind is not { } k) continue;
            if (k == PlaceKind.Lifestone && name == "Life Stone") name = "Lifestone";
            var at = new MapCoordinates((float)ns, (float)ew);
            // The game's own towns come from Towns; the file adds the rest as lesser ones.
            if (k == PlaceKind.Town && places.Any(p => p.Kind == PlaceKind.Town
                && (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || Vector2.Distance(p.Global, at.Global) < 150))) continue;
            string to = "";
            uint lands = 0;
            if (e.TryGetProperty("dest", out var dest) && dest.ValueKind == JsonValueKind.Object)
            {
                lands = Hex(Text(dest, "cell")) >> 16;
                to = Text(dest, "name");
                if (to.Length == 0 && Number(dest, "ns") is { } dns && Number(dest, "ew") is { } dew) to = new MapCoordinates((float)dns, (float)dew).ToString();
            }
            uint landblock = k == PlaceKind.Dungeon ? Hex(Text(e, "lb")) : 0;
            var place = new MapPlace(k, name, at, Text(e, "desc"), to, (int)(Number(e, "minLevel") ?? 0), (int)(Number(e, "maxLevel") ?? 0),
                e.TryGetProperty("quest", out var q) && q.ValueKind == JsonValueKind.True, landblock, Major: k != PlaceKind.Town);
            if (Hex(Text(e, "cell")) is var cell && (cell & 0xFFFF) >= 0x100) place = place with { Room = cell };
            if (k == PlaceKind.Portal) { portals.Add((place with { Exit = ExitOf(e) }, lands)); continue; }
            if (k == PlaceKind.Dungeon) entrances.Add(Spot(landblock, at));
            places.Add(place);
        }
        // A dungeon and the portal into it are one place: the dungeon.
        var entered = new HashSet<(uint, int, int)>();
        foreach (var (portal, to) in portals)
            if (to == 0 || !entrances.Contains(Spot(to, portal.Coordinates))) places.Add(portal);
            else entered.Add(Spot(to, portal.Coordinates));
        for (int i = 0; i < places.Count; i++)
            if (places[i].Kind == PlaceKind.Dungeon && entered.Contains(Spot(places[i].Landblock, places[i].Coordinates))) places[i] = places[i] with { HasPortal = true };
        return places;
    }

    /// <summary>
    /// What the locations file knows inside a dungeon, by room: portals, people, vendors, and (kind Dungeon)
    /// the rooms its entrances lead to. It holds no exact spot in the room.
    /// </summary>
    public static List<RoomMark> Rooms(string json, uint landblock)
    {
        var marks = new List<RoomMark>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("locations", out var list) || list.ValueKind != JsonValueKind.Array) return marks;
        bool Here(uint cell) => cell >> 16 == landblock && (cell & 0xFFFF) >= 0x100;
        foreach (var e in list.EnumerateArray())
        {
            string name = Text(e, "name");
            uint cell = Hex(Text(e, "cell"));
            PlaceKind? kind = Text(e, "type") switch { "Portal" => PlaceKind.Portal, "Vendor" => PlaceKind.Vendor, "NPC" => PlaceKind.Npc, "Lifestone" => PlaceKind.Lifestone, _ => null };
            if (kind is { } k && name.Length > 0 && Here(cell)) marks.Add(new RoomMark(k, name, cell) { Exit = k == PlaceKind.Portal ? ExitOf(e) : null });
            if (e.TryGetProperty("dest", out var dest) && dest.ValueKind == JsonValueKind.Object && Hex(Text(dest, "cell")) is var to && Here(to) && !Here(cell))
                marks.Add(new RoomMark(PlaceKind.Dungeon, "Entrance", to));
        }
        return marks.Distinct().ToList();
    }

    /// <summary>
    /// The way into a dungeon: <paramref name="picked"/> when it is one, else an entrance with a portal
    /// before one without. Null when no place on the surface leads there.
    /// </summary>
    public static MapPlace? EntranceOf(IEnumerable<MapPlace> places, uint landblock, MapPlace? picked = null)
    {
        bool Leads(MapPlace p) => p.Kind == PlaceKind.Dungeon && landblock != 0 && p.Landblock == landblock;
        return picked is not null && Leads(picked) ? picked : places.Where(Leads).OrderBy(p => p.HasPortal ? 0 : 1).FirstOrDefault();
    }

    /// <summary>A portal's destination: its coordinates, else the middle of its outdoor cell, else the dungeon its room is in.</summary>
    private static PortalExit? ExitOf(JsonElement e)
    {
        if (!e.TryGetProperty("dest", out var dest) || dest.ValueKind != JsonValueKind.Object) return null;
        if (Number(dest, "ns") is { } ns && Number(dest, "ew") is { } ew) return new PortalExit(new MapCoordinates((float)ns, (float)ew));
        uint cell = Hex(Text(dest, "cell")), room = cell & 0xFFFF;
        if (room >= 0x100) return new PortalExit(null, cell >> 16);
        if (cell == 0) return null;
        // Outdoors a landblock is 8 by 8 cells of 24 m, numbered from 1, northwards first.
        float x = (cell >> 24) * 192f, y = (cell >> 16 & 0xFF) * 192f;
        return new PortalExit(room is >= 1 and <= 64
            ? MapCoordinates.FromGlobal(x + (room - 1) / 8 * 24 + 12, y + (room - 1) % 8 * 24 + 12)
            : MapCoordinates.FromGlobal(x + 96, y + 96));
    }

    private static (uint, int, int) Spot(uint landblock, MapCoordinates at) =>
        (landblock, (int)MathF.Round(at.NorthSouth * 10), (int)MathF.Round(at.EastWest * 10));

    /// <summary>The places whose name has every word of <paramref name="text"/>: names that start with it first, then by kind and name.</summary>
    public static IEnumerable<MapPlace> Search(IEnumerable<MapPlace> places, string text)
    {
        text = text.Trim();
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return places.Where(p => words.All(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(p => p.Kind).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*([NS])[\s,]*(\d+(?:\.\d+)?)\s*([EW])", RegexOptions.IgnoreCase)]
    private static partial Regex Pair();

    /// <summary>Finds coordinates in anything typed or pasted: "42.1N, 33.6E", "/loc" output, or a web map's link ("…?coords=42.1N%2C33.6E&amp;zoom=…").</summary>
    public static bool TryFindCoordinates(string text, out MapCoordinates at)
    {
        at = default;
        if (text.Contains('%')) text = Uri.UnescapeDataString(text);
        var m = Pair().Match(text);
        if (!m.Success) return false;
        float ns = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), ew = float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        if (ns > 103 || ew > 103) return false; // off the world
        at = new MapCoordinates(m.Groups[2].Value is "S" or "s" ? -ns : ns, m.Groups[4].Value is "W" or "w" ? -ew : ew);
        return true;
    }

    private static string Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static double? Number(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    private static uint Hex(string s) => uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? v : 0;
}
