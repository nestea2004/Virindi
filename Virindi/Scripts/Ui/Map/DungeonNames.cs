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
        lock (Learned)
        {
            try { ReadLearned(LearnedPath, names); } catch (Exception) { /* none learned yet */ }
            foreach (var (lb, name) in Learned) names.TryAdd(lb, name);
            _names = names;
        }
    }

    // ------------------------------------------------------------------ learned from portals

    private static readonly Dictionary<uint, string> Learned = new();
    private static string LearnedPath = "";

    /// <summary>Where names learned from portals are kept (Virindi's own file, not RynthNav's).</summary>
    public static void UseLearnedFile(string path) => LearnedPath = path;

    /// <summary>
    /// Names the dungeon on <paramref name="lb"/> after the portal that led there ("Portal to the
    /// Vault" gives "the Vault"), when nothing names it yet; kept for later sessions. Main thread.
    /// </summary>
    public static void Learn(uint lb, string portalName)
    {
        lb &= 0xFFFF;
        string name = FromPortal(portalName);
        if (name.Length == 0 || For(lb).Length > 0) return;
        lock (Learned)
        {
            if (!Learned.TryAdd(lb, name)) return;
            _names = new Dictionary<uint, string>(_names) { [lb] = name };
            if (LearnedPath.Length == 0) return;
            try { File.AppendAllText(LearnedPath, $"{lb:X4}\t{name}\n"); } catch (Exception) { /* read-only folder: kept for this session */ }
        }
    }

    /// <summary>"Portal to Hebian-To" → "Hebian-To", "North Direlands Portal" → "North Direlands", others as they are.</summary>
    internal static string FromPortal(string portal)
    {
        string name = portal.Trim();
        if (name.StartsWith("Portal to ", StringComparison.OrdinalIgnoreCase)) name = name[10..].Trim();
        if (name.EndsWith(" Portal", StringComparison.OrdinalIgnoreCase)) name = name[..^7].Trim();
        return name.Equals("Portal", StringComparison.OrdinalIgnoreCase) ? "" : name;
    }

    private static void ReadLearned(string path, Dictionary<uint, string> names)
    {
        if (path.Length == 0 || !File.Exists(path)) return;
        foreach (string line in File.ReadLines(path))
        {
            int tab = line.IndexOf('\t');
            if (tab == 4 && uint.TryParse(line.AsSpan(0, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lb) && line[(tab + 1)..].Trim() is { Length: > 0 } name)
                Learned.TryAdd(lb, name);
        }
    }

    /// <summary>The Atlas's dungeons: <c>{"locations":[{"type":"Dungeon","name":…,"lb":"5870"}…]}</c>.</summary>
    internal static void ReadAtlas(string path, Dictionary<uint, string> names)
    {
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("locations", out var list) || list.ValueKind != JsonValueKind.Array) return;
        var inside = new Dictionary<uint, string>();
        foreach (var e in list.EnumerateArray())
        {
            // A place inside a dungeon says which one: "Marriage Facilitator. In Hall of Unity."
            if (Text(e, "place") == "dungeon" && Text(e, "cell") is { Length: 8 } cell
                && uint.TryParse(cell.AsSpan(0, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint at)
                && InDescription(Text(e, "desc")) is { Length: > 0 } where)
                inside.TryAdd(at, where);
            if (Text(e, "type") != "Dungeon" || Text(e, "name") is not { Length: > 0 } name) continue;
            if (uint.TryParse(Text(e, "lb"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lb))
                names.TryAdd(lb, name);
        }
        foreach (var (lb, name) in inside) names.TryAdd(lb, name);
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

    /// <summary>The dungeon an Atlas description places something in ("… In Remote Empyrean Vault."), or "".</summary>
    internal static string InDescription(string desc)
    {
        int at = desc.LastIndexOf("In ", StringComparison.Ordinal);
        if (at < 0 || (at > 0 && desc[at - 1] != ' ')) return "";
        string where = desc[(at + 3)..].TrimEnd('.', ' ');
        return where.Length == 0 || where.StartsWith("a dungeon", StringComparison.OrdinalIgnoreCase) ? "" : where;
    }

    private static string Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
