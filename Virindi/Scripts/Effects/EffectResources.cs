using AcClient.Core.Dat;
using AcClient.Core.Dat.Effects;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;
using Godot;

namespace Virindi.Effects;

/// <summary>What one particle looks like: a camera-facing quad and its material.</summary>
public sealed record ParticleVisual(Mesh Mesh, Material Material);

/// <summary>
/// Shared effect data: parsed emitters/scripts/tables, and a billboard quad plus material per
/// particle GfxObj (its first surface's picture, additive or alpha-blended as the surface says).
/// One per dat collection; main thread only.
/// </summary>
public sealed class EffectResources
{
    private static readonly Dictionary<DatCollection, EffectResources> Instances = new();

    private readonly ModelLibrary _models;
    private readonly TextureLibrary _textures;
    private readonly Dictionary<uint, ParticleVisual?> _visuals = new();
    private readonly Dictionary<bool, Shader> _shaders = new();

    public EffectResources(DatCollection dats, ModelLibrary models)
    {
        _models = models;
        _textures = new TextureLibrary(dats.Portal, dats.HighRes);
        Library = new EffectLibrary(dats.Portal);
    }

    /// <summary>The instance for these dats, made on first use (shares the model cache's parsed GfxObjs).</summary>
    public static EffectResources For(DatCollection dats, World.ModelCache models)
    {
        if (!Instances.TryGetValue(dats, out var res)) Instances[dats] = res = new EffectResources(dats, models.Library);
        return res;
    }

    public EffectLibrary Library { get; }

    /// <summary>The quad and material for a particle GfxObj (0x01…), or null when it can't be drawn.</summary>
    public ParticleVisual? Visual(uint gfxObjId)
    {
        if (_visuals.TryGetValue(gfxObjId, out var cached)) return cached;
        return _visuals[gfxObjId] = Build(gfxObjId);
    }

    private ParticleVisual? Build(uint gfxObjId)
    {
        if (_models.GetGfxObj(gfxObjId) is not { Submeshes.Count: > 0 } mesh) return null;
        uint surfaceId = mesh.Submeshes[0].SurfaceId;
        if (_textures.GetSurfaceInfo(surfaceId) is not { } info) return null;
        var image = _textures.GetSurface(surfaceId);

        // The quad takes the GfxObj's two largest extents (particle GfxObjs are flat cards).
        var size = mesh.BoundsMax - mesh.BoundsMin;
        float[] extents = [size.X, size.Y, size.Z];
        Array.Sort(extents);
        float w = extents[2] > 0.001f ? extents[2] : 1f, h = extents[1] > 0.001f ? extents[1] : w;

        var material = new ShaderMaterial { Shader = ShaderFor(info.IsAdditive) };
        float alpha = 1f - Math.Clamp(info.Translucency, 0f, 1f);
        if (image is null || info.IsSolid)
        {
            var c = image is null ? new Color(1, 1, 1) : new Color(image.Pixels[0] / 255f, image.Pixels[1] / 255f, image.Pixels[2] / 255f);
            material.SetShaderParameter("tint", c with { A = alpha });
            material.SetShaderParameter("tex", WhiteTexture());
        }
        else
        {
            material.SetShaderParameter("tint", new Color(1, 1, 1, alpha));
            material.SetShaderParameter("tex", ToTexture(image));
        }
        return new ParticleVisual(new QuadMesh { Size = new Vector2(w, h) }, material);
    }

    private Shader ShaderFor(bool additive)
    {
        if (_shaders.TryGetValue(additive, out var shader)) return shader;
        return _shaders[additive] = new Shader { Code = ShaderCode(additive ? "blend_add" : "blend_mix") };
    }

    /// <summary>
    /// Camera-facing (keeping the instance's scale), unlit, no depth writes; the instance colour's
    /// alpha carries the particle's fade and its custom x the card's spin.
    /// </summary>
    private static string ShaderCode(string blend) => $$"""
        shader_type spatial;
        render_mode unshaded, {{blend}}, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
        uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_disable;
        uniform vec4 tint : source_color = vec4(1.0);
        void vertex() {
            float s = sin(INSTANCE_CUSTOM.x), c = cos(INSTANCE_CUSTOM.x);
            VERTEX.xy = mat2(vec2(c, s), vec2(-s, c)) * VERTEX.xy;
            mat4 billboard = mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
            billboard = billboard * mat4(
                vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
                vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
                vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0),
                vec4(0.0, 0.0, 0.0, 1.0));
            MODELVIEW_MATRIX = VIEW_MATRIX * billboard;
            MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
        }
        void fragment() {
            vec4 c = texture(tex, UV) * tint * COLOR;
            ALBEDO = c.rgb;
            ALPHA = c.a;
        }
        """;

    private static ImageTexture? _white;
    private static ImageTexture WhiteTexture()
    {
        if (_white is not null) return _white;
        var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(Colors.White);
        return _white = ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture ToTexture(RgbaImage rgba)
    {
        var image = Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, rgba.Pixels);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
