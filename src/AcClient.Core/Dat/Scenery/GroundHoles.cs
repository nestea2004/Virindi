using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Physics;

namespace AcClient.Core.Dat.Scenery;

/// <summary>
/// Where the landscape is left out: inside rooms that go below it. A stair or passage down from a
/// building's door runs through the ground, which the original client never shows (nor makes solid)
/// inside a room; drawn whole, it lay over the way down like a lid.
/// </summary>
public sealed class GroundHoles
{
    /// <summary>A room has to reach this far under the ground, in metres: floors laid on it need no hole.</summary>
    public const float Deep = 0.1f;
    private const float Hair = 1e-4f;

    private sealed record Room(Vector3 Min, Vector3 Max, Vector3[] Corners, Plane[] Sides);

    private readonly List<Room> _rooms = new();
    private readonly List<Vector2[]> _covers = new(); // seen from above, each wound anticlockwise
    private readonly List<Vector3[]> _waysIn = new();

    /// <summary>Outlines of the openings between these rooms and the outdoors, landblock-local.</summary>
    public IReadOnlyList<Vector3[]> WaysIn => _waysIn;

    /// <summary>The rooms of a landblock that can be reached from outdoors (a dungeon sharing the landblock stays under its ground).</summary>
    public GroundHoles(CellLibrary cells, int lbX, int lbY)
    {
        var all = cells.GetCells(lbX, lbY).Select(c => c.Cell).ToDictionary(c => c.Id & 0xFFFF);
        var reached = new HashSet<uint>(all.Values.Where(c => c.Portals.Any(p => p.LeadsOutside)).Select(c => c.Id & 0xFFFF));
        var open = new Queue<uint>(reached);
        while (open.TryDequeue(out uint id))
            foreach (var p in all[id].Portals)
                if (!p.LeadsOutside && all.ContainsKey(p.OtherCellId) && reached.Add(p.OtherCellId)) open.Enqueue(p.OtherCellId);
        foreach (uint id in reached)
            if (cells.GetStructure(all[id]) is { CellBsp: { } bsp } structure && structure.Vertices.Count > 0)
            {
                var frame = all[id].Frame;
                Add(bsp.Sides(), structure.Vertices.Values.Select(v => v.Position), frame.Origin, frame.Orientation);
                foreach (var p in all[id].Portals)
                    if (structure.Polygons.TryGetValue(p.PolygonId, out var opening))
                    {
                        var outline = opening.VertexIds.Select(i => structure.Vertices[(ushort)i].Position).ToArray();
                        if (!p.LeadsOutside) AddOpening(outline, frame.Origin, frame.Orientation);
                        // A way in from outdoors stays open, a pit in the ground too.
                        else
                        {
                            var place = Placed(frame.Origin, frame.Orientation);
                            AddCover(outline, place);
                            _waysIn.Add(outline.Select(v => Vector3.Transform(v, place)).ToArray());
                        }
                    }
            }
    }

    /// <summary>Rooms given by hand (tests): each the inside of its planes, normals inward.</summary>
    public GroundHoles(IEnumerable<(Plane[] Sides, Vector3[] Corners)> rooms)
    {
        foreach (var (sides, corners) in rooms) Add(sides, corners, Vector3.Zero, Quaternion.Identity);
    }

    /// <summary>
    /// A hole in a floor (a level opening from one room to the one below). Where that floor lies on the
    /// ground neither room goes through it, so the opening is taken as a shallow room of its own.
    /// </summary>
    public void AddOpening(Vector3[] outline, Vector3 origin, Quaternion turn)
    {
        const float reach = 0.35f;
        if (outline.Length < 3) return;
        turn = turn.LengthSquared() > 1e-8f ? Quaternion.Normalize(turn) : Quaternion.Identity;
        var at = outline.Select(v => Vector3.Transform(v, turn) + origin).ToArray();
        var normal = Vector3.Zero;
        for (int i = 1; i + 1 < at.Length; i++) normal += Vector3.Cross(at[i] - at[0], at[i + 1] - at[0]);
        if (normal.Length() < 1e-4f || MathF.Abs(normal.Z) < 0.9f * normal.Length()) return;
        var sides = new List<Plane>();
        for (int i = 0; i < at.Length; i++)
        {
            Vector3 a = at[i], along = at[(i + 1) % at.Length] - a;
            var inward = new Vector3(-along.Y, along.X, 0) * MathF.Sign(normal.Z);
            if (inward.Length() < 1e-4f) continue;
            inward = Vector3.Normalize(inward);
            sides.Add(new Plane(inward, -Vector3.Dot(inward, a)));
        }
        var up = new Vector3(0, 0, reach);
        Add(sides, at.SelectMany(v => new[] { v - up, v + up }), Vector3.Zero, Quaternion.Identity);
    }

    private void Add(IEnumerable<Plane> sides, IEnumerable<Vector3> corners, Vector3 origin, Quaternion turn)
    {
        turn = turn.LengthSquared() > 1e-8f ? Quaternion.Normalize(turn) : Quaternion.Identity;
        var own = corners.ToList();
        Vector3 min = own.Aggregate(Vector3.Min), max = own.Aggregate(Vector3.Max);
        // The room's own box too, should its volume be left open on a side.
        var planes = sides.Concat(new Plane[]
        {
            new(Vector3.UnitX, -min.X), new(-Vector3.UnitX, max.X), new(Vector3.UnitY, -min.Y),
            new(-Vector3.UnitY, max.Y), new(Vector3.UnitZ, -min.Z), new(-Vector3.UnitZ, max.Z),
        }).Select(p =>
        {
            var n = Vector3.Transform(p.Normal, turn);
            return new Plane(n, p.D - Vector3.Dot(n, origin));
        }).ToArray();
        var placed = own.Select(c => Vector3.Transform(c, turn) + origin).ToArray();
        _rooms.Add(new Room(placed.Aggregate(Vector3.Min), placed.Aggregate(Vector3.Max), placed, planes));
    }

    /// <summary>
    /// What is left of a ground triangle (landblock-local) outside the rooms, as triangles whose
    /// corners are weights of the given ones and wound like it; null when all of it is.
    /// </summary>
    public List<Vector3>? Cut(Vector3 a, Vector3 b, Vector3 c) => CutPieces(a, b, c, null) is { } left ? Triangles(left) : null;

    /// <summary>
    /// The part of a ground triangle that <see cref="Cut"/> takes out with nothing over it: rooms reach out
    /// from under their building (a wedge of stair past a tower's foot, a tunnel through a hillside), where
    /// the landscape shows a hole to whoever stands outdoors. Weights as in <see cref="Cut"/>; null when none.
    /// </summary>
    public List<Vector3>? Bare(Vector3 a, Vector3 b, Vector3 c)
    {
        var taken = new List<List<Vector3>>();
        if (CutPieces(a, b, c, taken) is null) return null;
        Vector2 At(Vector3 w) { var p = a * w.X + b * w.Y + c * w.Z; return new(p.X, p.Y); }
        var bare = new List<Vector3>();
        foreach (var hole in taken)
        {
            List<List<Vector3>> pieces = [hole];
            var (low, high) = Box(hole.Select(At));
            foreach (var cover in _covers)
            {
                var (from, to) = Box(cover);
                if (from.X > high.X || from.Y > high.Y || to.X < low.X || to.Y < low.Y) continue;
                var left = new List<List<Vector3>>();
                foreach (var piece in pieces)
                {
                    var inside = piece;
                    var outside = new List<List<Vector3>>();
                    for (int i = 0; i < cover.Length && inside.Count >= 3; i++)
                    {
                        Vector2 p = cover[i], along = Vector2.Normalize(cover[(i + 1) % cover.Length] - p);
                        var (kept, off) = Split(inside, w => { var q = At(w) - p; return along.X * q.Y - along.Y * q.X; });
                        if (off.Count >= 3) outside.Add(off);
                        inside = kept;
                    }
                    if (inside.Count < 3) left.Add(piece);
                    else left.AddRange(outside.Where(o => !Sliver(o, At)));
                }
                pieces = left;
                if (pieces.Count == 0) break;
            }
            bare.AddRange(Triangles(pieces.Where(p => !Sliver(p, At))));
        }
        return bare.Count > 0 ? bare : null;
    }

    /// <summary>Tells <see cref="Bare"/> of a model standing in the landblock: what is under it needs no ground.</summary>
    /// <param name="place">From the model's own space to the landblock's.</param>
    public void AddCover(ModelMesh model, Matrix4x4 place)
    {
        foreach (var part in model.Submeshes)
            for (int i = 0; i + 2 < part.Indices.Count; i += 3)
                AddCover([part.Positions[part.Indices[i]], part.Positions[part.Indices[i + 1]], part.Positions[part.Indices[i + 2]]], place);
    }

    private void AddCover(Vector3[] outline, Matrix4x4 place)
    {
        var at = outline.Select(v => Vector3.Transform(v, place)).Select(v => new Vector2(v.X, v.Y)).ToArray();
        for (int i = 1; i + 1 < at.Length; i++)
        {
            Vector2 a = at[0], b = at[i], c = at[i + 1];
            float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (MathF.Abs(area) > 1e-3f) _covers.Add(area > 0 ? [a, b, c] : [a, c, b]); // walls cover nothing
        }
    }

    /// <summary>From a frame's own space to the one it stands in.</summary>
    public static Matrix4x4 Placed(Vector3 origin, Quaternion turn) =>
        Matrix4x4.CreateFromQuaternion(turn.LengthSquared() > 1e-8f ? Quaternion.Normalize(turn) : Quaternion.Identity) * Matrix4x4.CreateTranslation(origin);

    private static (Vector2 Low, Vector2 High) Box(IEnumerable<Vector2> points)
    {
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var p in points) (low, high) = (Vector2.Min(low, p), Vector2.Max(high, p));
        return (low, high);
    }

    /// <summary>Under 2 cm wide: what rounding leaves between two covers side by side.</summary>
    private static bool Sliver(List<Vector3> piece, Func<Vector3, Vector2> at)
    {
        var p = piece.Select(at).ToArray();
        float area = 0, longest = 0;
        for (int i = 0; i < p.Length; i++)
        {
            var next = p[(i + 1) % p.Length];
            area += p[i].X * next.Y - p[i].Y * next.X;
            longest = MathF.Max(longest, (next - p[i]).Length());
        }
        return MathF.Abs(area) / 2 < 0.02f * longest;
    }

    private static List<Vector3> Triangles(IEnumerable<List<Vector3>> pieces)
    {
        var triangles = new List<Vector3>();
        foreach (var p in pieces)
            for (int i = 1; i + 1 < p.Count; i++) { triangles.Add(p[0]); triangles.Add(p[i]); triangles.Add(p[i + 1]); }
        return triangles;
    }

    private List<List<Vector3>>? CutPieces(Vector3 a, Vector3 b, Vector3 c, List<List<Vector3>>? taken)
    {
        Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
        var up = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        if (up.Z < 0) up = -up;
        Vector3 At(Vector3 w) => a * w.X + b * w.Y + c * w.Z;

        List<List<Vector3>> pieces = [[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ]];
        bool cut = false;
        foreach (var room in _rooms)
        {
            if (room.Max.X < min.X || room.Max.Y < min.Y || room.Max.Z < min.Z || room.Min.X > max.X || room.Min.Y > max.Y || room.Min.Z > max.Z) continue;
            if (!room.Corners.Any(v => Vector3.Dot(v - a, up) < -Deep)) continue;
            var left = new List<List<Vector3>>();
            foreach (var piece in pieces)
            {
                var inside = piece;
                var outside = new List<List<Vector3>>();
                foreach (var side in room.Sides)
                {
                    var (kept, off) = Split(inside, w => Vector3.Dot(side.Normal, At(w)) + side.D);
                    if (off.Count >= 3) outside.Add(off);
                    inside = kept;
                    if (inside.Count < 3) break;
                }
                if (inside.Count < 3) left.Add(piece); // not in this room at all: left whole
                else { left.AddRange(outside); taken?.Add(inside); cut = true; }
            }
            pieces = left;
        }
        return cut ? pieces : null;
    }

    /// <summary>
    /// A building's collision with its flat underside left out inside the rooms, as the ground is: a
    /// building's shell is closed below, also where its stairs go down. Null when nothing is in the way.
    /// </summary>
    /// <param name="place">From the building's own space to the landblock's.</param>
    public CollisionMesh? OpenUnderside(CollisionMesh building, Matrix4x4 place)
    {
        var from = building.Vertices;
        List<Vector3>? made = null;
        for (int i = 0; i + 2 < from.Length; i += 3)
        {
            Vector3 a = from[i], b = from[i + 1], c = from[i + 2];
            Vector3 pa = Vector3.Transform(a, place), pb = Vector3.Transform(b, place), pc = Vector3.Transform(c, place);
            var n = Vector3.Cross(pb - pa, pc - pa);
            var left = n.Z < -0.7f * n.Length() ? Cut(pa, pb, pc) : null; // faces down; floors stay
            if (left is not null) made ??= new List<Vector3>(from[..i]);
            if (made is null) continue;
            if (left is null) { made.Add(a); made.Add(b); made.Add(c); }
            else foreach (var w in left) made.Add(a * w.X + b * w.Y + c * w.Z);
        }
        return made is null ? null : new CollisionMesh(made.ToArray());
    }

    /// <summary>A convex outline split by a plane: the part in front (inside) and the part behind.</summary>
    private static (List<Vector3> Front, List<Vector3> Behind) Split(List<Vector3> outline, Func<Vector3, float> side)
    {
        var d = outline.Select(side).ToArray();
        if (d.All(x => x <= Hair)) return ([], outline);
        if (d.All(x => x >= -Hair)) return (outline, []);
        List<Vector3> front = new(), behind = new();
        for (int i = 0; i < outline.Count; i++)
        {
            int j = (i + 1) % outline.Count;
            if (d[i] >= -Hair) front.Add(outline[i]);
            if (d[i] <= Hair) behind.Add(outline[i]);
            if (d[i] > Hair && d[j] < -Hair || d[i] < -Hair && d[j] > Hair)
            {
                var between = Vector3.Lerp(outline[i], outline[j], d[i] / (d[i] - d[j]));
                front.Add(between);
                behind.Add(between);
            }
        }
        return (front, behind);
    }
}
