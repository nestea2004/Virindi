using AcClient.Core.Dat;
using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.World.Appearance;
using Godot;
using SysVector3 = System.Numerics.Vector3;
using AnimationLibrary = AcClient.Core.Dat.Animation.AnimationLibrary;

namespace Virindi.World;

/// <summary>
/// Turns AC models (Setup 0x02… or bare GfxObj 0x01… ids) into Godot meshes, once per id.
/// Every part is baked into one <see cref="ArrayMesh"/> with a surface per AC surface id,
/// already converted to Godot axes, so an object needs just one MeshInstance3D.
/// Objects that animate or change clothes use <see cref="GetPart"/> instead: one mesh per GfxObj,
/// placed and posed per part, with materials chosen per object by <see cref="MaterialFor(uint, int, ResolvedAppearance?)"/>.
/// </summary>

public sealed class ModelCache
{
    private readonly ModelLibrary _library;
    private readonly Dictionary<uint, ArrayMesh?> _meshes = new();
    private readonly Dictionary<uint, Material> _materials = new();
    private readonly Dictionary<uint, PartMesh?> _parts = new();
    private Func<uint, Material>? _surfaceMaterial;

    public ModelCache(DatCollection dats)
    {
        _library = new ModelLibrary(dats.Portal);
        Animations = new AnimationLibrary(dats.Portal);
    }

    /// <summary>Parsed Setups and GfxObjs.</summary>
    public ModelLibrary Library => _library;

    /// <summary>Animations and motion tables.</summary>
    public AnimationLibrary Animations { get; }

    /// <summary>Decodes re-coloured and re-textured surfaces for <see cref="MaterialFor(uint, int, ResolvedAppearance?)"/>; picked up from <see cref="SurfaceMaterial"/> when that is <see cref="TextureCache.Surface(uint)"/>.</summary>
    public TextureCache? Textures { get; set; }

    /// <summary>
    /// Supplies the material for an AC surface id. Until textures are decoded every surface gets
    /// a muted colour derived from its id, so different parts of a model are told apart.
    /// </summary>
    public Func<uint, Material>? SurfaceMaterial
    {
        get => _surfaceMaterial;
        set
        {
            _surfaceMaterial = value;
            if (value?.Target is TextureCache textures) Textures ??= textures;
        }
    }

    /// <summary>One GfxObj (0x01…) as a mesh in its own space, or null when missing or unreadable.</summary>
    public PartMesh? GetPart(uint gfxObjId)
    {
        if (gfxObjId == 0) return null;
        if (!_parts.TryGetValue(gfxObjId, out var part))
            _parts[gfxObjId] = part = BuildPart(gfxObjId);
        return part;
    }

    /// <summary>
    /// The material for surface <paramref name="surfaceId"/> on part <paramref name="part"/> of an
    /// object dressed as <paramref name="appearance"/>: re-textured and re-coloured when the
    /// appearance says so, otherwise the shared plain material. Cached and shared.
    /// </summary>
    public Material MaterialFor(uint surfaceId, int part, ResolvedAppearance? appearance)
    {
        if (appearance is null || Textures is null) return MaterialFor(surfaceId);
        uint original = Textures.SurfaceTextureId(surfaceId);
        uint replacement = original == 0 ? 0 : appearance.TextureOverride(part, original);
        if (replacement == 0 && appearance.Palette is null) return MaterialFor(surfaceId);
        return Textures.Surface(surfaceId, replacement, appearance.Palette);
    }

    /// <summary>Decodes the picture <see cref="MaterialFor(uint, int, ResolvedAppearance?)"/> will want for the same arguments. Any thread.</summary>
    public void Read(uint surfaceId, int part, ResolvedAppearance? appearance)
    {
        if (Textures is null) return;
        uint original = appearance is null ? 0 : Textures.SurfaceTextureId(surfaceId);
        uint replacement = original == 0 ? 0 : appearance!.TextureOverride(part, original);
        Textures.Library.GetSurface(surfaceId, replacement, appearance?.Palette);
    }

    /// <summary>The model for an id, or null when it is missing or could not be read.</summary>
    public ArrayMesh? Get(uint setupOrGfxObjId)
    {
        if (setupOrGfxObjId == 0) return null;
        if (!_meshes.TryGetValue(setupOrGfxObjId, out var mesh))
            _meshes[setupOrGfxObjId] = mesh = Build(setupOrGfxObjId);
        return mesh;
    }

    private ArrayMesh? Build(uint id)
    {
        var parts = _library.GetSetupParts(id);
        if (parts.Count == 0) return null;

        // Gather every part's triangles per surface, transformed into the object's space.
        var bySurface = new Dictionary<uint, SurfaceTool>();
        foreach (var (model, transform) in parts)
        foreach (var sub in model.Submeshes)
        {
            if (!bySurface.TryGetValue(sub.SurfaceId, out var st))
            {
                st = new SurfaceTool();
                st.Begin(Mesh.PrimitiveType.Triangles);
                bySurface[sub.SurfaceId] = st;
            }

            // AC front faces are counter-clockwise; Godot's are clockwise, so emit c, b, a.
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
            {
                for (int k = 2; k >= 0; k--)
                {
                    int v = sub.Indices[i + k];
                    var normal = SysVector3.TransformNormal(sub.Normals[v], transform);
                    // A few dat polygons carry a zero normal; give those an upward one.
                    normal = normal.LengthSquared() > 1e-12f ? SysVector3.Normalize(normal) : SysVector3.UnitZ;
                    var position = SysVector3.Transform(sub.Positions[v], transform);
                    st.SetNormal(ToGodot(normal));
                    st.SetUV(new Vector2(sub.UVs[v].X, sub.UVs[v].Y));
                    st.AddVertex(ToGodot(position));
                }
            }
        }

        var mesh = new ArrayMesh();
        foreach (var (surfaceId, st) in bySurface)
        {
            st.SetMaterial(MaterialFor(surfaceId));
            st.Commit(mesh);
        }
        return mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    private PartMesh? BuildPart(uint gfxObjId)
    {
        if (_library.GetGfxObj(gfxObjId) is not { } model) return null;
        var mesh = new ArrayMesh();
        var surfaces = new List<uint>();
        foreach (var sub in model.Submeshes)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
            {
                for (int k = 2; k >= 0; k--) // reversed winding, as in Build
                {
                    int v = sub.Indices[i + k];
                    var normal = sub.Normals[v].LengthSquared() > 1e-12f ? SysVector3.Normalize(sub.Normals[v]) : SysVector3.UnitZ;
                    st.SetNormal(ToGodot(normal));
                    st.SetUV(new Vector2(sub.UVs[v].X, sub.UVs[v].Y));
                    st.AddVertex(ToGodot(sub.Positions[v]));
                }
            }
            st.SetMaterial(MaterialFor(sub.SurfaceId));
            st.Commit(mesh);
            surfaces.Add(sub.SurfaceId);
        }
        return mesh.GetSurfaceCount() > 0 ? new PartMesh(mesh, surfaces.ToArray()) : null;
    }

    /// <summary>AC object space (x east, y north, z up) to Godot (y up, -z north).</summary>
    public static Vector3 ToGodot(SysVector3 v) => new(v.X, v.Z, -v.Y);

    /// <summary>The plain (unchanged) material of an AC surface.</summary>
    public Material MaterialFor(uint surfaceId)
    {
        if (SurfaceMaterial is { } provider) return provider(surfaceId);
        if (!_materials.TryGetValue(surfaceId, out var material))
        {
            float hue = (surfaceId * 2654435761u % 360) / 360f;
            var plain = TextureCache.Lit();
            plain.AlbedoColor = Color.FromHsv(hue, 0.25f, 0.75f);
            _materials[surfaceId] = material = plain;
        }
        return material;
    }
}

/// <summary>A GfxObj as a Godot mesh in its own space, with the AC surface behind each mesh surface.</summary>
public sealed record PartMesh(ArrayMesh Mesh, uint[] SurfaceIds);
