using System.Numerics;

namespace AcClient.Core.Dat.Models;

/// <summary>Triangles of one GfxObj that share a surface.</summary>
public sealed class ModelSubmesh
{
    /// <summary>Surface file id (0x08xxxxxx), or 0 if the polygon's surface index was out of range.</summary>
    public uint SurfaceId { get; init; }
    public List<Vector3> Positions { get; } = new();
    public List<Vector3> Normals { get; } = new();
    public List<Vector2> UVs { get; } = new();
    /// <summary>Triangle list, three indices per triangle into the vertex lists above.</summary>
    public List<int> Indices { get; } = new();

    public int TriangleCount => Indices.Count / 3;
}

/// <summary>
/// A renderer-friendly triangle mesh of a GfxObj, one submesh per surface.
/// <para>Coordinates are AC's, unchanged: right-handed, x east, y north, z up, in meters.</para>
/// <para>Winding: front faces are counter-clockwise when viewed from the side their normal points to
/// (i.e. cross(b - a, c - a) points along the normal). Back faces of double-sided polygons are
/// emitted as separate triangles with reversed winding and negated normals.</para>
/// <para>UVs are as stored (u right, v down, Direct3D style); flip v for a v-up convention.</para>
/// </summary>
public sealed class ModelMesh
{
    public uint GfxObjId { get; init; }
    public IReadOnlyList<ModelSubmesh> Submeshes { get; init; } = [];
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }

    public int TriangleCount => Submeshes.Sum(s => s.TriangleCount);
    public int VertexCount => Submeshes.Sum(s => s.Positions.Count);

    /// <summary>
    /// Fan-triangulates every drawing polygon of <paramref name="gfx"/>. Polygons whose
    /// vertex ids are missing from the vertex array are skipped.
    /// </summary>
    public static ModelMesh Build(GfxObj gfx, bool insides = false) => Build(gfx.Id, gfx.Surfaces, gfx.Vertices, gfx.Polygons.Values, insides);

    /// <summary>
    /// Fan-triangulates <paramref name="polygons"/> against a vertex array, resolving each
    /// polygon's surface index through <paramref name="surfaces"/> (used for GfxObjs and for
    /// indoor cell structures). Polygons whose vertex ids are missing are skipped.
    /// <para><paramref name="insides"/> also draws the backs the dats leave out (one-sided polygons), so
    /// that a hollow thing is not see-through from its open side; the retail client does not do this.
    /// A back that lies on another polygon stays out: the two would flicker.</para>
    /// </summary>
    public static ModelMesh Build(uint id, IReadOnlyList<uint> surfaces, IReadOnlyDictionary<ushort, ModelVertex> vertices, IEnumerable<Polygon> polygons, bool insides = false)
    {
        var backed = insides ? Backed(vertices, polygons) : null;
        var builders = new Dictionary<uint, Builder>();
        Builder For(short surfaceIndex)
        {
            uint surface = surfaceIndex >= 0 && surfaceIndex < surfaces.Count ? surfaces[surfaceIndex] : 0;
            if (!builders.TryGetValue(surface, out var b)) builders[surface] = b = new Builder(surface);
            return b;
        }

        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var poly in polygons)
        {
            int n = poly.VertexIds.Length;
            if (n < 3 || !poly.VertexIds.All(v => vertices.ContainsKey((ushort)v))) continue;
            foreach (var v in poly.VertexIds)
            {
                var p = vertices[(ushort)v].Position;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            // NoPos: the front face is not drawn (one-sided from behind, or an invisible blocker).
            if ((poly.Stippling & StipplingType.NoPos) == 0)
                For(poly.PosSurface).AddFace(vertices, poly.VertexIds, poly.PosUVIndices, back: false);
            if (poly.HasNegativeSide)
                For(poly.NegSurface).AddFace(vertices, poly.VertexIds, poly.NegUVIndices, back: true);
            else if (backed is not null && (poly.Stippling & StipplingType.NoPos) == 0 && !backed.Contains(Outline(vertices, poly)))
                For(poly.PosSurface).AddFace(vertices, poly.VertexIds, poly.PosUVIndices, back: true);
        }

        if (min.X > max.X) min = max = Vector3.Zero;
        return new ModelMesh
        {
            GfxObjId = id,
            Submeshes = builders.Values.Select(b => b.Submesh).Where(s => s.Indices.Count > 0).ToList(),
            BoundsMin = min,
            BoundsMax = max,
        };
    }

    /// <summary>The outlines more than one polygon has: a sheet made of a front and a back polygon.</summary>
    private static HashSet<string> Backed(IReadOnlyDictionary<ushort, ModelVertex> vertices, IEnumerable<Polygon> polygons) =>
        polygons.Where(p => p.VertexIds.All(v => vertices.ContainsKey((ushort)v)))
            .GroupBy(p => Outline(vertices, p)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

    /// <summary>A polygon's corners (to a tenth of a millimeter) whatever their order, the same for a polygon lying on it.</summary>
    private static string Outline(IReadOnlyDictionary<ushort, ModelVertex> vertices, Polygon polygon) =>
        string.Join(';', polygon.VertexIds.Select(v => vertices[(ushort)v].Position)
            .Select(p => (X: (int)MathF.Round(p.X * 10000), Y: (int)MathF.Round(p.Y * 10000), Z: (int)MathF.Round(p.Z * 10000))).Order());

    /// <summary>Accumulates one submesh, sharing vertices that have the same (vertex, uv, side).</summary>
    private sealed class Builder(uint surface)
    {
        private readonly Dictionary<(short vertex, int uv, bool back), int> _shared = new();
        public ModelSubmesh Submesh { get; } = new() { SurfaceId = surface };

        public void AddFace(IReadOnlyDictionary<ushort, ModelVertex> vertices, short[] ids, byte[] uvIndices, bool back)
        {
            Span<int> corner = ids.Length <= 64 ? stackalloc int[ids.Length] : new int[ids.Length];
            for (int i = 0; i < ids.Length; i++)
                corner[i] = Corner(vertices[(ushort)ids[i]], ids[i], i < uvIndices.Length ? uvIndices[i] : -1, back);

            // Stored order is counter-clockwise about the front normal; fan from the first point.
            for (int i = 1; i + 1 < ids.Length; i++)
            {
                if (back) Submesh.Indices.AddRange([corner[0], corner[i + 1], corner[i]]);
                else Submesh.Indices.AddRange([corner[0], corner[i], corner[i + 1]]);
            }
        }

        private int Corner(ModelVertex v, short id, int uv, bool back)
        {
            if (_shared.TryGetValue((id, uv, back), out int index)) return index;
            index = Submesh.Positions.Count;
            Submesh.Positions.Add(v.Position);
            Submesh.Normals.Add(back ? -v.Normal : v.Normal);
            Submesh.UVs.Add(uv >= 0 && uv < v.UVs.Length ? v.UVs[uv] : Vector2.Zero);
            _shared[(id, uv, back)] = index;
            return index;
        }
    }
}
