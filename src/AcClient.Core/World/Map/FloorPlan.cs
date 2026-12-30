using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.World.Map;

/// <summary>
/// Part of a floor plan whose floors lie between two heights: floor triangles (three points each)
/// and wall lines (two points each), in metres east and north of the landblock's south-west corner.
/// </summary>
public sealed record PlanLevel(float Low, float High, IReadOnlyList<Vector2> Floor, IReadOnlyList<Vector2> Walls)
{
    /// <summary>How far a height is above (+) or below (-) these floors; 0 between them.</summary>
    public float HeightOff(float z) => z > High ? z - High : z < Low ? z - Low : 0f;
}

/// <summary>A triangle of floor and the cell it is in, in metres from the landblock's south-west corner.</summary>
public readonly record struct PlanFloor(Vector3 A, Vector3 B, Vector3 C, uint Cell)
{
    public Vector3 Middle => (A + B + C) / 3;

    /// <summary>The floor's height at a point it covers, else null.</summary>
    public float? HeightAt(Vector2 p)
    {
        float d = (B.Y - C.Y) * (A.X - C.X) + (C.X - B.X) * (A.Y - C.Y);
        if (MathF.Abs(d) < 1e-6f) return null;
        float a = ((B.Y - C.Y) * (p.X - C.X) + (C.X - B.X) * (p.Y - C.Y)) / d;
        float b = ((C.Y - A.Y) * (p.X - C.X) + (A.X - C.X) * (p.Y - C.Y)) / d;
        const float edge = -1e-4f;
        return a < edge || b < edge || a + b > 1 - edge ? null : a * A.Z + b * B.Z + (1 - a - b) * C.Z;
    }
}

/// <summary>
/// A landblock's indoor cells seen from above, for the radar: dungeons and building interiors.
/// Floors are the collision polygons that face up; a floor's edge is a wall unless another floor
/// of the cell carries on from it or it lies in an opening to the next cell.
/// </summary>
public sealed class FloorPlan
{
    private const float LevelStep = 3f; // cells whose floors round to the same steps share a level
    private const float Near = 0.15f;   // an edge this close to an opening's plane is in it
    private readonly HashSet<uint> _open;

    public int BlockX { get; }
    public int BlockY { get; }
    public IReadOnlyList<PlanLevel> Levels { get; }
    /// <summary>Every triangle of floor with its height and cell.</summary>
    public IReadOnlyList<PlanFloor> Floors { get; }

    private FloorPlan(int x, int y, IReadOnlyList<PlanLevel> levels, IReadOnlyList<PlanFloor> floors, HashSet<uint> open) =>
        (BlockX, BlockY, Levels, Floors, _open) = (x, y, levels, floors, open);

    /// <summary>True for a cell that can be seen from outdoors (a building's room, not a dungeon's).</summary>
    public bool SeesOutside(uint cell) => _open.Contains(cell);

    public static FloorPlan Load(CellLibrary library, int blockX, int blockY) =>
        Build(blockX, blockY, library.ReadCells(blockX, blockY).Select(c => (c, library.GetStructure(c))));

    private sealed class Gathered
    {
        public float Low = float.MaxValue, High = float.MinValue;
        public readonly List<Vector2> Floor = new(), Walls = new();
    }

    public static FloorPlan Build(int blockX, int blockY, IEnumerable<(EnvCell Cell, CellStruct? Shape)> cells)
    {
        var open = new HashSet<uint>();
        var levels = new Dictionary<(int, int), Gathered>();
        var all = new List<PlanFloor>();
        foreach (var (cell, shape) in cells)
        {
            if (cell.SeenOutside) open.Add(cell.Id);
            if (shape is null) continue;
            var at = shape.Vertices.ToDictionary(v => v.Key, v => Vector3.Transform(v.Value.Position, cell.Frame.Orientation) + cell.Frame.Origin);
            var floors = shape.PhysicsPolygons.Values.Select(p => Points(p, at)).Where(p => p.Length >= 3 && FacesUp(p)).ToList();
            if (floors.Count == 0) continue;

            float low = floors.Min(f => f.Min(p => p.Z)), high = floors.Max(f => f.Max(p => p.Z));
            var key = ((int)MathF.Round(low / LevelStep), (int)MathF.Round(high / LevelStep));
            if (!levels.TryGetValue(key, out var level)) levels[key] = level = new Gathered();
            level.Low = MathF.Min(level.Low, low);
            level.High = MathF.Max(level.High, high);

            foreach (var f in floors)
                for (int i = 2; i < f.Length; i++)
                {
                    level.Floor.AddRange([Flat(f[0]), Flat(f[i - 1]), Flat(f[i])]);
                    all.Add(new PlanFloor(f[0], f[i - 1], f[i], cell.Id));
                }

            var openings = cell.Portals
                .Select(p => shape.Polygons.TryGetValue(p.PolygonId, out var poly) ? Points(poly, at) : [])
                .Where(p => p.Length >= 3).ToList();
            foreach (var (a, b) in OuterEdges(floors)) AddWalls(level.Walls, a, b, openings);
        }
        return new FloorPlan(blockX, blockY,
            levels.Values.Select(l => new PlanLevel(l.Low, l.High, l.Floor, l.Walls)).OrderBy(l => l.Low).ToList(), all, open);
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Y);

    private static Vector3[] Points(Polygon p, Dictionary<ushort, Vector3> at) =>
        p.VertexIds.All(v => at.ContainsKey((ushort)v)) ? p.VertexIds.Select(v => at[(ushort)v]).ToArray() : [];

    /// <summary>Facing up and walkable: steeper than about 53 degrees is a wall.</summary>
    private static bool FacesUp(Vector3[] p)
    {
        var n = Vector3.Zero;
        for (int i = 2; i < p.Length; i++) n += Vector3.Cross(p[i - 1] - p[0], p[i] - p[0]);
        return n.LengthSquared() > 1e-8f && n.Z / n.Length() > 0.6f;
    }

    /// <summary>The floors' edges that no other floor of the cell shares.</summary>
    private static IEnumerable<(Vector3 A, Vector3 B)> OuterEdges(List<Vector3[]> floors)
    {
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 20), (int)MathF.Round(p.Y * 20), (int)MathF.Round(p.Z * 20));
        var edges = new Dictionary<((int, int, int), (int, int, int)), (Vector3 A, Vector3 B, int Count)>();
        foreach (var f in floors)
            for (int i = 0; i < f.Length; i++)
            {
                Vector3 a = f[i], b = f[(i + 1) % f.Length];
                var ka = Key(a);
                var kb = Key(b);
                if (ka == kb) continue;
                var key = ka.CompareTo(kb) < 0 ? (ka, kb) : (kb, ka);
                edges[key] = edges.TryGetValue(key, out var e) ? (e.A, e.B, e.Count + 1) : (a, b, 1);
            }
        return edges.Values.Where(e => e.Count == 1).Select(e => (e.A, e.B));
    }

    /// <summary>Adds the edge, less the stretches that lie in an opening.</summary>
    private static void AddWalls(List<Vector2> walls, Vector3 a3, Vector3 b3, List<Vector3[]> openings)
    {
        Vector2 a = Flat(a3), b = Flat(b3);
        float length = Vector2.Distance(a, b);
        if (length < 0.05f) return;
        var along = (b - a) / length;
        var across = new Vector2(-along.Y, along.X);
        float floor = MathF.Max(a3.Z, b3.Z);

        var parts = new List<(float From, float To)> { (0f, length) };
        foreach (var o in openings)
        {
            if (o.Min(p => p.Z) > floor + 0.5f || o.Any(p => MathF.Abs(Vector2.Dot(Flat(p) - a, across)) > Near)) continue;
            float from = o.Min(p => Vector2.Dot(Flat(p) - a, along)), to = o.Max(p => Vector2.Dot(Flat(p) - a, along));
            parts = parts
                .SelectMany(p => new (float From, float To)[] { (p.From, MathF.Min(p.To, from)), (MathF.Max(p.From, to), p.To) })
                .Where(p => p.To - p.From > 0.05f).ToList();
        }
        foreach (var (from, to) in parts)
        {
            walls.Add(a + along * from);
            walls.Add(a + along * to);
        }
    }
}
