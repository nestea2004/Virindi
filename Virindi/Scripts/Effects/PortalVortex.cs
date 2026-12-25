using AcClient.Core.Dat.Effects;
using AcClient.Core.Dat.Models;
using Godot;

namespace Virindi.Effects;

/// <summary>
/// A portal's turning vortex, drawn behind its own particles. A portal in the game is a few
/// 64-pixel swirl cards blown up to several metres, so it reads as a soft smudge; this adds a
/// camera-facing disc that turns the portal's own swirl texture in two layers (twisting tighter
/// towards the centre), faint spiral arms and a bright core, in the texture's own colour, so a
/// green or red portal stays green or red. The particles and light are the game's, unchanged.
/// </summary>
public static class PortalVortex
{
    private static Shader? _shader;

    /// <summary>Adds the vortex under <paramref name="owner"/>, or does nothing if the portal's script has no swirl card.</summary>
    public static MeshInstance3D? Attach(Node3D owner, Setup setup, EffectResources resources, Func<int, Transform3D>? partTransform)
    {
        if (FindSwirl(setup, resources) is not { } swirl) return null;
        if (resources.Visual(swirl.Info.DrawGfxObjId) is not { Material: ShaderMaterial card }) return null;
        if (card.GetShaderParameter("tex").As<Texture2D>() is not { } texture) return null;

        var at = (partTransform?.Invoke(Math.Max(swirl.Hook.PartIndex, 0)) ?? Transform3D.Identity)
            * new Transform3D(Basis.Identity, World.ModelCache.ToGodot(swirl.Hook.Offset.Origin));
        // The card's swirl fills about the middle half of it: the disc matches that, at its starting size.
        float radius = Math.Clamp(swirl.Width * swirl.Info.StartScale * 0.3f, 0.6f, 4f);
        // A portal stands on the ground: its disc touches it, never sinks in. A little wider than the
        // swirl's height allows, lifted to match.
        if (at.Origin.Y > 0.5f)
        {
            radius = Math.Min(radius, at.Origin.Y * 1.1f);
            at.Origin = at.Origin with { Y = Math.Max(at.Origin.Y, radius) };
        }

        var material = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code } };
        material.SetShaderParameter("swirl", texture);
        material.SetShaderParameter("tint", Tint(texture));
        var disc = new MeshInstance3D
        {
            Name = "PortalVortex",
            Mesh = new QuadMesh { Size = new Vector2(radius * 2, radius * 2) },
            MaterialOverride = material,
            Position = at.Origin,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // Drawn before the particles, which sit on top of it.
            SortingOffset = -1f,
        };
        owner.AddChild(disc);
        return disc;
    }

    private readonly record struct Swirl(ParticleEmitterInfo Info, CreateParticleHook Hook, float Width);

    /// <summary>The largest additive card the default script makes (following called scripts one step).</summary>
    private static Swirl? FindSwirl(Setup setup, EffectResources resources)
    {
        Swirl? best = null;
        void Look(uint scriptId, int depth)
        {
            if (resources.Library.GetScript(scriptId) is not { } script) return;
            foreach (var timed in script.Hooks)
            {
                if (timed.Hook is CallScriptHook call && depth == 0) Look(call.ScriptId, 1);
                if (timed.Hook is not CreateParticleHook hook || resources.Library.GetEmitter(hook.EmitterInfoId) is not { } info) continue;
                if (resources.Visual(info.DrawGfxObjId) is not { Mesh: QuadMesh quad, Material: ShaderMaterial m } || !m.Shader.Code.Contains("blend_add")) continue;
                float width = Math.Max(quad.Size.X, quad.Size.Y);
                if (best is null || width * info.StartScale > best.Value.Width * best.Value.Info.StartScale) best = new Swirl(info, hook, width);
            }
        }
        Look(setup.DefaultScript, 0);
        return best;
    }

    /// <summary>The texture's colour, weighted by how bright and solid each pixel is, at full strength.</summary>
    internal static Color Tint(Texture2D texture)
    {
        var image = texture.GetImage();
        if (image is null) return new Color(0.75f, 0.3f, 1f);
        if (image.IsCompressed()) image.Decompress();
        float r = 0, g = 0, b = 0, w = 0;
        for (int y = 0; y < image.GetHeight(); y += 2)
            for (int x = 0; x < image.GetWidth(); x += 2)
            {
                var c = image.GetPixel(x, y);
                float k = c.A * (c.R + c.G + c.B);
                r += c.R * k; g += c.G * k; b += c.B * k; w += k;
            }
        if (w <= 0) return new Color(0.75f, 0.3f, 1f);
        var tint = new Color(r / w, g / w, b / w);
        float top = Math.Max(tint.R, Math.Max(tint.G, tint.B));
        return top > 0 ? new Color(tint.R / top, tint.G / top, tint.B / top) : tint;
    }

    private const string Code = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
        uniform sampler2D swirl : source_color, filter_linear_mipmap, repeat_disable;
        uniform vec3 tint : source_color = vec3(0.8, 0.3, 1.0);

        vec2 turn(vec2 p, float a) { float s = sin(a), c = cos(a); return mat2(vec2(c, s), vec2(-s, c)) * p; }

        void vertex() {
            mat4 billboard = mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
            MODELVIEW_MATRIX = VIEW_MATRIX * billboard;
            MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
            // Judged as if a little nearer, so rising ground beside the portal does not cut the disc.
            vec4 seen = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
            vec4 nearer = PROJECTION_MATRIX * vec4(seen.xyz * max(0.2, 1.0 - 0.9 / max(length(seen.xyz), 0.1)), 1.0);
            POSITION = PROJECTION_MATRIX * seen;
            POSITION.z = nearer.z / nearer.w * POSITION.w;
        }

        void fragment() {
            vec2 p = UV * 2.0 - 1.0;
            float r = length(p);
            if (r > 1.0) discard;
            float t = TIME;
            float ang = atan(p.y, p.x);
            float lr = log(r + 0.02);
            // The portal's own swirl, turning and twisted more near the middle: its colour and grain.
            vec4 a = texture(swirl, turn(p, t * 0.8 + (1.0 - r) * 2.6) * 0.5 + 0.5);
            vec3 grain = a.rgb * a.a;
            // Four sharp arms winding in, and fine streaks between them turning faster.
            float arms = pow(0.5 + 0.5 * sin(ang * 4.0 + lr * 4.5 + t * 2.2), 10.0);
            float streaks = pow(0.5 + 0.5 * sin(ang * 11.0 + lr * 9.0 + t * 4.0), 14.0);
            float body = smoothstep(1.0, 0.25, r);
            vec3 col = grain * 0.55 * body;
            col += mix(tint, vec3(1.0), 0.25) * arms * body * 0.75;
            col += mix(tint, vec3(1.0), 0.5) * streaks * body * 0.35;
            // A thin bright rim where the swirl gives way, and a soft core.
            col += tint * smoothstep(0.08, 0.0, abs(r - 0.82)) * 0.35;
            col += mix(tint, vec3(1.0), 0.4) * exp(-r * r * 22.0) * 0.6;
            ALBEDO = col * smoothstep(1.0, 0.86, r);
        }
        """;
}
