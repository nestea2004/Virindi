using AcClient.Core.Dat.Sky;
using AcClient.Core.Dat.Textures;
using Godot;

namespace Virindi.World;

/// <summary>
/// The sky objects of one day group as MeshInstance3Ds under a parent node, each with its own
/// copies of its materials so it can be faded, dimmed and texture-scrolled on its own.
/// Objects are drawn in list order (sky box first), unshaded and untouched by fog.
/// </summary>
public sealed class SkyPieces
{
    private readonly ModelCache _models;
    private readonly Node3D _parent;
    private readonly bool _inWorld;
    private readonly Func<uint, SurfaceInfo?> _surfaceInfo;
    private readonly Dictionary<int, Piece> _pieces = new();

    /// <param name="surfaceInfo">Looks up an AC surface's flags (additive blending).</param>
    /// <param name="inWorld">Drawn in the main world (depth-tested against it) rather than in the sky world.</param>
    public SkyPieces(ModelCache models, Func<uint, SurfaceInfo?> surfaceInfo, Node3D parent, bool inWorld)
    {
        _models = models;
        _surfaceInfo = surfaceInfo;
        _parent = parent;
        _inWorld = inWorld;
    }

    /// <summary>
    /// Makes pieces for the group's objects: the weather that falls around the player
    /// (<paramref name="foreground"/>, Properties bit 4) or everything else. Particle-emitter
    /// objects are skipped (no particles yet).
    /// </summary>
    public void Build(DayGroup group, bool foreground)
    {
        foreach (var piece in _pieces.Values) piece.Instance.QueueFree();
        _pieces.Clear();
        for (int i = 0; i < group.SkyObjects.Count; i++)
        {
            var o = group.SkyObjects[i];
            if (((o.Properties & 4) != 0) != foreground || o.ParticleEmitterId != 0) continue;
            if (CreatePiece(i, o, o.GfxObjId) is { } piece) _pieces[i] = piece;
        }
    }

    /// <summary>Places, fades and scrolls every piece for <paramref name="state"/>; pieces not in it are hidden.</summary>
    public void Update(SkyState state, double seconds)
    {
        foreach (var piece in _pieces.Values) piece.Shown = false;
        foreach (var o in state.Objects)
        {
            if (!_pieces.TryGetValue(o.Index, out var piece)) continue;
            if (piece.GfxObjId != o.GfxObjId)
            {
                piece.Instance.QueueFree();
                if (CreatePiece(o.Index, o.Desc, o.GfxObjId) is not { } swapped) { _pieces.Remove(o.Index); continue; }
                _pieces[o.Index] = piece = swapped;
            }
            if (o.Opacity < 0.004f) continue;

            piece.Shown = true;
            // AC axes: the arc turns about the south axis (east horizon -> overhead -> west),
            // the heading about the vertical; in Godot those are +Z and +Y.
            piece.Instance.Basis = new Basis(Vector3.Back, Mathf.DegToRad(o.Angle)) * new Basis(Vector3.Up, Mathf.DegToRad(o.Heading));
            var scroll = new Vector3((float)(o.Desc.TexVelocityX * seconds % 1.0), (float)(o.Desc.TexVelocityY * seconds % 1.0), 0);
            foreach (var (material, baseColor) in piece.Materials)
            {
                material.AlbedoColor = new Color(baseColor.R * o.Brightness, baseColor.G * o.Brightness, baseColor.B * o.Brightness, baseColor.A * o.Opacity);
                material.Uv1Offset = scroll;
            }
        }
        foreach (var piece in _pieces.Values) piece.Instance.Visible = piece.Shown;
    }

    private Piece? CreatePiece(int index, SkyObjectDesc desc, uint gfxObjId)
    {
        // One GfxObj: its mesh surfaces line up with its AC surfaces and submeshes.
        var part = _models.GetPart(gfxObjId);
        var mesh = part?.Mesh ?? _models.Get(gfxObjId);
        if (mesh is null) return null;
        var submeshes = part is null ? null : _models.Library.GetGfxObj(gfxObjId)?.Submeshes;

        var instance = new MeshInstance3D
        {
            Name = $"SkyObject{index}",
            Mesh = mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        bool scrolls = desc.TexVelocityX != 0 || desc.TexVelocityY != 0;
        var materials = new List<(StandardMaterial3D, Color)>();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var material = mesh.SurfaceGetMaterial(s) is StandardMaterial3D shared
                ? (StandardMaterial3D)shared.Duplicate()
                : new StandardMaterial3D();
            var info = part is not null && s < part.SurfaceIds.Length ? _surfaceInfo(part.SurfaceIds[s]) : null;
            material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            material.EmissionEnabled = false; // the sky has its own brightness
            material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha; // fades; clip maps become soft
            // The sun and moon glows add light: their black backgrounds must vanish.
            if (info?.IsAdditive == true) material.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
            material.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
            material.NoDepthTest = !_inWorld;
            material.DisableFog = !_inWorld;
            material.DisableReceiveShadows = true;
            // Textures mapped once across a face (the sky box sides) are clamped so their edges don't
            // bleed into seams; tiled or scrolling ones must wrap.
            material.TextureRepeat = scrolls || submeshes is null || s >= submeshes.Count || !WithinUnitSquare(submeshes[s].UVs);
            material.RenderPriority = Math.Clamp(index - 64, -128, 127);
            instance.SetSurfaceOverrideMaterial(s, material);
            materials.Add((material, material.AlbedoColor));
        }
        _parent.AddChild(instance);
        return new Piece(instance, gfxObjId, materials);
    }

    private static bool WithinUnitSquare(IEnumerable<System.Numerics.Vector2> uvs) =>
        uvs.All(uv => uv.X >= -0.01f && uv.X <= 1.01f && uv.Y >= -0.01f && uv.Y <= 1.01f);

    private sealed class Piece(MeshInstance3D instance, uint gfxObjId, List<(StandardMaterial3D, Color)> materials)
    {
        public MeshInstance3D Instance { get; } = instance;
        public uint GfxObjId { get; } = gfxObjId;
        public List<(StandardMaterial3D Material, Color Base)> Materials { get; } = materials;
        public bool Shown { get; set; }
    }
}
