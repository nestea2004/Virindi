using System.Numerics;
using AcClient.Core.World;
using DotRecast.Core.Numerics;
using DotRecast.Detour;
using DotRecast.Detour.Io;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// Walking paths on RynthNav's navmeshes (its NavData folder, after RynthNav by the RynthCore
/// authors, MIT): outdoors one Detour tile per landblock, nav_LLLL.tile, in the world frame
/// (east = landblock x * 192 + local x, north the same with y); in a dungeon one file holding all
/// of its tiles, dun_LLLL.tile, in the landblock-local frame shifted by the file's (ShiftX, ShiftY).
/// Detour's frame is x east, y up, z north. Only read; tiles are loaded as asked for and the
/// farthest dropped past <see cref="MaxTiles"/>. Not thread-safe: one caller (the macro's thread).
/// </summary>
public sealed class NavMeshPaths : IWalkPaths
{
    public const int MaxTiles = 48;
    /// <summary>A path this many landblocks across at most (each way from the start).</summary>
    public const int MaxReach = 3;
    private const int MaxPolys = 1024, MaxCorners = 128, VertsPerPoly = 6;
    private const float TileSize = 192f;
    private const uint DungeonMagic = 0x47444E52; // "RNDG"

    private static readonly RcVec3f TightExtents = new(2.5f, 4, 2.5f), WideExtents = new(8, 64, 8);

    private readonly string _folder;
    private readonly DtQueryDefaultFilter _filter = new();

    // Outdoors: one navmesh of landblock tiles.
    private DtNavMesh? _land;
    private DtNavMeshQuery? _landQuery;
    private readonly List<uint> _landTiles = new();
    private readonly HashSet<uint> _missing = new();

    // The dungeon last asked about.
    private uint _dungeon = uint.MaxValue;
    private DtNavMeshQuery? _dungeonQuery;
    private Vector2 _shift;

    public NavMeshPaths(string folder) => _folder = folder;

    /// <summary>The folder holds RynthNav's tiles at all.</summary>
    public bool Available => Directory.Exists(_folder) && (Directory.EnumerateFiles(_folder, "*.tile").Any());

    /// <summary>Why the last request gave no path (for the log).</summary>
    public string LastNote { get; private set; } = "";

    public string Source => "on the navmesh";

    /// <summary>
    /// The corners of a walk from <paramref name="from"/> to <paramref name="to"/>, the last one the
    /// reachable spot nearest the goal; the start itself left out. Null when there is no navmesh for
    /// both ends (a building's rooms outdoors, different dungeons, no tile, too far).
    /// </summary>
    public List<Position>? FindPath(Position from, Position to)
    {
        if (Mesh(from, to) is not { } q) return null;
        var s = ToMesh(from);
        var g = ToMesh(to);
        long sRef = Snap(q, s, out var sPt), gRef = Snap(q, g, out var gPt);
        if (sRef == 0 || gRef == 0) { LastNote = sRef == 0 ? "the start is off the navmesh" : "the goal is off the navmesh"; return null; }

        Span<long> polys = new long[MaxPolys];
        var st = q.FindPath(sRef, gRef, sPt, gPt, _filter, polys, out int pc, polys.Length);
        if (st.Failed() || pc == 0) { LastNote = "no way there on the navmesh"; return null; }
        // A partial corridor ends at the polygon nearest the goal: aim at that one's closest point.
        var end = gPt;
        if (polys[pc - 1] != gRef) q.ClosestPointOnPoly(polys[pc - 1], gPt, out end, out _);

        Span<DtStraightPath> corners = new DtStraightPath[MaxCorners];
        st = q.FindStraightPath(sPt, end, polys[..pc], pc, corners, out int n, MaxCorners, 0);
        if (st.Failed() || n == 0) { LastNote = "no corners"; return null; }
        var points = new RcVec3f[n];
        for (int i = 0; i < n; i++) points[i] = corners[i].pos;
        PushOffWalls(q, points);
        var result = new List<Position>(n);
        for (int i = 1; i < n; i++) result.Add(FromMesh(points[i], from, to));
        if (result.Count == 0) result.Add(FromMesh(end, from, to));
        LastNote = "";
        return result;
    }

    /// <summary>
    /// The straight walk from <paramref name="from"/> to <paramref name="to"/> stays on the navmesh
    /// (no wall, edge or drop between), to within <see cref="ClearSlack"/> of the end: a path's
    /// corners sit on the walls they turn round, so a walk to one grazes it. Null when there is no
    /// navmesh to tell.
    /// </summary>
    public bool? StraightIsClear(Position from, Position to)
    {
        if (Ray(from, to) is not { } r) return null;
        return r.T >= 1f || (1f - r.T) * r.Length <= ClearSlack;
    }

    /// <summary>
    /// Detour's hit fraction of the straight walk (1 or more: all the way) and the walk's length;
    /// null when there is no mesh. The ray starts <see cref="StartNudge"/> along the way: from a
    /// corner exactly on the mesh's edge (where a path turns) Detour meets the edge at once.
    /// </summary>
    internal (float T, float Length)? Ray(Position from, Position to)
    {
        if (Mesh(from, to) is not { } q) return null;
        return Fraction(q, ToMesh(from), ToMesh(to), out float length) is { } t ? (t, length) : null;
    }

    /// <summary>How far along a straight walk its check starts (metres).</summary>
    public const float StartNudge = 0.15f;

    /// <summary>How short of the end a straight walk may meet the mesh's edge and still count as clear.</summary>
    public const float ClearSlack = 0.5f;

    /// <summary>The navmesh's ground nearest <paramref name="p"/> (within 8 m across, 64 up or down), or null.</summary>
    public Position? NearestOnMesh(Position p)
    {
        if (Mesh(p, p) is not { } q) return null;
        return Snap(q, ToMesh(p), out var pt) == 0 ? null : FromMesh(pt, p, p);
    }

    // ------------------------------------------------------------------ which mesh

    private bool _inDungeon;

    private DtNavMeshQuery? Mesh(Position from, Position to)
    {
        uint lbFrom = from.Cell >> 16, lbTo = to.Cell >> 16;
        if (from.IsIndoors || to.IsIndoors)
        {
            // A dungeon: both ends in the same one, and its file baked.
            if (lbFrom != lbTo || !from.IsIndoors || !to.IsIndoors) { LastNote = "not both in one dungeon"; return null; }
            _inDungeon = true;
            return Dungeon(lbFrom);
        }
        _inDungeon = false;
        int ax = from.LandblockX, ay = from.LandblockY, bx = to.LandblockX, by = to.LandblockY;
        if (Math.Abs(ax - bx) > MaxReach || Math.Abs(ay - by) > MaxReach) { LastNote = "too far for one path"; return null; }
        bool any = false;
        for (int x = Math.Min(ax, bx) - 1; x <= Math.Max(ax, bx) + 1; x++)
            for (int y = Math.Min(ay, by) - 1; y <= Math.Max(ay, by) + 1; y++)
                if (x is >= 0 and <= 255 && y is >= 0 and <= 255) any |= LandTile((uint)((x << 8) | y), ax, ay);
        if (!any || _land is null) { LastNote = "no navmesh tiles here"; return null; }
        return _landQuery ??= new DtNavMeshQuery(_land);
    }

    private DtNavMeshQuery? Dungeon(uint landblock)
    {
        if (landblock == _dungeon) { if (_dungeonQuery is null) LastNote = "no navmesh for this dungeon"; return _dungeonQuery; }
        _dungeon = landblock;
        _dungeonQuery = null;
        string path = Path.Combine(_folder, $"dun_{landblock:X4}.tile");
        if (!File.Exists(path)) { LastNote = "no navmesh for this dungeon"; return null; }
        try
        {
            using var fs = File.OpenRead(path);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt32() != DungeonMagic || br.ReadInt32() != 1) { LastNote = "not a dungeon navmesh file"; return null; }
            int sx = br.ReadInt32(), sy = br.ReadInt32(), count = br.ReadInt32();
            if (count is < 1 or > 4096) return null;
            var nav = new DtNavMesh();
            var p = new DtNavMeshParams { orig = RcVec3f.Zero, tileWidth = TileSize, tileHeight = TileSize, maxTiles = count, maxPolys = 1 << 16 };
            nav.Init(ref p, VertsPerPoly);
            for (int i = 0; i < count; i++)
            {
                int length = br.ReadInt32();
                if (length <= 0 || length > fs.Length - fs.Position) return null;
                using var ms = new MemoryStream(br.ReadBytes(length));
                using var tr = new BinaryReader(ms);
                nav.AddTile(new DtMeshDataReader().Read(tr, VertsPerPoly), 0, 0, out _);
            }
            _shift = new Vector2(sx, sy);
            _dungeonQuery = new DtNavMeshQuery(nav);
            return _dungeonQuery;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or InvalidDataException or ArgumentException)
        {
            LastNote = "the dungeon's navmesh file couldn't be read";
            return null;
        }
    }

    /// <summary>Loads a landblock's tile when there is one; true when it is loaded.</summary>
    private bool LandTile(uint lb, int nearX, int nearY)
    {
        if (_landTiles.Contains(lb)) return true;
        if (_missing.Contains(lb)) return false;
        string path = Path.Combine(_folder, $"nav_{lb:X4}.tile");
        if (!File.Exists(path)) { _missing.Add(lb); return false; }
        try
        {
            DtMeshData md;
            using (var fs = File.OpenRead(path))
            using (var br = new BinaryReader(fs))
                md = new DtMeshDataReader().Read(br, VertsPerPoly);
            if (_land is null)
            {
                _land = new DtNavMesh();
                var p = new DtNavMeshParams { orig = RcVec3f.Zero, tileWidth = TileSize, tileHeight = TileSize, maxTiles = MaxTiles, maxPolys = 1 << 16 };
                _land.Init(ref p, VertsPerPoly);
            }
            // Room for it: drop the tiles farthest from where we are.
            while (_landTiles.Count >= MaxTiles - 1)
            {
                uint far = _landTiles.MaxBy(t => Math.Max(Math.Abs((int)(t >> 8) - nearX), Math.Abs((int)(t & 0xFF) - nearY)));
                long r = _land.GetTileRefAt((int)(far >> 8), (int)(far & 0xFF), 0);
                if (r != 0) _land.RemoveTile(r);
                _landTiles.Remove(far);
            }
            if (_land.AddTile(md, 0, 0, out _).Failed()) { _missing.Add(lb); return false; }
            _landTiles.Add(lb);
            _landQuery = null; // a new query sees the new tile
            return true;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or InvalidDataException or ArgumentException)
        {
            _missing.Add(lb);
            return false;
        }
    }

    // ------------------------------------------------------------------ frames

    private RcVec3f ToMesh(Position p) => _inDungeon
        ? new RcVec3f(p.Local.X + _shift.X, p.Local.Z, p.Local.Y + _shift.Y)
        : new RcVec3f(p.Global.X, p.Local.Z, p.Global.Y);

    /// <summary>A mesh point back as a position: in the dungeon's landblock, or outdoors in the landblock under it.</summary>
    private Position FromMesh(RcVec3f m, Position from, Position to)
    {
        if (_inDungeon)
            return new Position(to.Cell, new Vector3(m.X - _shift.X, m.Z - _shift.Y, m.Y), Quaternion.Identity);
        int lbx = Math.Clamp((int)(m.X / TileSize), 0, 255), lby = Math.Clamp((int)(m.Z / TileSize), 0, 255);
        uint cell = (uint)(lbx << 24 | lby << 16) | 0x0001; // outdoors; the cell within the landblock isn't needed to steer
        return new Position(cell, new Vector3(m.X - lbx * TileSize, m.Z - lby * TileSize, m.Y), Quaternion.Identity);
    }

    /// <summary>How far each turn is moved off the wall it goes round (metres).</summary>
    public const float WallClearance = 0.6f;
    private static readonly RcVec3f GroundExtents = new(0.05f, 3, 0.05f);

    /// <summary>
    /// Moves each turn of the path (not its ends) <see cref="WallClearance"/> out from the corner it
    /// goes round, along the turn's outer bisector, where there is ground there; else leaves it.
    /// </summary>
    private void PushOffWalls(DtNavMeshQuery q, RcVec3f[] points)
    {
        for (int i = 1; i < points.Length - 1; i++)
        {
            RcVec3f a = points[i - 1], c = points[i], b = points[i + 1];
            float ix = c.X - a.X, iz = c.Z - a.Z, ox = b.X - c.X, oz = b.Z - c.Z;
            float il = MathF.Sqrt(ix * ix + iz * iz), ol = MathF.Sqrt(ox * ox + oz * oz);
            if (il < 0.01f || ol < 0.01f) continue;
            float px = ix / il - ox / ol, pz = iz / il - oz / ol, pl = MathF.Sqrt(px * px + pz * pz);
            if (pl < 0.01f) continue; // straight on: no corner to clear
            var pushed = new RcVec3f(c.X + px / pl * WallClearance, c.Y, c.Z + pz / pl * WallClearance);
            q.FindNearestPoly(pushed, GroundExtents, _filter, out long r, out var on, out _);
            if (r == 0 || MathF.Abs(on.X - pushed.X) + MathF.Abs(on.Z - pushed.Z) > 0.02f) continue;
            // Only if both legs to it stay on the ground: moving a turn swings its legs.
            if (!Clear(q, a, on) || !Clear(q, on, b)) continue;
            points[i] = on;
        }
    }

    /// <summary>
    /// The straight walk between two mesh points stays on the mesh (to within <see cref="ClearSlack"/>
    /// of the end), its check started <see cref="StartNudge"/> along the way: Detour meets the
    /// edge at once from a point exactly on it.
    /// </summary>
    private bool Clear(DtNavMeshQuery q, RcVec3f a, RcVec3f end) => Fraction(q, a, end, out float length) is { } t
        && (t >= 1f || (1f - t) * length <= ClearSlack);

    /// <summary>How far along the straight walk from a to end gets on the mesh (1: all the way); null when a is off it.</summary>
    private float? Fraction(DtNavMeshQuery q, RcVec3f a, RcVec3f end, out float length)
    {
        float dx = end.X - a.X, dz = end.Z - a.Z;
        length = MathF.Sqrt(dx * dx + dz * dz);
        if (length <= ClearSlack) return 1f;
        float nudge = MathF.Min(StartNudge, length / 4) / length;
        long sRef = Snap(q, new RcVec3f(a.X + dx * nudge, a.Y, a.Z + dz * nudge), out var sPt);
        if (sRef == 0) return null;
        Span<long> visited = stackalloc long[256];
        if (q.Raycast(sRef, sPt, end, _filter, out float t, out _, visited, out _, visited.Length).Failed()) return 0f;
        if (t >= 1f) return 1f;
        float rest = MathF.Sqrt((end.X - sPt.X) * (end.X - sPt.X) + (end.Z - sPt.Z) * (end.Z - sPt.Z));
        return 1f - (1f - t) * rest / length;
    }

    private long Snap(DtNavMeshQuery q, RcVec3f p, out RcVec3f pt)
    {
        q.FindNearestPoly(p, TightExtents, _filter, out long r, out pt, out _);
        if (r == 0) q.FindNearestPoly(p, WideExtents, _filter, out r, out pt, out _);
        return r;
    }
}
