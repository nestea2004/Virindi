using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using Godot;
using SysMatrix = System.Numerics.Matrix4x4;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>
/// One surface of a mesh as plain arrays in Godot axes, three corners per triangle. Making these is most
/// of the work of building a mesh and touches nothing of Godot's, so it can be done on any thread; handing
/// them over (<see cref="AddTo"/>) is one call, where a SurfaceTool takes three for every corner.
/// </summary>
public sealed class MeshSurface
{
    private readonly List<Vector3> _positions = new(), _normals = new();
    private readonly List<Vector2> _uvs = new();

    public MeshSurface(uint surfaceId) => SurfaceId = surfaceId;

    /// <summary>The AC surface (0x08…) that says how it looks.</summary>
    public uint SurfaceId { get; }

    /// <summary>Adds a submesh, moved by <paramref name="transform"/>. <paramref name="faces"/>: flat faces are lit flat (rooms; see <see cref="CellNormals"/>).</summary>
    public void Add(ModelSubmesh sub, SysMatrix? transform = null, bool faces = false)
    {
        int more = _positions.Count + sub.Indices.Count;
        _positions.EnsureCapacity(more);
        _normals.EnsureCapacity(more);
        _uvs.EnsureCapacity(more);
        // AC front faces are counter-clockwise; Godot's are clockwise, so emit c, b, a.
        for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
        {
            var face = SysVector3.Zero;
            bool flat = faces && CellNormals.UseFaceNormal(sub, i, out face);
            for (int k = 2; k >= 0; k--)
            {
                int v = sub.Indices[i + k];
                var position = sub.Positions[v];
                var normal = flat ? face : sub.Normals[v];
                if (transform is { } t)
                {
                    position = SysVector3.Transform(position, t);
                    normal = SysVector3.TransformNormal(normal, t);
                }
                // A few dat polygons carry a zero normal; give those an upward one.
                normal = normal.LengthSquared() > 1e-12f ? SysVector3.Normalize(normal) : SysVector3.UnitZ;
                _positions.Add(ModelCache.ToGodot(position));
                _normals.Add(ModelCache.ToGodot(normal));
                _uvs.Add(new Vector2(sub.UVs[v].X, sub.UVs[v].Y));
            }
        }
    }

    /// <summary>Every part's triangles gathered per surface, in the object's space.</summary>
    public static MeshSurface[] Bake(IEnumerable<(ModelMesh Mesh, SysMatrix Transform)> parts)
    {
        var bySurface = new Dictionary<uint, MeshSurface>();
        foreach (var (model, transform) in parts)
        foreach (var sub in model.Submeshes)
        {
            if (!bySurface.TryGetValue(sub.SurfaceId, out var surface)) bySurface[sub.SurfaceId] = surface = new MeshSurface(sub.SurfaceId);
            surface.Add(sub, transform);
        }
        return bySurface.Values.ToArray();
    }

    /// <summary>A model's submeshes, each a surface of its own, in the model's space.</summary>
    public static MeshSurface[] Of(ModelMesh model, bool faces = false) => model.Submeshes.Select(sub =>
    {
        var surface = new MeshSurface(sub.SurfaceId);
        surface.Add(sub, faces: faces);
        return surface;
    }).ToArray();

    /// <summary>Adds it to a mesh. False when there is nothing to draw. Main thread.</summary>
    public bool AddTo(ArrayMesh mesh, Material material)
    {
        if (_positions.Count == 0) return false;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _positions.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = _uvs.ToArray();
        int at = mesh.GetSurfaceCount();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        if (mesh.GetSurfaceCount() == at) return false;
        mesh.SurfaceSetMaterial(at, material);
        return true;
    }
}
