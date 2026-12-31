using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Physics;
using Godot;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>
/// Turns AC collision (<see cref="CollisionLibrary"/>, <see cref="CollisionBuilder"/>) into Godot
/// shapes, once per model or cell shape, so every placement shares them. Shapes are in the
/// model's own space, converted to Godot axes; placements give them a transform.
/// </summary>
public sealed class CollisionCache
{
    /// <summary>The physics layer world geometry (and anything the player bumps into) lives on.</summary>
    public const uint WorldLayer = 1;

    /// <summary>
    /// The layer of bodies the server moves (creatures, other players). Kept off <see cref="WorldLayer"/>:
    /// the physics engine pushes the player's capsule out of anything on its mask that overlaps it, and a
    /// creature walking into the player then shoved them through walls and off ledges. The mover treats
    /// these as obstacles that only stop the player's own move (<see cref="AcClient.Core.World.Movement.BodyObstacles"/>).
    /// </summary>
    public const uint ObstacleLayer = 2;

    /// <summary>
    /// The ground over rooms that reach out from under their building (<see cref="AcClient.Core.Dat.Scenery.OpenGround"/>).
    /// Off <see cref="WorldLayer"/>: solid only to a player outdoors, or it would lie over the way down like a lid.
    /// </summary>
    public const uint GroundOverRoomsLayer = 4;

    /// <summary>Everything on <see cref="WorldLayer"/> but the rooms' own walls and floors: what is there for a player walking over them.</summary>
    public const uint OutdoorLayer = 8;

    private readonly CollisionLibrary _library;
    private readonly Dictionary<uint, (Shape3D Shape, Transform3D Offset)[]> _objects = new();
    private readonly Dictionary<CellStruct, Shape3D?> _cells = new(ReferenceEqualityComparer.Instance);

    public CollisionCache(DatCollection dats) => _library = new CollisionLibrary(dats.Portal);

    public CollisionLibrary Library => _library;

    /// <summary>Shapes created so far (each shared by every placement of its model).</summary>
    public int ShapeCount => _objects.Values.Sum(s => s.Length) + _cells.Count;

    /// <summary>A new static body on the world layer, for <see cref="AddObject"/> to fill.</summary>
    public static StaticBody3D NewBody(string name, uint layer = WorldLayer | OutdoorLayer) => new() { Name = name, CollisionLayer = layer, CollisionMask = 0 };

    /// <summary>The same for rooms (<see cref="AddCell"/>).</summary>
    public static StaticBody3D NewRoomBody(string name) => NewBody(name, WorldLayer);

    /// <summary>
    /// A body cylinder on <see cref="ObstacleLayer"/>: <paramref name="height"/> tall, standing on the
    /// body's origin (a creature's feet). The shape is named "Body"; <see cref="CollisionMover"/> reads it back.
    /// </summary>
    public static StaticBody3D NewObstacleBody(float radius, float height, out CollisionShape3D shape)
    {
        var body = new StaticBody3D { Name = "Collision", CollisionLayer = ObstacleLayer, CollisionMask = 0 };
        shape = new CollisionShape3D
        {
            Name = "Body",
            Shape = new CylinderShape3D { Radius = radius, Height = height },
            Position = new Vector3(0, height / 2, 0),
        };
        body.AddChild(shape);
        return body;
    }

    /// <summary>
    /// Adds a model's collision shapes to <paramref name="body"/> at <paramref name="placement"/>
    /// (body-local, Godot axes) scaled uniformly by <paramref name="scale"/>. Returns the shapes added.
    /// </summary>
    public int AddObject(StaticBody3D body, uint modelId, Transform3D placement, float scale = 1f)
    {
        var shapes = ShapesFor(modelId);
        if (shapes.Length == 0) return 0;
        var scaled = placement.ScaledLocal(Vector3.One * scale);
        foreach (var (shape, offset) in shapes)
            body.AddChild(new CollisionShape3D { Shape = shape, Transform = scaled * offset });
        return shapes.Length;
    }

    /// <summary>Adds an indoor cell's walls and floors to <paramref name="body"/> at the cell's placement.</summary>
    public bool AddCell(StaticBody3D body, CellStruct structure, Transform3D placement, string name)
    {
        if (!_cells.TryGetValue(structure, out var shape))
            _cells[structure] = shape = CollisionBuilder.FromCellStruct(structure) is { } mesh ? Concave(mesh) : null;
        if (shape is null) return false;
        body.AddChild(new CollisionShape3D { Shape = shape, Transform = placement, Name = name });
        return true;
    }

    /// <summary>A two-sided concave shape from an AC triangle soup (winding reversed for Godot).</summary>
    public static ConcavePolygonShape3D Concave(CollisionMesh mesh)
    {
        var faces = new Vector3[mesh.Vertices.Length];
        for (int i = 0; i + 2 < faces.Length; i += 3)
        {
            faces[i] = ToGodot(mesh.Vertices[i + 2]);
            faces[i + 1] = ToGodot(mesh.Vertices[i + 1]);
            faces[i + 2] = ToGodot(mesh.Vertices[i]);
        }
        // AC tests polygons one-sided, but two-sided is more forgiving of thin walls and odd windings.
        return new ConcavePolygonShape3D { Data = faces, BackfaceCollision = true };
    }

    private (Shape3D, Transform3D)[] ShapesFor(uint modelId)
    {
        if (_objects.TryGetValue(modelId, out var cached)) return cached;
        var collision = _library.Get(modelId);
        var shapes = new List<(Shape3D, Transform3D)>();
        if (collision.Mesh is { } mesh) shapes.Add((Concave(mesh), Transform3D.Identity));
        foreach (var c in collision.Cylinders)
        {
            // AC cylinders stand on their base point; Godot's are centred.
            var centre = ToGodot(c.Base) + new Vector3(0, c.Height / 2, 0);
            shapes.Add((new CylinderShape3D { Radius = c.Radius, Height = c.Height }, new Transform3D(Basis.Identity, centre)));
        }
        foreach (var s in collision.Spheres)
            shapes.Add((new SphereShape3D { Radius = s.Radius }, new Transform3D(Basis.Identity, ToGodot(s.Centre))));
        return _objects[modelId] = shapes.ToArray();
    }

    private static Vector3 ToGodot(SysVector3 v) => new(v.X, v.Z, -v.Y);
}
