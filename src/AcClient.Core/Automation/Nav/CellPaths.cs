using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>A source of ways round walls for <see cref="NavDetour"/>.</summary>
public interface IWalkPaths
{
    /// <summary>The turns from <paramref name="from"/> to <paramref name="to"/>, without the start; the last is the goal. Null when there is no way.</summary>
    List<Position>? FindPath(Position from, Position to);
    /// <summary>True when the straight walk is clear, false when something is in the way, null when it can't be told.</summary>
    bool? StraightIsClear(Position from, Position to);
    /// <summary>Why the last path wasn't found ("" when it was).</summary>
    string LastNote { get; }
    /// <summary>Where the path comes from, for the log ("on the navmesh").</summary>
    string Source { get; }
}

/// <summary>
/// Ways through dungeons and building interiors from the game's own cells: each room's doorways
/// (portal polygons) lead to the next room, and its collision polygons are the walls. A path goes
/// doorway to doorway (by A*, through a room's middle where a straight line would clip a corner),
/// then is straightened wherever a body-wide line stays off every wall and passes through the
/// doorways. Nothing is downloaded: it is all in client_cell_1.dat and client_portal.dat.
/// </summary>
public sealed class CellPaths : IWalkPaths
{
    /// <summary>Height above the feet that lines are tested at, clear of the floor and under doorway tops.</summary>
    public const float RayHeight = 1.0f;
    /// <summary>Half the width of the body-wide line: a line this far either side must be clear too.</summary>
    public const float HalfWidth = 0.35f;
    /// <summary>Most openings searched per path.</summary>
    public const int MaxSearch = 20000;

    private readonly CellLibrary _library;
    private readonly Dictionary<uint, Graph> _graphs = new();

    public CellPaths(CellLibrary library) => _library = library;

    public string LastNote { get; private set; } = "";
    public string Source => "through the rooms";

    /// <summary>True when both ends are in indoor cells of one landblock that this can path through.</summary>
    public bool Covers(Position from, Position to)
    {
        if (!from.IsIndoors || LocalTo(from, to) is not { } local) return false;
        var g = GraphFor(from);
        return g.Cells.Count > 0 && g.Locate(from.Cell, from.Local) is not null && g.Locate(0, local) is not null;
    }

    /// <summary>True when someone standing there is inside one of the landblock's rooms.</summary>
    public bool InRoom(Position p) => p.IsIndoors && GraphFor(p).Locate(p.Cell, p.Local) is not null;

    public bool? StraightIsClear(Position from, Position to)
    {
        if (!from.IsIndoors || LocalTo(from, to) is not { } local) return null;
        var g = GraphFor(from);
        if (g.Locate(from.Cell, from.Local) is not { } a || g.Locate(0, local) is not { } b) return null;
        if (g.WideClear(Up(from.Local), Up(local), a, b)) return true;
        // An end in a doorway may be put in the room behind it: judged again from just inside each end.
        var way = local - from.Local;
        if (way.Length() < 4 * EndInset) return false;
        way = Vector3.Normalize(way) * EndInset;
        Vector3 start = from.Local + way, end = local - way;
        return g.Locate(from.Cell, start) is { } c && g.Locate(to.Cell, end) is { } d && g.WideClear(Up(start), Up(end), c, d);
    }

    private const float EndInset = 0.1f;

    public List<Position>? FindPath(Position from, Position to)
    {
        LastNote = "";
        if (!from.IsIndoors || LocalTo(from, to) is not { } local) { LastNote = "not indoors in one landblock"; return null; }
        var g = GraphFor(from);
        if (g.Locate(from.Cell, from.Local) is not { } a) { LastNote = "the start isn't in a room"; return null; }
        if (g.Locate(0, local) is not { } b) { LastNote = "the goal isn't in a room"; return null; }

        var start = new Point(from.Local, Up(from.Local));
        var goal = new Point(local, Up(local));
        // Up a hole there is no way: only if nothing else leads there is one gone through (the floors may still allow it).
        if ((g.Search(a, b, start, goal, climbs: false) ?? g.Search(a, b, start, goal)) is not { } route) { LastNote = "no doorways lead there"; return null; }

        var (points, legs) = route;
        var straight = Straighten(g, points, legs);
        uint lbHigh = from.Cell & 0xFFFF0000;
        return straight.Select(i => new Position(lbHigh | (legs[i - 1] & 0xFFFF), points[i].Feet, Quaternion.Identity)).ToList();
    }

    /// <summary>
    /// Greedy straightening: from each point, the farthest later point a body-wide line reaches.
    /// Returns the indices kept (the start, index 0, left out; the goal always last).
    /// </summary>
    private static List<int> Straighten(Graph g, List<Point> points, List<uint> legs)
    {
        var kept = new List<int>();
        int i = 0, last = points.Count - 1;
        while (i < last)
        {
            int next = i + 1;
            for (int j = last; j > i + 1; j--)
                if (g.WideClear(points[i].Ray, points[j].Ray, legs[i], legs[j - 1])) { next = j; break; }
            kept.Add(next);
            i = next;
        }
        return kept;
    }

    private static Vector3 Up(Vector3 feet) => feet + new Vector3(0, 0, RayHeight);

    /// <summary>The target's position in <paramref name="from"/>'s landblock, or null when it's another landblock.</summary>
    private static Vector3? LocalTo(Position from, Position to)
    {
        if (to.LandblockX == from.LandblockX && to.LandblockY == from.LandblockY) return to.Local;
        return null;
    }

    private Graph GraphFor(Position p)
    {
        uint key = p.Cell >> 16;
        if (!_graphs.TryGetValue(key, out var g))
        {
            if (_graphs.Count > 8) _graphs.Clear();
            g = _graphs[key] = Graph.Build(_library, p.LandblockX, p.LandblockY);
        }
        return g;
    }

    /// <summary>A path point: where the feet go, and where lines are tested from.</summary>
    internal readonly record struct Point(Vector3 Feet, Vector3 Ray);

    /// <summary>A doorway between two cells (one entry for both sides).</summary>
    internal sealed class Opening(int id, uint a, uint b, Point point)
    {
        public int Id { get; } = id;
        public uint A { get; } = a;
        public uint B { get; } = b;
        public Point Point { get; } = point;
        public uint Other(uint cell) => cell == A ? B : A;
    }

    internal sealed class Room
    {
        public required EnvCell Cell { get; init; }
        public required CellStruct Shape { get; init; }
        public required Vector3 Origin { get; init; }
        public required Quaternion Rotation { get; init; }
        public required Quaternion Inverse { get; init; }
        public required Vector3 Min { get; init; }
        public required Vector3 Max { get; init; }
        /// <summary>Portal polygon ids and the cell each leads to (0xFFFF: outdoors).</summary>
        public List<(ushort Polygon, uint To)> Doors { get; } = new();
        public List<Opening> Openings { get; } = new();

        public Vector3 ToLocal(Vector3 p) => Vector3.Transform(p - Origin, Inverse);
        public Vector3 ToBlock(Vector3 v) => Vector3.Transform(v, Rotation) + Origin;

        public bool Contains(Vector3 p) =>
            p.X >= Min.X && p.Y >= Min.Y && p.Z >= Min.Z && p.X <= Max.X && p.Y <= Max.Y && p.Z <= Max.Z
            && Shape.PointInCell(ToLocal(p));

        /// <summary>The middle of the room's floor plan, at height <paramref name="z"/> (a turn for a room a line can't cross).</summary>
        public Vector3 Middle(float z) => new((Min.X + Max.X) / 2, (Min.Y + Max.Y) / 2, z);
    }

    internal sealed class Graph
    {
        public Dictionary<uint, Room> Cells { get; } = new();
        public List<Opening> Openings { get; } = new();
        private readonly Dictionary<(uint, int, int), (float Cost, bool ViaMiddle)> _edges = new();

        public static Graph Build(CellLibrary library, int lbX, int lbY)
        {
            var g = new Graph();
            uint high = (uint)(lbX << 24 | lbY << 16);
            foreach (var cell in library.ReadCells(lbX, lbY))
            {
                if (library.GetStructure(cell) is not { CellBsp: not null } shape || shape.Vertices.Count == 0) continue;
                var q = cell.Frame.Orientation.LengthSquared() > 1e-8f ? Quaternion.Normalize(cell.Frame.Orientation) : Quaternion.Identity;
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                foreach (var v in shape.Vertices.Values)
                {
                    var w = Vector3.Transform(v.Position, q) + cell.Frame.Origin;
                    min = Vector3.Min(min, w);
                    max = Vector3.Max(max, w);
                }
                var room = new Room
                {
                    Cell = cell, Shape = shape, Origin = cell.Frame.Origin, Rotation = q, Inverse = Quaternion.Conjugate(q),
                    Min = min - new Vector3(0.05f), Max = max + new Vector3(0.05f),
                };
                foreach (var portal in cell.Portals)
                    if (shape.Polygons.ContainsKey(portal.PolygonId))
                        room.Doors.Add((portal.PolygonId, portal.LeadsOutside ? 0xFFFFu : high | portal.OtherCellId));
                g.Cells[cell.Id] = room;
            }

            // One opening per pair of doors that face each other: a door's point is matched with
            // the nearest door back from the other cell.
            var used = new HashSet<(uint, ushort)>();
            foreach (var (id, room) in g.Cells)
                foreach (var (poly, to) in room.Doors)
                {
                    if (to == 0xFFFF || !g.Cells.TryGetValue(to, out var other) || used.Contains((id, poly))) continue;
                    var point = DoorPoint(room, poly);
                    ushort back = 0;
                    float best = float.MaxValue;
                    foreach (var (otherPoly, otherTo) in other.Doors)
                    {
                        if (otherTo != id || used.Contains((to, otherPoly))) continue;
                        float d = Vector3.DistanceSquared(DoorPoint(other, otherPoly).Ray, point.Ray);
                        if (d < best) { best = d; back = otherPoly; }
                    }
                    used.Add((id, poly));
                    if (best < float.MaxValue) used.Add((to, back));
                    var opening = new Opening(g.Openings.Count, id, to, point);
                    g.Openings.Add(opening);
                    room.Openings.Add(opening);
                    other.Openings.Add(opening);
                }
            return g;
        }

        /// <summary>The middle of a doorway: its centre across, its bottom plus <see cref="RayHeight"/> for an upright one.</summary>
        private static Point DoorPoint(Room room, ushort polygon)
        {
            var verts = room.Shape.Polygons[polygon].VertexIds
                .Select(v => room.Shape.Vertices.TryGetValue((ushort)v, out var mv) ? room.ToBlock(mv.Position) : (Vector3?)null)
                .OfType<Vector3>().ToList();
            if (verts.Count == 0) return new Point(room.Origin, room.Origin);
            var centre = verts.Aggregate(Vector3.Zero, (s, v) => s + v) / verts.Count;
            float low = verts.Min(v => v.Z), high = verts.Max(v => v.Z);
            if (high - low < 0.5f) return new Point(centre, centre); // a floor or ceiling opening
            float ray = Math.Min(low + RayHeight, (low + high) / 2);
            return new Point(new Vector3(centre.X, centre.Y, low), new Vector3(centre.X, centre.Y, ray));
        }

        /// <summary>The cell holding a landblock-local feet point, trying <paramref name="hint"/> first; null when none.</summary>
        public uint? Locate(uint hint, Vector3 feet)
        {
            foreach (float up in (ReadOnlySpan<float>)[0.25f, 1.0f])
            {
                var p = feet + new Vector3(0, 0, up);
                if (Cells.TryGetValue(hint, out var h) && h.Contains(p)) return hint;
                foreach (var (id, room) in Cells) if (room.Contains(p)) return id;
            }
            return null;
        }

        /// <summary>A body-wide line: the centre line and one <see cref="HalfWidth"/> to either side all clear.</summary>
        public bool WideClear(Vector3 a, Vector3 b, uint startCell, uint endCell)
        {
            if (!Clear(a, b, startCell, endCell)) return false;
            var across = new Vector3(b.Y - a.Y, a.X - b.X, 0);
            if (across.LengthSquared() < 1e-6f) return true;
            across = Vector3.Normalize(across) * HalfWidth;
            return Clear(a + across, b + across, startCell, endCell) && Clear(a - across, b - across, startCell, endCell);
        }

        /// <summary>
        /// Walks the line <paramref name="a"/>→<paramref name="b"/> room by room from
        /// <paramref name="startCell"/>: it must leave each room through a doorway, touch no wall,
        /// and come to <paramref name="endCell"/>.
        /// </summary>
        public bool Clear(Vector3 a, Vector3 b, uint startCell, uint endCell)
        {
            float length = Vector3.Distance(a, b);
            if (length < 1e-3f) return true;
            float eps = 0.02f / length;
            uint cur = startCell;
            float tIn = 0;
            for (int step = 0; step < 256; step++)
            {
                if (!Cells.TryGetValue(cur, out var room)) return false;
                var la = room.ToLocal(a);
                var lb = room.ToLocal(b);
                if (cur == endCell) return !HitsWall(room, la, lb, tIn + eps, 1 - eps);

                float exit = float.MaxValue;
                uint to = 0;
                foreach (var (poly, door) in room.Doors)
                    if (Hits(room.Shape, room.Shape.Polygons[poly], la, lb, out float t) && t > tIn + eps * 0.5f && t < exit) { exit = t; to = door; }
                if (exit > 1) return false;                       // the line ends in the wrong room
                if (HitsWall(room, la, lb, tIn + eps, exit - eps)) return false;
                if (to == 0xFFFF) return false;                    // out of doors
                cur = to;
                tIn = exit;
            }
            return false;
        }

        private static bool HitsWall(Room room, Vector3 la, Vector3 lb, float from, float to)
        {
            if (to <= from) return false;
            foreach (var poly in room.Shape.PhysicsPolygons.Values)
                if (Hits(room.Shape, poly, la, lb, out float t) && t > from && t < to) return true;
            return false;
        }

        /// <summary>Where (0..1 along it) the segment crosses the polygon, by its fan of triangles.</summary>
        private static bool Hits(CellStruct shape, Polygon poly, Vector3 a, Vector3 b, out float t)
        {
            t = 0;
            var ids = poly.VertexIds;
            if (ids.Length < 3 || !shape.Vertices.TryGetValue((ushort)ids[0], out var v0)) return false;
            var dir = b - a;
            for (int i = 1; i + 1 < ids.Length; i++)
            {
                if (!shape.Vertices.TryGetValue((ushort)ids[i], out var v1) || !shape.Vertices.TryGetValue((ushort)ids[i + 1], out var v2)) continue;
                if (Triangle(a, dir, v0.Position, v1.Position, v2.Position, out t)) return true;
            }
            return false;
        }

        /// <summary>Möller–Trumbore, both faces, t limited to 0..1.</summary>
        private static bool Triangle(Vector3 o, Vector3 d, Vector3 p0, Vector3 p1, Vector3 p2, out float t)
        {
            t = 0;
            var e1 = p1 - p0;
            var e2 = p2 - p0;
            var h = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, h);
            if (MathF.Abs(det) < 1e-9f) return false;
            float inv = 1 / det;
            var s = o - p0;
            float u = Vector3.Dot(s, h) * inv;
            if (u < 0 || u > 1) return false;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) * inv;
            if (v < 0 || u + v > 1) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t >= 0 && t <= 1;
        }

        /// <summary>The cost and shape of crossing a room between two of its openings (or the ends).</summary>
        private (float Cost, bool ViaMiddle) Cross(uint cell, Point p, Point q, int pid, int qid)
        {
            var key = (cell, Math.Min(pid, qid), Math.Max(pid, qid));
            if (pid >= 0 && qid >= 0 && _edges.TryGetValue(key, out var cached)) return cached;
            var room = Cells[cell];
            (float, bool) edge;
            if (Clear(p.Ray, q.Ray, cell, cell)) edge = (Vector3.Distance(p.Ray, q.Ray), false);
            else
            {
                var mid = room.Middle((p.Ray.Z + q.Ray.Z) / 2);
                edge = (Vector3.Distance(p.Ray, mid) + Vector3.Distance(mid, q.Ray), true);
            }
            if (pid >= 0 && qid >= 0) _edges[key] = edge;
            return edge;
        }

        /// <summary>
        /// A* over the openings from <paramref name="start"/> in cell <paramref name="a"/> to
        /// <paramref name="goal"/> in <paramref name="b"/>. Returns the points (start first, goal
        /// last) and, for each leg, the cell it runs through; null when no doorways lead there.
        /// </summary>
        public (List<Point> Points, List<uint> Legs)? Search(uint a, uint b, Point start, Point goal, bool climbs = true)
        {
            if (a == b) return Expand([start, goal], [a], [-1, -2], b);

            const int Start = -1, Goal = -2;
            var dist = new Dictionary<int, float> { [Start] = 0 };
            var prev = new Dictionary<int, (int From, uint Via)>();
            var open = new PriorityQueue<(int Node, uint Cell), float>();
            open.Enqueue((Start, a), Vector3.Distance(start.Ray, goal.Ray));
            var closed = new HashSet<int>();
            int searched = 0;
            while (open.TryDequeue(out var item, out _))
            {
                var (node, _) = item;
                if (node == Goal) break;
                if (!closed.Add(node)) continue;
                if (++searched > MaxSearch) break;
                var here = node == Start ? start : Openings[node].Point;
                IEnumerable<uint> rooms = node == Start ? [a] : [Openings[node].A, Openings[node].B];
                foreach (uint cell in rooms)
                {
                    if (!Cells.TryGetValue(cell, out var room)) continue;
                    if (cell == b) Relax(Goal, goal, cell);
                    foreach (var o in room.Openings)
                        if (o.Id != node) Relax(o.Id, o.Point, cell);

                    void Relax(int to, Point there, uint via)
                    {
                        if (!climbs && Climbs(here, there)) return;
                        float d = dist[node] + Cross(via, here, there, node, to).Cost;
                        if (dist.TryGetValue(to, out float old) && old <= d) return;
                        dist[to] = d;
                        prev[to] = (node, via);
                        open.Enqueue((to, via), d + Vector3.Distance(there.Ray, goal.Ray));
                    }
                }
            }
            if (!prev.ContainsKey(Goal)) return null;

            var nodes = new List<int> { Goal };
            var legs = new List<uint>();
            for (int n = Goal; n != Start; n = prev[n].From)
            {
                legs.Add(prev[n].Via);
                nodes.Add(prev[n].From);
            }
            nodes.Reverse();
            legs.Reverse();
            var points = nodes.Select(n => n == Start ? start : n == Goal ? goal : Openings[n].Point).ToList();
            return Expand(points, legs, nodes, b);
        }

        /// <summary>Steeper up than any floor is walked: a shaft or a hole, that can only be fallen down.</summary>
        private static bool Climbs(Point from, Point to) =>
            to.Feet.Z - from.Feet.Z > 1.35f * Vector2.Distance(new(from.Feet.X, from.Feet.Y), new(to.Feet.X, to.Feet.Y)) + 1.5f;

        /// <summary>Adds a room's middle as a turn wherever a straight line across it would clip a wall.</summary>
        private (List<Point>, List<uint>) Expand(List<Point> points, List<uint> legs, List<int> ids, uint b)
        {
            var outPoints = new List<Point> { points[0] };
            var outLegs = new List<uint>();
            for (int i = 0; i < legs.Count; i++)
            {
                var (_, viaMiddle) = Cross(legs[i], points[i], points[i + 1], ids[i] < 0 ? -1 : ids[i], ids[i + 1] < 0 ? -1 : ids[i + 1]);
                if (viaMiddle)
                {
                    var mid = Cells[legs[i]].Middle((points[i].Ray.Z + points[i + 1].Ray.Z) / 2);
                    outPoints.Add(new Point(mid - new Vector3(0, 0, RayHeight), mid));
                    outLegs.Add(legs[i]);
                }
                outPoints.Add(points[i + 1]);
                outLegs.Add(legs[i]);
            }
            return (outPoints, outLegs);
        }
    }
}
