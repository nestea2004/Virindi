using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace Virindi.Ui.Map;

/// <summary>
/// Dungeon names by landblock, for the minimap's plate: RynthNav's Atlas (locations.json, its
/// places of type Dungeon) and, for a custom server's own dungeons, the portals RynthNav has seen
/// lead into one (custom-portals.txt: the portal's name and its destination cell). Both files are
/// in the NavData folder Virindi gives RynthNav; they are only read, once, off the main thread.
/// </summary>
public static class DungeonNames
{
    private static volatile Dictionary<uint, string> _names = new();
    private static int _started;

    /// <summary>The name of the dungeon on landblock <paramref name="lb"/> (a cell's top 16 bits), or "" when none is known yet.</summary>
    public static string For(uint lb)
    {
        if (System.Threading.Interlocked.Exchange(ref _started, 1) == 0) Task.Run(Load);
        return _names.TryGetValue(lb & 0xFFFF, out var name) ? name : "";
    }

    private static string Folder() =>
        Environment.GetEnvironmentVariable("RYNTHNAV_NAVDATA") is { Length: > 0 } nav ? nav
            : Godot.ProjectSettings.GlobalizePath("user://rynth/navdata");

    private static void Load()
    {
        var names = new Dictionary<uint, string>();
        string folder;
        try { folder = Folder(); } catch (Exception) { return; }
        try { ReadAtlas(Path.Combine(folder, "locations.json"), names); } catch (Exception) { /* no Atlas, or a bad one */ }
        try { ReadPortals(Path.Combine(folder, "custom-portals.txt"), names); } catch (Exception) { /* none seen yet */ }
        _names = names;
    }

    /// <summary>The Atlas's dungeons: <c>{"locations":[{"type":"Dungeon","name":…,"lb":"5870"}…]}</c>.</summary>
    internal static void ReadAtlas(string path, Dictionary<uint, string> names)
    {
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("locations", out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach (var e in list.EnumerateArray())
        {
            if (Text(e, "type") != "Dungeon" || Text(e, "name") is not { Length: > 0 } name) continue;
            if (uint.TryParse(Text(e, "lb"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lb))
                names.TryAdd(lb, name);
        }
    }

    /// <summary>
    /// Portals into dungeons, one per line, tab-separated: server, name, wcid, cell, x, y, z, ns, ew,
    /// landing ("dungeon"), destNs, destEw, destCell, seen, learned. The Atlas's own names come first.
    /// </summary>
    internal static void ReadPortals(string path, Dictionary<uint, string> names)
    {
        if (!File.Exists(path)) return;
        foreach (string line in File.ReadLines(path))
        {
            if (line.StartsWith('#')) continue;
            string[] f = line.Split('\t');
            if (f.Length < 13 || f[9] != "dungeon" || f[1].Trim() is not { Length: > 0 } name) continue;
            if (f[12].Length == 8 && uint.TryParse(f[12].AsSpan(0, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lb))
                names.TryAdd(lb, name);
        }
    }

    private static string Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
