using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;
using Godot;

namespace Virindi.World;

/// <summary>A whole furnished room in one opaque surface beyond 65 m. Keep the actual
/// openings, floors and walls even if a door has not yet arrived from the server. Furniture is
/// cut down to rough shapes, and what would be a few pixels is left out.</summary>
internal sealed class InteriorLod(ModelCache models, TextureLibrary textures, Func<uint, Material> materialOf)
{
    private readonly Dictionary<uint, Color> _colours = new();
    // CellBuilder builds rooms serially on the main thread. Reuse staging space across blocks.
    private readonly List<Vector3> _vertices = new(), _normals = new();
    private readonly List<Color> _vertexColours = new();
    private Vector3[] _points = [];
    private readonly HashSet<(Vector3, Vector3, Vector3)> _drawn = new();
    private float _step;
    private const float Tiny = 0.25f; // m: about 3 pixels at the distance this takes over
    private readonly StandardMaterial3D _paint = new()
    {
        VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
        SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
    };

    public MeshInstance3D? Build(EnvCell cell, ModelMesh shell)
    {
        if (shell.TriangleCount == 0 || shell.Submeshes.Count + cell.StaticObjects.Count < 2) return null;
        var vertices = _vertices;
        var normals = _normals;
        var colours = _vertexColours;
        vertices.Clear();
        normals.Clear();
        colours.Clear();
        var frame = CellBuilder.PlacementOf(cell.Frame);
        var panes = new List<MeshSurface>();
        foreach (var sub in shell.Submeshes)
        {
            // Windows and cutouts keep their own look; one flat colour would close them.
            if (textures.GetSurfaceInfo(sub.SurfaceId) is not { IsClipMap: false, IsTranslucent: false, UsesAlpha: false })
            {
                var pane = new MeshSurface(sub.SurfaceId);
                pane.Add(sub, System.Numerics.Matrix4x4.CreateFromQuaternion(cell.Frame.Orientation)
                    * System.Numerics.Matrix4x4.CreateTranslation(cell.Frame.Origin), faces: true);
                panes.Add(pane);
                continue;
            }
            Append(sub, frame, false);
        }
        foreach (var item in cell.StaticObjects)
        {
            var placement = CellBuilder.PlacementOf(item.Frame);
            var parts = models.Library.GetSetupParts(item.ModelId);
            Vector3 low = Vector3.Inf, high = -Vector3.Inf;
            foreach (var (part, transform) in parts)
            foreach (var sub in part.Submeshes)
            foreach (var v in sub.Positions)
            {
                var at = ModelCache.ToGodot(System.Numerics.Vector3.Transform(v, transform));
                low = low.Min(at);
                high = high.Max(at);
            }
            float size = low.X <= high.X ? (high - low)[(int)(high - low).MaxAxisIndex()] : 0;
            if (size < Tiny) continue;
            _drawn.Clear();
            _step = Math.Clamp(size / 6, 0.2f, 0.5f);
            foreach (var (part, transform) in parts)
            foreach (var sub in part.Submeshes)
                Append(sub, placement, true, transform);
        }

        if (vertices.Count == 0) return null;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, _paint);
        foreach (var pane in panes) pane.AddTo(mesh, materialOf(pane.SurfaceId));
        // The high-detail children use this as their visibility parent. A single range
        // decision switches both sides together, with hysteresis to avoid flicker.
        return new MeshInstance3D
        {
            Name = $"Distant {cell.Id & 0xffff:X4}", Mesh = mesh, Layers = 1 | DungeonLight.RoomLayer,
            VisibilityRangeBegin = 65 + mesh.GetAabb().Size.Length() * 0.5f, VisibilityRangeBeginMargin = 4,
        };

        void Append(ModelSubmesh sub, Transform3D local, bool simplify, System.Numerics.Matrix4x4 part = default)
        {
            Color colour = Average(sub.SurfaceId);
            // Transform each shared vertex once, rather than once for every incident triangle.
            if (_points.Length < sub.Positions.Count) _points = new Vector3[sub.Positions.Count];
            for (int i = 0; i < sub.Positions.Count; i++)
            {
                var v = sub.Positions[i];
                // Preserve the shell and openings exactly. Only snap furniture in object space.
                _points[i] = local * (simplify
                    ? ModelCache.ToGodot(System.Numerics.Vector3.Transform(v, part)).Snapped(Vector3.One * _step)
                    : ModelCache.ToGodot(v));
            }
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
            {
                var a = _points[sub.Indices[i]];
                var b = _points[sub.Indices[i + 1]];
                var c = _points[sub.Indices[i + 2]];
                var normal = (b - a).Cross(c - a);
                if (normal.LengthSquared() < 1e-14f) continue;
                if (simplify && !_drawn.Add((a, b, c))) continue; // snapped onto one already there
                normal = normal.Normalized();
                vertices.Add(c); vertices.Add(b); vertices.Add(a);
                for (int k = 0; k < 3; k++) { normals.Add(normal); colours.Add(colour); }
            }
        }
    }

    private Color Average(uint id)
    {
        if (_colours.TryGetValue(id, out var cached)) return cached;
        if (textures.GetSurface(id) is not { } img) return Colors.Gray;
        var sum = Vector3.Zero;
        int count = 0;
        for (int i = 0; i + 3 < img.Pixels.Length; i += 4 * Math.Max(1, img.Pixels.Length / 256))
        {
            if (img.Pixels[i + 3] < 128) continue;
            sum += new Vector3(img.Pixels[i], img.Pixels[i + 1], img.Pixels[i + 2]);
            count++;
        }
        sum /= 255f * Math.Max(1, count);
        return _colours[id] = new Color(sum.X, sum.Y, sum.Z);
    }
}
