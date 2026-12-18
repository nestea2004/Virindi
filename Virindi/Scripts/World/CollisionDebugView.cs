using Godot;

namespace Virindi.World;

/// <summary>
/// Development aid: draws every collision shape under a node as coloured lines (Shape3D debug
/// meshes), so walls, floors and tree trunks can be checked against what is rendered.
/// </summary>
public static class CollisionDebugView
{
    private const string MarkerName = "CollisionDebug";
    private static readonly StandardMaterial3D Material = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        AlbedoColor = new Color(0.2f, 1f, 0.4f),
    };
    private static readonly Dictionary<Shape3D, ArrayMesh> Meshes = new();

    /// <summary>Adds line meshes to shapes that have none yet; returns how many were added.</summary>
    public static int Show(Node root)
    {
        int added = 0;
        foreach (var shape in Shapes(root))
        {
            if (shape.Shape is null || shape.GetNodeOrNull(MarkerName) is not null) continue;
            shape.AddChild(new MeshInstance3D
            {
                Name = MarkerName,
                Mesh = Meshes.TryGetValue(shape.Shape, out var m) ? m : Meshes[shape.Shape] = LinesOnly(shape.Shape.GetDebugMesh()),
                MaterialOverride = Material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            added++;
        }
        return added;
    }

    /// <summary>The wireframe part of a shape's debug mesh (Godot also adds a solid fill), shared per shape.</summary>
    private static ArrayMesh LinesOnly(ArrayMesh debug)
    {
        var lines = new ArrayMesh();
        for (int i = 0; i < debug.GetSurfaceCount(); i++)
            if (debug.SurfaceGetPrimitiveType(i) == Mesh.PrimitiveType.Lines)
                lines.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, debug.SurfaceGetArrays(i));
        return lines;
    }

    /// <summary>Removes every line mesh <see cref="Show"/> added.</summary>
    public static void Hide(Node root)
    {
        foreach (var shape in Shapes(root))
            if (shape.GetNodeOrNull(MarkerName) is { } marker) marker.QueueFree();
    }

    private static IEnumerable<CollisionShape3D> Shapes(Node root)
    {
        foreach (var node in root.FindChildren("*", nameof(CollisionShape3D), owned: false))
            if (node is CollisionShape3D shape) yield return shape;
    }
}
