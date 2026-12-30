using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;
using Godot;

namespace Virindi.World;

/// <summary>
/// Godot textures and materials made from the dats' surfaces, built once per id. Supplies
/// <see cref="ModelCache.SurfaceMaterial"/> and the terrain's texture array.
/// </summary>
public sealed class TextureCache
{
    /// <summary>One more than the highest terrain type: the road surface is layer 32.</summary>
    public const int TerrainLayers = 33;
    public const int RoadLayer = 32;

    private readonly TextureLibrary _library;
    private readonly DatDatabase _portal;
    private readonly Dictionary<uint, Material> _materials = new();
    private readonly TextureLru<(uint Surface, uint Texture, PaletteSwap? Swap), Material> _dressed = new(128 * 1024 * 1024);
    private readonly Material _missing = Missing();

    private static Material Missing() { var m = Lit(); m.AlbedoColor = new Color(0.6f, 0.6f, 0.6f); return m; }

    public TextureCache(DatCollection dats)
    {
        _portal = dats.Portal;
        _library = new TextureLibrary(dats.Portal, dats.HighRes);
        // Every kind of material Build makes: how it is seen through, by how it is lit.
        foreach (float glow in new[] { 0f, 0.5f, 1f })
            foreach (var (clear, blend) in new[]
            {
                (BaseMaterial3D.TransparencyEnum.Disabled, BaseMaterial3D.BlendModeEnum.Mix), (BaseMaterial3D.TransparencyEnum.AlphaScissor, BaseMaterial3D.BlendModeEnum.Mix),
                (BaseMaterial3D.TransparencyEnum.Alpha, BaseMaterial3D.BlendModeEnum.Mix), (BaseMaterial3D.TransparencyEnum.Alpha, BaseMaterial3D.BlendModeEnum.Add),
            })
                ShaderWarmUp.Add(() =>
                {
                    var material = Lit();
                    material.Transparency = clear;
                    material.BlendMode = blend;
                    SkyLight.Shade(material, glow, 1, luminousFlag: false);
                    return material;
                });
    }

    /// <summary>The material for an AC surface (0x08…): textured, clipped, translucent or solid.</summary>
    public Material Surface(uint surfaceId)
    {
        if (_materials.TryGetValue(surfaceId, out var cached)) return cached;
        return _materials[surfaceId] = Build(surfaceId, 0, null);
    }

    /// <summary>
    /// A surface as one object wears it: its SurfaceTexture replaced by <paramref name="textureOverride"/>
    /// (0 = keep) and its palette changed by <paramref name="swap"/>. Shared by every object dressed the same.
    /// </summary>
    public Material Surface(uint surfaceId, uint textureOverride, PaletteSwap? swap)
    {
        if (textureOverride == 0 && swap is null) return Surface(surfaceId);
        var key = (surfaceId, textureOverride, swap);
        if (_dressed.TryGetValue(key, out var cached)) return cached;
        var material = Build(surfaceId, textureOverride, swap);
        // Player outfits can vary indefinitely. Estimate RGBA plus the mip chain.
        long bytes = material is StandardMaterial3D { AlbedoTexture: { } texture }
            ? (long)texture.GetWidth() * texture.GetHeight() * 4 * 4 / 3 : 0;
        _dressed.Store(key, material, Math.Max(4096L, bytes));
        return material;
    }

    /// <summary>The SurfaceTexture (0x05…) a surface draws, or 0 for solid or unreadable surfaces.</summary>
    /// <summary>The decoded textures behind the materials (thread-safe: background loading warms it).</summary>
    public TextureLibrary Library => _library;

    public uint SurfaceTextureId(uint surfaceId) => _library.GetSurfaceInfo(surfaceId)?.TextureId ?? 0;

    /// <summary>
    /// Shadow figures: translucent surfaces whose texture is all black (the Statue of Bael'Zharon).
    /// Drawn as the dat says, they vanish against dark ground at night; this keeps them a dark,
    /// nearly solid shape with a faint violet glow along the outline, so they read in any light.
    /// </summary>
    private static readonly Material ShadowFigure = new ShaderMaterial
    {
        Shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode blend_mix, cull_back, depth_draw_always, unshaded;
                void fragment() {
                    float edge = pow(1.0 - clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0), 3.0);
                    ALBEDO = vec3(0.02, 0.015, 0.03) + vec3(0.45, 0.28, 0.72) * edge;
                    ALPHA = 0.88;
                }
                """,
        },
    };

    /// <summary>True when (a sample of) the image is almost all black: average brightness under 4%.</summary>
    private static bool IsNearlyBlack(RgbaImage image)
    {
        var px = image.Pixels;
        int step = Math.Max(4, px.Length / 4 / 1024 * 4), n = 0;
        long sum = 0;
        for (int i = 0; i + 2 < px.Length; i += step) { sum += px[i] + px[i + 1] + px[i + 2]; n++; }
        return n > 0 && sum / (3.0 * n) < 10;
    }

    private Material Build(uint surfaceId, uint textureOverride, PaletteSwap? swap)
    {
        var info = _library.GetSurfaceInfo(surfaceId);
        var image = info is null ? null : _library.GetSurface(surfaceId, textureOverride, swap);
        if (info is null || image is null) return _missing;

        var material = Lit();
        if (info.IsSolid)
            material.AlbedoColor = new Color(image.Pixels[0] / 255f, image.Pixels[1] / 255f, image.Pixels[2] / 255f);
        else
            material.AlbedoTexture = ToTexture(image);

        if (info.IsTranslucent)
        {
            material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            material.AlbedoColor = material.AlbedoColor with { A = 1f - Math.Clamp(info.Translucency, 0f, 0.95f) };
            if (info.IsAdditive) material.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
            else if (IsNearlyBlack(image))
                return ShadowFigure; // see ShadowFigure
        }
        else if (image.HasAlpha)
        {
            // Clip maps and alpha-tested textures (leaves, fences, hair): sharp cut-outs.
            material.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            material.AlphaScissorThreshold = 0.5f;
        }
        SkyLight.Shade(material, info.Luminosity, info.Diffuse, info.IsLuminous);
        return material;
    }

    /// <summary>A material lit as the original client lit everything: no shine, plain diffuse light.</summary>
    public static StandardMaterial3D Lit() => new()
    {
        DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Lambert,
        SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
        Roughness = 1f,
    };

    /// <summary>
    /// All ground textures as one array (layer = terrain type, layer 32 = road), or null when the
    /// region's terrain table can't be read. Every layer is resized to a common size.
    /// </summary>
    public Texture2DArray? TerrainArray()
    {
        var terrain = TerrainTextures.Load(_portal, _library, out string? error);
        if (terrain is null)
        {
            GD.PushWarning($"Terrain textures unavailable: {error}");
            return null;
        }

        const int size = 512;
        var layers = new Godot.Collections.Array<Image>();
        for (int layer = 0; layer < TerrainLayers; layer++)
        {
            var rgba = terrain.GetTerrainTexture((TerrainType)layer);
            var image = rgba is null
                ? Image.CreateEmpty(size, size, false, Image.Format.Rgba8)
                : Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, rgba.Pixels);
            if (image.GetWidth() != size || image.GetHeight() != size) image.Resize(size, size);
            image.GenerateMipmaps();
            layers.Add(image);
        }
        var array = new Texture2DArray();
        array.CreateFromImages(layers);
        return array;
    }

    private static ImageTexture ToTexture(RgbaImage rgba)
    {
        var image = Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, rgba.Pixels);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
