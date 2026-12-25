using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.Dat.Physics;

/// <summary>
/// A collision triangle soup in AC axes (x east, y north, z up): every three entries of
/// <see cref="Vertices"/> are one triangle, counter-clockwise seen from its front (AC's winding).
/// </summary>
public sealed class CollisionMesh
{
    public CollisionMesh(Vector3[] vertices)
    {
        Vertices = vertices;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in vertices) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        BoundsMin = min;
        BoundsMax = max;
    }

    public Vector3[] Vertices { get; }
    public int TriangleCount => Vertices.Length / 3;
    public Vector3 BoundsMin { get; }
    public Vector3 BoundsMax { get; }
}

/// <summary>An upright collision cylinder: centre of its base, radius and height (object space, AC axes).</summary>
public readonly record struct CollisionCylinder(Vector3 Base, float Radius, float Height);

/// <summary>A collision sphere: centre and radius (object space, AC axes).</summary>
public readonly record struct CollisionBall(Vector3 Centre, float Radius);

/// <summary>
/// What an object collides with, chosen as the client does: the parts' physics polygons when the
/// model has a physics BSP (buildings, rocks, walls), otherwise its cylinders (trees, posts),
/// otherwise its spheres. Empty when the model has none of these.
/// </summary>
public sealed class ObjectCollision
{
    public static readonly ObjectCollision Empty = new(null, [], []);

    public ObjectCollision(CollisionMesh? mesh, IReadOnlyList<CollisionCylinder> cylinders, IReadOnlyList<CollisionBall> spheres)
    {
        Mesh = mesh;
        Cylinders = cylinders;
        Spheres = spheres;
    }

    public CollisionMesh? Mesh { get; }
    public IReadOnlyList<CollisionCylinder> Cylinders { get; }
    public IReadOnlyList<CollisionBall> Spheres { get; }
    public bool IsEmpty => Mesh is null && Cylinders.Count == 0 && Spheres.Count == 0;
}

/// <summary>Turns physics polygons into triangle soups.</summary>
public static class CollisionBuilder
{
    /// <summary>Fan-triangulates polygons (transformed by a row-vector matrix) into <paramref name="into"/>; skips bad vertex ids.</summary>
    public static void AddPolygons(List<Vector3> into, IReadOnlyDictionary<ushort, ModelVertex> vertices, IEnumerable<Polygon> polygons, Matrix4x4 transform)
    {
        Span<Vector3> points = stackalloc Vector3[64];
        foreach (var poly in polygons)
        {
            int n = 0;
            foreach (short id in poly.VertexIds)
            {
                if (n == points.Length || !vertices.TryGetValue((ushort)id, out var v)) { n = -1; break; }
                points[n++] = Vector3.Transform(v.Position, transform);
            }
            for (int i = 1; i + 1 < n; i++)
            {
                // Degenerate slivers only upset the physics engine.
                if (Vector3.Cross(points[i] - points[0], points[i + 1] - points[0]).LengthSquared() < 1e-10f) continue;
                into.Add(points[0]);
                into.Add(points[i]);
                into.Add(points[i + 1]);
            }
        }
    }

    /// <summary>The physics polygons of a GfxObj, or null when it has none.</summary>
    public static CollisionMesh? FromGfxObj(GfxObj gfx, Matrix4x4 transform)
    {
        var soup = new List<Vector3>();
        AddPolygons(soup, gfx.Vertices, gfx.PhysicsPolygons.Values, transform);
        return soup.Count > 0 ? new CollisionMesh(soup.ToArray()) : null;
    }

    /// <summary>An indoor cell's walls, floors and ceilings in cell space, or null when it has none.</summary>
    public static CollisionMesh? FromCellStruct(CellStruct structure)
    {
        var soup = new List<Vector3>();
        AddPolygons(soup, structure.Vertices, structure.PhysicsPolygons.Values, Matrix4x4.Identity);
        return soup.Count > 0 ? new CollisionMesh(soup.ToArray()) : null;
    }
}

/// <summary>
/// Loads and caches the collision of models (Setup 0x02… or GfxObj 0x01… ids) from the portal dat.
/// Never throws on bad files: a failed id yields <see cref="ObjectCollision.Empty"/> and a reason in
/// <see cref="Failures"/>. Thread-safe.
/// </summary>
public sealed class CollisionLibrary
{
    private readonly Func<uint, byte[]?> _read;
    private readonly Dictionary<uint, ObjectCollision> _objects = new();
    private readonly Dictionary<uint, GfxObj?> _gfxObjs = new();
    private readonly Dictionary<uint, string> _failures = new();
    private readonly object _lock = new();

    public CollisionLibrary(DatDatabase portal) : this(portal.Read) { }

    /// <summary>Uses any file source (e.g. a test fixture) that returns bytes by id, or null.</summary>
    public CollisionLibrary(Func<uint, byte[]?> read) => _read = read;

    public IReadOnlyDictionary<uint, string> Failures { get { lock (_lock) return new Dictionary<uint, string>(_failures); } }

    public string? FailureReason(uint id) { lock (_lock) return _failures.GetValueOrDefault(id); }

    /// <summary>The collision of a model in its own space (AC axes), never null.</summary>
    public ObjectCollision Get(uint modelId)
    {
        lock (_lock)
        {
            if (_objects.TryGetValue(modelId, out var cached)) return cached;
            var built = Build(modelId);
            _objects[modelId] = built;
            return built;
        }
    }

    private ObjectCollision Build(uint id)
    {
        if ((id >> 24) == 0x01)
            return GetGfxObj(id) is { } gfx && CollisionBuilder.FromGfxObj(gfx, Matrix4x4.Identity) is { } single
                ? new ObjectCollision(single, [], []) : ObjectCollision.Empty;
        if ((id >> 24) != 0x02) { _failures[id] = "not a model id"; return ObjectCollision.Empty; }
        if (Load(id, Setup.Parse) is not { } setup) return ObjectCollision.Empty;

        if ((setup.Flags & SetupFlags.HasPhysicsBSP) != 0)
        {
            var soup = new List<Vector3>();
            var frames = setup.RestingFrames;
            for (int i = 0; i < setup.Parts.Count; i++)
            {
                if (setup.Parts[i] == 0 || GetGfxObj(setup.Parts[i]) is not { } part) continue;
                var frame = i < frames.Count ? frames[i] : PartFrame.Identity;
                var scale = i < setup.DefaultScale.Count ? setup.DefaultScale[i] : Vector3.One;
                CollisionBuilder.AddPolygons(soup, part.Vertices, part.PhysicsPolygons.Values, frame.ToMatrix(scale));
            }
            return soup.Count > 0 ? new ObjectCollision(new CollisionMesh(soup.ToArray()), [], []) : ObjectCollision.Empty;
        }
        if (setup.CylSpheres.Count > 0)
            return new ObjectCollision(null, setup.CylSpheres.Where(c => c.Radius > 0 && c.Height > 0)
                .Select(c => new CollisionCylinder(c.Origin, c.Radius, c.Height)).ToArray(), []);
        if (setup.Spheres.Count > 0)
            return new ObjectCollision(null, [], setup.Spheres.Where(s => s.Radius > 0)
                .Select(s => new CollisionBall(s.Origin, s.Radius)).ToArray());
        return ObjectCollision.Empty;
    }

    private GfxObj? GetGfxObj(uint id)
    {
        if (_gfxObjs.TryGetValue(id, out var cached)) return cached;
        return _gfxObjs[id] = Load(id, GfxObj.Parse);
    }

    private T? Load<T>(uint id, Func<byte[], T> parse) where T : class
    {
        try
        {
            var data = _read(id);
            if (data is null) { _failures[id] = "not in dat"; return null; }
            return parse(data);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            _failures[id] = $"{e.GetType().Name}: {e.Message}";
            return null;
        }
    }
}
