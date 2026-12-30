using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Physics;
using AcClient.Core.World;
using AcClient.Core.World.Map;

namespace AcClient.Core.Automation.Nav;

/// <summary>What a straight walk meets.</summary>
public enum WalkResult { Clear, Falls, Blocked }

/// <summary>
/// Walking in a dungeon without being there: its rooms' floors and walls and the objects standing in them
/// (stairs, pillars, crates), from the game files. Tells whether a straight walk can be made, step by step as a
/// body with a width would, and finds a way between two places. What the server puts there (doors, monsters)
/// isn't known. Places are metres from the landblock's corner. Not thread-safe.
/// </summary>
public sealed class FloorWalk
{
    /// <summary>The highest step taken, the deepest drop that isn't a fall, and half a body's width.</summary>
    public const float StepUp = 0.7f, Fall = 1.5f, HalfBody = 0.35f;
    private const float Tile = 3f, Pace = 0.5f, Grid = 0.75f;
    private const int MostSearched = 80000;

    private sealed record Solid(Vector3 A, Vector3 B, Vector3 C)
    {
        public readonly Vector3 Min = Vector3.Min(A, Vector3.Min(B, C)), Max = Vector3.Max(A, Vector3.Max(B, C));
    }
    private readonly Dictionary<(int, int), List<PlanFloor>> _floors = new();
    private readonly Dictionary<(int, int), List<Solid>> _solids = new();
    private readonly Dictionary<(int, int), List<CollisionCylinder>> _posts = new();
    private readonly List<PlanFloor> _things = new();

    /// <summary>The walkable tops of the objects in the rooms: stairs above all.</summary>
    public IReadOnlyList<PlanFloor> Things => _things;
    public bool Empty => _floors.Count == 0;

    /// <summary>Reads a landblock's rooms: slow for a big dungeon, so for a background thread.</summary>
    public static FloorWalk Load(CellLibrary cells, CollisionLibrary objects, int x, int y)
    {
        var walk = new FloorWalk();
        var rooms = new CellPaths(cells);
        var soup = new List<Vector3>();
        foreach (var cell in cells.ReadCells(x, y))
        {
            if (cells.GetStructure(cell) is { } shape)
            {
                soup.Clear();
                CollisionBuilder.AddPolygons(soup, shape.Vertices, shape.PhysicsPolygons.Values, cell.Frame.ToMatrix(Vector3.One));
                // Some of a room's upward faces are the far side of its walls: only what someone inside can stand on counts.
                walk.Add(soup, cell.Id, thing: false, f => new[] { f.Middle, (f.A + f.Middle) / 2, (f.B + f.Middle) / 2, (f.C + f.Middle) / 2 }
                    .Any(p => rooms.InRoom(new Position(cell.Id, p, Quaternion.Identity))));
            }
            foreach (var placed in cell.StaticObjects)
            {
                var it = objects.Get(placed.ModelId);
                var at = placed.Frame.ToMatrix(Vector3.One);
                if (it.Mesh is { } mesh) walk.Add(mesh.Vertices.Select(v => Vector3.Transform(v, at)).ToList(), cell.Id, thing: true, _ => true);
                foreach (var c in it.Cylinders) walk.Post(c with { Base = Vector3.Transform(c.Base, at) });
                foreach (var b in it.Spheres) walk.Post(new CollisionCylinder(Vector3.Transform(b.Centre, at) - new Vector3(0, 0, b.Radius), b.Radius, 2 * b.Radius));
            }
        }
        return walk;
    }

    /// <summary>Adds triangles: those a character can stand on as floor, the rest as walls.</summary>
    public void Add(IReadOnlyList<Vector3> triangles, uint cell, bool thing = false, Func<PlanFloor, bool>? stands = null)
    {
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            Vector3 a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            var n = Vector3.Cross(b - a, c - a);
            float up = n.Z / MathF.Max(n.Length(), 1e-6f);
            if (up > 0.6f)
            {
                var floor = new PlanFloor(a, b, c, cell);
                if (stands is not null && !stands(floor)) continue;
                if (thing) _things.Add(floor);
                Index(_floors, a, b, c, floor, 0);
            }
            else if (up > -0.9f) Index(_solids, a, b, c, new Solid(a, b, c), HalfBody); // flat ceilings are over every head
        }
    }

    private void Post(CollisionCylinder c)
    {
        var r = new Vector3(c.Radius + HalfBody, c.Radius + HalfBody, 0);
        Index(_posts, c.Base - r, c.Base + r, c.Base, c, 0);
    }

    private static int At(float metres) => (int)MathF.Floor(metres / Tile);

    private static void Index<T>(Dictionary<(int, int), List<T>> into, Vector3 a, Vector3 b, Vector3 c, T item, float wider)
    {
        int x1 = At(MathF.Max(a.X, MathF.Max(b.X, c.X)) + wider), y1 = At(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + wider);
        for (int x = At(MathF.Min(a.X, MathF.Min(b.X, c.X)) - wider); x <= x1; x++)
            for (int y = At(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - wider); y <= y1; y++)
                (into.TryGetValue((x, y), out var list) ? list : into[(x, y)] = new()).Add(item);
    }

    // ------------------------------------------------------------------ standing

    /// <summary>The floor at a spot nearest <paramref name="height"/>, with its cell; null where there is none.</summary>
    public (float Z, uint Cell)? FloorAt(Vector2 at, float height)
    {
        (float Z, uint Cell)? best = null;
        if (_floors.TryGetValue((At(at.X), At(at.Y)), out var here))
            foreach (var f in here)
                if (f.HeightAt(at) is { } z && (best is null || MathF.Abs(z - height) < MathF.Abs(best.Value.Z - height))) best = (z, f.Cell);
        return best;
    }

    /// <summary>What feet at height <paramref name="z"/> come to stand on: the highest floor no more than a step up.</summary>
    private (float Z, uint Cell)? Under(Vector2 at, float z)
    {
        (float Z, uint Cell)? best = null;
        if (_floors.TryGetValue((At(at.X), At(at.Y)), out var here))
            foreach (var f in here)
                if (f.HeightAt(at) is { } h && h <= z + StepUp && (best is null || h > best.Value.Z)) best = (h, f.Cell);
        return best;
    }

    // ------------------------------------------------------------------ walking

    /// <summary>A body's width moves from one spot to one near it without touching a wall or an object.</summary>
    private bool Free(Vector3 a, Vector3 b)
    {
        var way = new Vector2(b.X - a.X, b.Y - a.Y);
        if (way.LengthSquared() < 1e-8f) return true;
        if (a.Z - b.Z > Fall) b.Z = a.Z; // over the edge first, then down
        way = Vector2.Normalize(way) * HalfBody;
        var side = new Vector3(-way.Y, way.X, 0);
        Vector3 knee = new(0, 0, StepUp + 0.05f), chest = new(0, 0, 1.4f), wide = new(HalfBody, HalfBody, 0);
        Vector3 min = Vector3.Min(a, b) + knee - wide, max = Vector3.Max(a, b) + chest + wide;
        for (int x = At(MathF.Min(a.X, b.X)); x <= At(MathF.Max(a.X, b.X)); x++)
            for (int y = At(MathF.Min(a.Y, b.Y)); y <= At(MathF.Max(a.Y, b.Y)); y++)
            {
                if (_solids.TryGetValue((x, y), out var solids))
                    foreach (var s in solids)
                    {
                        if (s.Min.X > max.X || s.Max.X < min.X || s.Min.Y > max.Y || s.Max.Y < min.Y || s.Min.Z > max.Z || s.Max.Z < min.Z) continue;
                        foreach (var up in (ReadOnlySpan<Vector3>)[knee, chest])
                            if (Hits(a + up, b + up, s) || Hits(a + up + side, b + up + side, s) || Hits(a + up - side, b + up - side, s)
                                || Hits(b + up + side, b + up - side, s)) return false;
                    }
                if (_posts.TryGetValue((x, y), out var posts))
                    foreach (var p in posts)
                    {
                        if (p.Base.Z + p.Height < MathF.Min(a.Z, b.Z) + knee.Z || p.Base.Z > MathF.Max(a.Z, b.Z) + chest.Z) continue;
                        Vector2 from = new(a.X, a.Y), to = new(b.X, b.Y), post = new(p.Base.X, p.Base.Y);
                        float t = Math.Clamp(Vector2.Dot(post - from, to - from) / (to - from).LengthSquared(), 0, 1);
                        if (Vector2.Distance(from + (to - from) * t, post) < p.Radius + HalfBody * 0.8f) return false;
                    }
            }
        return true;
    }

    private static bool Hits(Vector3 from, Vector3 to, Solid s)
    {
        Vector3 d = to - from, e1 = s.B - s.A, e2 = s.C - s.A, h = Vector3.Cross(d, e2);
        float det = Vector3.Dot(e1, h);
        if (MathF.Abs(det) < 1e-9f) return false;
        float inv = 1 / det;
        var o = from - s.A;
        float u = Vector3.Dot(o, h) * inv;
        if (u < 0 || u > 1) return false;
        var q = Vector3.Cross(o, e1);
        float v = Vector3.Dot(d, q) * inv;
        if (v < 0 || u + v > 1) return false;
        float t = Vector3.Dot(e2, q) * inv;
        return t is >= 0 and <= 1;
    }

    /// <summary>The straight walk between two places, both on a floor.</summary>
    public WalkResult Walk(Vector3 a, Vector3 b)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)) / Pace));
        var at = a;
        bool fell = false, seam = false;
        for (int i = 1; i <= steps; i++)
        {
            var next = Vector2.Lerp(new(a.X, a.Y), new(b.X, b.Y), (float)i / steps);
            float z = at.Z;
            if (Under(next, at.Z) is { } floor) { z = floor.Z; seam = false; }
            else if (seam) return WalkResult.Blocked; // one step over nothing may be a crack between rooms; two are not
            else seam = true;
            fell |= at.Z - z > Fall;
            var to = new Vector3(next, z);
            if (!Free(at, to)) return WalkResult.Blocked;
            at = to;
        }
        return MathF.Abs(at.Z - b.Z) > StepUp + 0.3f ? WalkResult.Blocked : fell ? WalkResult.Falls : WalkResult.Clear;
    }

    /// <summary>Whether a body has the room to stand there.</summary>
    private bool Fits(Vector3 at) =>
        Free(at - new Vector3(0.1f, 0, 0), at + new Vector3(0.1f, 0, 0)) && Free(at - new Vector3(0, 0.1f, 0), at + new Vector3(0, 0.1f, 0));

    /// <summary>The place itself, or when it is inside a wall or an object the nearest within two steps where a body fits.</summary>
    public Position MakeRoom(Position p)
    {
        if (Fits(p.Local)) return p;
        for (float r = 0.25f; r <= 1.5f; r += 0.25f)
            for (int i = 0; i < 16; i++)
            {
                var (y, x) = MathF.SinCos(i * MathF.Tau / 16);
                var at = new Vector2(p.Local.X + x * r, p.Local.Y + y * r);
                if (FloorAt(at, p.Local.Z) is { } f && MathF.Abs(f.Z - p.Local.Z) <= StepUp && Fits(new Vector3(at, f.Z)))
                    return new Position(f.Cell, new Vector3(at, f.Z), p.Rotation);
            }
        return p;
    }

    // ------------------------------------------------------------------ finding a way

    private sealed record Spot(Vector3 At, uint Cell);

    /// <summary>
    /// The turns of a walk to <paramref name="to"/>, itself the last; without a drop when there is such a way, else with.
    /// Null when there is none.
    /// </summary>
    public List<Position>? Path(Vector3 from, Vector3 to, uint goalCell) => Search(from, to, goalCell, falls: false) ?? Search(from, to, goalCell, falls: true);

    private static readonly (int X, int Y)[] Around = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>A* over a grid laid on the floors, round the start.</summary>
    private List<Position>? Search(Vector3 from, Vector3 to, uint goalCell, bool falls)
    {
        (int, int, int) Key(int x, int y, float z) => (x, y, (int)MathF.Round(z * 1.5f));
        var start = Key(0, 0, from.Z);
        var spots = new Dictionary<(int, int, int), Spot> { [start] = new(from, 0) };
        var cost = new Dictionary<(int, int, int), float> { [start] = 0 };
        var back = new Dictionary<(int, int, int), (int, int, int)>();
        var tight = new Dictionary<(int, int, int), bool>();
        var done = new HashSet<(int, int, int)>();
        var open = new PriorityQueue<(int, int, int), float>();
        open.Enqueue(start, Vector3.Distance(from, to));
        while (open.TryDequeue(out var key, out _))
        {
            if (!done.Add(key)) continue;
            if (done.Count > MostSearched) return null;
            var here = spots[key];
            if (Vector3.Distance(here.At, to) < Grid * 1.6f && Walk(here.At, to) is var last && (last == WalkResult.Clear || falls && last == WalkResult.Falls))
                return Straighten(Trace(key), to, goalCell, falls);
            foreach (var (dx, dy) in Around)
            {
                int x = key.Item1 + dx, y = key.Item2 + dy;
                if (Go(here.At, new Vector2(from.X + x * Grid, from.Y + y * Grid), falls) is not { } next) continue;
                if (here.At.Z - next.At.Z > Fall && Walk(here.At, next.At) == WalkResult.Blocked) continue;
                var nk = Key(x, y, next.At.Z);
                if (done.Contains(nk)) continue;
                spots.TryAdd(nk, next);
                // Along the middle of a passage rather than its walls, and down a hole only if it saves a good way.
                if (!tight.TryGetValue(nk, out bool close)) tight[nk] = close = Close(next.At);
                float d = cost[key] + Vector3.Distance(here.At, next.At) * (close ? 2.5f : 1) + (here.At.Z - next.At.Z > Fall ? 40 : 0);
                if (cost.TryGetValue(nk, out float old) && old <= d) continue;
                (cost[nk], back[nk], spots[nk]) = (d, key, next);
                open.Enqueue(nk, d + Vector3.Distance(next.At, to));
            }
        }
        return null;

        List<Spot> Trace((int, int, int) key)
        {
            var way = new List<Spot> { spots[key] };
            while (back.TryGetValue(key, out var before)) way.Add(spots[key = before]);
            way.Reverse();
            return way;
        }
    }

    /// <summary>One step of the grid, or null when it can't be taken.</summary>
    private Spot? Go(Vector3 a, Vector2 b, bool falls)
    {
        // Looked at half way too: a step's length may pass over a stair.
        if (Under((new Vector2(a.X, a.Y) + b) / 2, a.Z) is not { } half) return null;
        if (!falls && a.Z - half.Z > Fall) return null;
        if (Under(b, half.Z) is not { } end) return null;
        if (!falls && half.Z - end.Z > Fall) return null;
        Vector3 middle = new((new Vector2(a.X, a.Y) + b) / 2, half.Z), there = new(b, end.Z);
        return Free(a, middle) && Free(middle, there) ? new Spot(there, end.Cell) : null;
    }

    /// <summary>A wall, an object or an edge is within a long step.</summary>
    private bool Close(Vector3 at)
    {
        foreach (var (dx, dy) in Around)
        {
            var b = new Vector2(at.X + dx * 0.9f, at.Y + dy * 0.9f);
            if (Under(b, at.Z) is not { } floor || at.Z - floor.Z > Fall || !Free(at, new Vector3(b, floor.Z))) return true;
        }
        return false;
    }

    /// <summary>Leaves only the turns: from each kept spot, on to the farthest that can be walked to straight.</summary>
    private List<Position> Straighten(List<Spot> way, Vector3 to, uint goalCell, bool falls)
    {
        way.Add(new Spot(to, goalCell));
        var kept = new List<Position>();
        int i = 0, last = way.Count - 1;
        while (i < last)
        {
            int reach = i + 1;
            for (int jump = 64; jump > 0; jump /= 2)
                while (reach + jump <= last && Good(i, reach + jump)) reach += jump;
            i = reach;
            kept.Add(new Position(way[i].Cell, way[i].At, Quaternion.Identity));
        }
        return kept;

        // A straight line that falls where the way found doesn't is no shortcut.
        bool Good(int from, int next) => Walk(way[from].At, way[next].At) == WalkResult.Clear;
    }
}
