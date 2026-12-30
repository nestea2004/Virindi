using AcClient.Core.Dat;
using AcClient.Core.Dat.Effects;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;
using Godot;

namespace Virindi.Effects;

/// <summary>What one particle looks like: a camera-facing quad and its material.</summary>
/// <summary>How a particle is drawn: a camera-facing card, or (Solid) its GfxObj's own shape, turned with the particle.</summary>
public sealed record ParticleVisual(Mesh Mesh, Material Material, bool Solid = false);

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
    private readonly Dictionary<(bool Additive, bool Solid), Shader> _shaders = new();

    public EffectResources(DatCollection dats, ModelLibrary models)
    {
        _models = models;
        _textures = new TextureLibrary(dats.Portal, dats.HighRes);
        Library = new EffectLibrary(dats.Portal);
        // Before the first spell is cast.
        foreach (bool additive in new[] { false, true })
            foreach (bool solid in new[] { false, true })
                World.ShaderWarmUp.Add(() => new ShaderMaterial { Shader = ShaderFor(additive, solid) });
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, bool> _read = new();

    /// <summary>Reads and decodes what a script (0x33…) and those it calls draw, so that playing it is quick. Any thread.</summary>
    public void Read(uint scriptId)
    {
        if (scriptId == 0 || !_read.TryAdd(scriptId, true) || Library.GetScript(scriptId) is not { } script) return;
        foreach (var timed in script.Hooks)
            if (timed.Hook is CallScriptHook call) Read(call.ScriptId);
            else if (timed.Hook is CreateParticleHook create && Library.GetEmitter(create.EmitterInfoId) is { } info
                && _models.GetGfxObj(info.DrawGfxObjId) is { Submeshes.Count: > 0 } mesh)
                _textures.GetSurface(mesh.Submeshes[0].SurfaceId);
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

        // The quad is the GfxObj's own card: upright ones as wide and tall as they are and as far
        // off their origin (some stand on it, and centred they would sink half into the ground);
        // ones lying flat are seen from above.
        var size = mesh.BoundsMax - mesh.BoundsMin;
        var centre = (mesh.BoundsMax + mesh.BoundsMin) / 2;
        float thickness = Math.Min(size.X, Math.Min(size.Y, size.Z));
        bool alongY = thickness == size.X, flat = !alongY && thickness == size.Z;
        float w = alongY ? size.Y : size.X, h = flat ? size.Y : size.Z;
        var offset = new Vector3(alongY ? centre.Y : centre.X, flat ? centre.Y : centre.Z, 0);
        if (w <= 0.001f) w = h > 0.001f ? h : 1f;
        if (h <= 0.001f) h = w;

        // Most particle GfxObjs are flat cards; a few are solid shapes (the ribbons that wind round
        // a healed or drained character, rings, shards), drawn as they are and turned as they spin.
        bool solid = thickness > 0.01f;
        var material = new ShaderMaterial { Shader = ShaderFor(info.IsAdditive, solid) };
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
        if (solid && SolidMesh(mesh) is { } shape) return new ParticleVisual(shape, material, Solid: true);
        if (solid) material.Shader = ShaderFor(info.IsAdditive, false);
        return new ParticleVisual(new QuadMesh { Size = new Vector2(w, h), CenterOffset = offset }, material);
    }

    /// <summary>A particle GfxObj's triangles in Godot axes (both sides drawn by the shader).</summary>
    private static ArrayMesh? SolidMesh(AcClient.Core.Dat.Models.ModelMesh model)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int added = 0;
        foreach (var sub in model.Submeshes)
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
                for (int k = 2; k >= 0; k--)
                {
                    int v = sub.Indices[i + k];
                    st.SetUV(new Vector2(sub.UVs[v].X, sub.UVs[v].Y));
                    st.AddVertex(World.ModelCache.ToGodot(sub.Positions[v]));
                    added++;
                }
        if (added == 0) return null;
        var mesh = new ArrayMesh();
        st.Commit(mesh);
        return mesh;
    }

    private Shader ShaderFor(bool additive, bool solid)
    {
        var key = (additive, solid);
        if (_shaders.TryGetValue(key, out var shader)) return shader;
        string blend = additive ? "blend_add" : "blend_mix";
        // The game fades in screen colours; here light is added linearly, where 30% would look like
        // 60%: a faint halo becomes a bright ball. The same fade, in linear light:
        string alpha = additive ? "pow(c.a, 2.2)" : "c.a";
        return _shaders[key] = new Shader { Code = solid ? SolidShaderCode(blend, alpha) : ShaderCode(blend, alpha) };
    }

    /// <summary>For solid particles: placed by the instance transform (no billboard), unlit, both sides.</summary>
    private static string SolidShaderCode(string blend, string alpha) => $$"""
        shader_type spatial;
        render_mode unshaded, {{blend}}, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
        uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_enable;
        uniform vec4 tint : source_color = vec4(1.0);
        void fragment() {
            vec4 c = texture(tex, UV) * tint * COLOR;
            ALBEDO = c.rgb;
            ALPHA = {{alpha}};
        }
        """;

    /// <summary>
    /// Camera-facing (keeping the instance's scale), unlit, no depth writes; the instance colour's
    /// alpha carries the particle's fade and its custom x the card's spin.
    /// </summary>
    private static string ShaderCode(string blend, string alpha) => $$"""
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
            ALPHA = {{alpha}};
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
