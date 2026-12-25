using System.Globalization;
using AcClient.Core.World;
using AcClient.Core.World.Map;
using Godot;
using FileAccess = Godot.FileAccess;
using SysVector2 = System.Numerics.Vector2;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>A portal or lifestone standing on the surface, as drawn where the server isn't there to say (the map, the menu's town).</summary>
/// <param name="At">AC global position; Z is NaN when only the place on the map is known: on the ground.</param>
public readonly record struct Landmark(uint SetupId, SysVector3 At, float Heading, float Scale, bool Portal, uint Room = 0)
{
    /// <summary>
    /// Outside, or in a room seen from outside that lies within its building (see <see cref="BuildingWalls"/>).
    /// </summary>
    public bool ShowsOutside(AcClient.Core.Dat.DatCollection dats, CellBuilder? cells, AcClient.Core.Dat.Models.ModelLibrary models)
    {
        if (Room == 0) return true;
        int x = (int)(Room >> 24), y = (int)(Room >> 16 & 0xFF);
        float z = HeightIn(cells);
        return !float.IsNaN(z) && dats.GetLandblockInfo(x, y) is { } info && info.SeenFromOutside.Contains((ushort)Room)
            && BuildingWalls.Hold(info, models, new SysVector3(At.X - x * 192f, At.Y - y * 192f, z + 1));
    }

    /// <summary>How high it stands: where it was seen, else on its room's floor, else NaN (on the ground there).</summary>
    public float HeightIn(CellBuilder? cells)
    {
        if (!float.IsNaN(At.Z) || Room == 0 || cells is null) return At.Z;
        uint room = Room;
        foreach (var (cell, _) in cells.Library.GetCells((int)(room >> 24), (int)(room >> 16 & 0xFF)))
            if ((cell.Id & 0xFFFF) == (room & 0xFFFF)) return cell.Frame.Origin.Z;
        return float.NaN;
    }
}

/// <summary>
/// Portals and lifestones belong to the server: the game files don't say where they stand or what
/// they look like. The map's place list knows where; how each one looks (a purple, green, red or
/// smoking portal, a destroyed one) is learned as the player comes across it and kept in
/// user://landmarks.txt. One not seen yet is drawn as the usual kind.
/// </summary>
public static class Landmarks
{
    /// <summary>The common purple portal, and the common lifestone.</summary>
    private const uint PlainPortal = 0x020001B3, PlainLifestone = 0x020002EE;
    private const string File = "user://landmarks.txt";
    /// <summary>The place list's coordinates are this rough (metres).</summary>
    private const float Same = 9;

    private static Dictionary<(int, int, bool), Landmark>? _seen;

    private static (int, int, bool) Key(Landmark m) => ((int)MathF.Round(m.At.X), (int)MathF.Round(m.At.Y), m.Portal);

    /// <summary>Notes how a portal or lifestone the server placed looks. Summoned ones and those in dungeons don't count.</summary>
    public static void Remember(WorldObject o, Func<int, int, bool> isDungeon)
    {
        bool portal = (o.Type & ItemType.Portal) != 0;
        if (!portal && (o.Type & ItemType.LifeStone) == 0) return;
        // Guids 0x7....... are the world's own placed objects; a summoned portal gets one from 0x80000000 up.
        if (o.Guid >> 28 != 7 || o.SetupId >> 24 != 0x02 || o.Position is not { } p || (p.IsIndoors && isDungeon(p.LandblockX, p.LandblockY))) return;
        var mark = new Landmark(o.SetupId, p.Global, p.Heading, o.Scale is > 0 and < 20 ? o.Scale : 1, portal, p.IsIndoors ? p.Cell : 0);
        var seen = Seen();
        if (seen.TryGetValue(Key(mark), out var known) && known.SetupId == mark.SetupId) return;
        seen[Key(mark)] = mark;
        // Only added to: the last line for a place counts.
        using var f = FileAccess.FileExists(File) ? FileAccess.Open(File, FileAccess.ModeFlags.ReadWrite) : FileAccess.Open(File, FileAccess.ModeFlags.Write);
        if (f is null) return;
        f.SeekEnd();
        f.StoreLine(string.Create(CultureInfo.InvariantCulture, $"{(portal ? 'P' : 'L')} {mark.SetupId:X8} {mark.At.X:0.00} {mark.At.Y:0.00} {mark.At.Z:0.00} {mark.Heading:0.000} {mark.Scale:0.00} {mark.Room:X8}"));
    }

    private static Dictionary<(int, int, bool), Landmark> Seen()
    {
        if (_seen is not null) return _seen;
        _seen = new();
        if (!FileAccess.FileExists(File)) return _seen;
        using var f = FileAccess.Open(File, FileAccess.ModeFlags.Read);
        foreach (var line in f?.GetAsText().Split('\n') ?? [])
        {
            var w = line.Trim().Split(' ');
            var n = new float[5];
            if (w.Length != 8 || !uint.TryParse(w[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint setup)
                || !uint.TryParse(w[7], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint room)) continue;
            if (!Enumerable.Range(0, 5).All(i => float.TryParse(w[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]))) continue;
            var mark = new Landmark(setup, new SysVector3(n[0], n[1], n[2]), n[3], n[4], w[0] == "P", room);
            _seen[Key(mark)] = mark;
        }
        return _seen;
    }

    /// <summary>Every portal and lifestone known: those seen as they looked, the rest of <paramref name="places"/> as the usual kind.</summary>
    public static List<Landmark> All(IEnumerable<MapPlace> places)
    {
        var all = Seen().Values.ToList();
        var near = all.ToLookup(m => ((int)(m.At.X / 32), (int)(m.At.Y / 32), m.Portal));
        foreach (var place in places)
        {
            bool portal = place.HasPortal;
            if (!portal && place.Kind != PlaceKind.Lifestone) continue;
            var at = place.Global;
            bool known = false;
            for (int dx = -1; dx <= 1 && !known; dx++)
                for (int dy = -1; dy <= 1 && !known; dy++)
                    known = near[((int)(at.X / 32) + dx, (int)(at.Y / 32) + dy, portal)].Any(m => SysVector2.Distance(new(m.At.X, m.At.Y), at) < Same);
            if (known) continue;
            // A portal destroyed for good: its burnt-out ring is part of the world, the swirl is gone.
            if (portal && place.Name.StartsWith("Destroyed", StringComparison.OrdinalIgnoreCase)) continue;
            all.Add(new Landmark(portal ? PlainPortal : PlainLifestone, new SysVector3(at.X, at.Y, float.NaN), 0, 1, portal, place.Room));
        }
        return all;
    }

    private static Task<List<MapPlace>>? _places;

    /// <summary>The place list, read once in the background (towns only when RynthNav's list isn't there).</summary>
    public static Task<List<MapPlace>> Places()
    {
        if (_places is not null) return _places;
        string folder = System.Environment.GetEnvironmentVariable("RYNTHNAV_NAVDATA") is { Length: > 0 } nav ? nav : ProjectSettings.GlobalizePath("user://rynth/navdata");
        return _places = Task.Run(() =>
        {
            string file = System.IO.Path.Combine(folder, "locations.json");
            return System.IO.File.Exists(file) ? MapPlaces.Parse(System.IO.File.ReadAllText(file)) : MapPlaces.TownsOnly();
        });
    }
}
