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
    private readonly Dictionary<(uint Id, bool Insides), ArrayMesh?> _meshes = new();
    private readonly Lazy<IReadOnlySet<uint>> _looseWear;
    private readonly Dictionary<uint, Material> _materials = new();
    private readonly Dictionary<(uint Id, bool Insides), PartMesh?> _parts = new();
    private Func<uint, Material>? _surfaceMaterial;

    public ModelCache(DatCollection dats)
    {
        _library = new ModelLibrary(dats.Portal);
        Animations = new AnimationLibrary(dats.Portal);
        _looseWear = new(() => AcClient.Core.Dat.CharGen.LooseWear.Models(dats.Portal, _library));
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
    /// <remarks><paramref name="insides"/>: with the insides the dats leave out (<see cref="ModelLibrary.GetFilledGfxObj"/>).</remarks>
    public PartMesh? GetPart(uint gfxObjId, bool insides = false)
    {
        if (gfxObjId == 0) return null;
        if (!_parts.TryGetValue((gfxObjId, insides), out var part))
            _parts[(gfxObjId, insides)] = part = BuildPart(gfxObjId, insides);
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
    public ArrayMesh? Get(uint setupOrGfxObjId) => Get(setupOrGfxObjId, false);

    /// <summary>The same for a thing a room is furnished with: armor and clothes (a helm on a shop table) have their insides drawn, as loose ones do.</summary>
    public ArrayMesh? GetFurnishing(uint setupOrGfxObjId) => Get(setupOrGfxObjId, _looseWear.Value.Contains(setupOrGfxObjId));

    private ArrayMesh? Get(uint id, bool insides)
    {
        if (id == 0) return null;
        if (!_meshes.TryGetValue((id, insides), out var mesh))
            _meshes[(id, insides)] = mesh = Build(id, insides);
        return mesh;
    }

    private ArrayMesh? Build(uint id, bool insides)
    {
        _meshesMade[(id, insides)] = true;
        if (!_readyMeshes.TryRemove((id, insides), out var surfaces)) surfaces = MeshSurface.Bake(_library.GetSetupParts(id, insides));
        var mesh = new ArrayMesh();
        foreach (var surface in surfaces) surface.AddTo(mesh, MaterialFor(surface.SurfaceId));
        return mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    private PartMesh? BuildPart(uint gfxObjId, bool insides)
    {
        _partsMade[(gfxObjId, insides)] = true;
        if (!_readyParts.TryRemove((gfxObjId, insides), out var surfaces))
        {
            if (PartModel(gfxObjId, insides) is not { } model) return null;
            surfaces = MeshSurface.Of(model);
        }
        var mesh = new ArrayMesh();
        var ids = new List<uint>();
        foreach (var surface in surfaces)
            if (surface.AddTo(mesh, MaterialFor(surface.SurfaceId))) ids.Add(surface.SurfaceId);
        return ids.Count > 0 ? new PartMesh(mesh, ids.ToArray()) : null;
    }

    // Triangles worked out ahead of time, off the main thread; dropped once the mesh is made from them.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Id, bool Insides), MeshSurface[]> _readyMeshes = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Id, bool Insides), MeshSurface[]> _readyParts = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Id, bool Insides), bool> _meshesMade = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Id, bool Insides), bool> _partsMade = new();

    private ModelMesh? PartModel(uint gfxObjId, bool insides) => insides ? _library.GetFilledGfxObj(gfxObjId) : _library.GetGfxObj(gfxObjId);

    /// <summary>Works out the triangles <see cref="Get"/> will want. Any thread.</summary>
    public void Prepare(uint setupOrGfxObjId) => Prepare(setupOrGfxObjId, false);

    /// <summary>Works out the triangles <see cref="GetFurnishing"/> will want. Any thread.</summary>
    public void PrepareFurnishing(uint setupOrGfxObjId) => Prepare(setupOrGfxObjId, _looseWear.Value.Contains(setupOrGfxObjId));

    private void Prepare(uint id, bool insides)
    {
        var key = (id, insides);
        if (id == 0 || _meshesMade.ContainsKey(key) || _readyMeshes.ContainsKey(key)) return;
        _readyMeshes[key] = MeshSurface.Bake(_library.GetSetupParts(id, insides));
        if (_meshesMade.ContainsKey(key)) _readyMeshes.TryRemove(key, out _); // made meanwhile
    }

    /// <summary>Works out the triangles <see cref="GetPart"/> will want. Any thread.</summary>
    public void PreparePart(uint gfxObjId, bool insides = false)
    {
        var key = (gfxObjId, insides);
        if (_partsMade.ContainsKey(key) || _readyParts.ContainsKey(key) || PartModel(gfxObjId, insides) is not { } model) return;
        _readyParts[key] = MeshSurface.Of(model);
        if (_partsMade.ContainsKey(key)) _readyParts.TryRemove(key, out _);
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
