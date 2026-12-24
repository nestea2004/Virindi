using Godot;

namespace Virindi.Effects;

/// <summary>
/// Life in a lifestone. The game's lifestone is a model with a turning crystal and nothing else:
/// no light, no particles. With Enhanced or Ultra lighting this adds, all on one slow pulse: lit
/// edges and a band of light rising through the crystal, a light on the ground and the legs, a
/// faint halo, and a few motes drifting up. Its colour is the crystal's own.
/// </summary>
public sealed partial class LifestoneGlow : Node3D
{
    private const float PulseSeconds = 5f;
    private const float LightEnergy = 2.6f;

    private static Shader? _crystalShader, _haloShader, _moteShader;
    private readonly ShaderMaterial _crystal, _halo;
    private readonly OmniLight3D _light;
    private double _time;

    /// <summary>Adds the glow under <paramref name="body"/>, or does nothing if no part is a glowing crystal.</summary>
    public static LifestoneGlow? Attach(Node3D body, IEnumerable<MeshInstance3D?> parts)
    {
        foreach (var part in parts)
        {
            if (part?.Mesh is not { } mesh) continue;
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                // The crystal: see-through, and giving off light of its own.
                if ((part.GetSurfaceOverrideMaterial(s) ?? mesh.SurfaceGetMaterial(s)) is StandardMaterial3D
                    { Transparency: BaseMaterial3D.TransparencyEnum.Alpha, EmissionEnabled: true, AlbedoTexture: { } texture })
                {
                    var glow = new LifestoneGlow(part, PortalVortex.Tint(texture));
                    body.AddChild(glow);
                    return glow;
                }
        }
        return null;
    }

    private LifestoneGlow(MeshInstance3D crystal, Color tint)
    {
        Name = "LifestoneGlow";
        var box = crystal.Mesh.GetAabb();
        var centre = new Vector3(crystal.Position.X, crystal.Position.Y + box.GetCenter().Y, crystal.Position.Z);

        _crystal = new ShaderMaterial { Shader = _crystalShader ??= new Shader { Code = CrystalCode } };
        _crystal.SetShaderParameter("tint", tint);
        _crystal.SetShaderParameter("bottom", box.Position.Y);
        _crystal.SetShaderParameter("height", Math.Max(box.Size.Y, 0.1f));
        crystal.MaterialOverlay = _crystal;

        _halo = new ShaderMaterial { Shader = _haloShader ??= new Shader { Code = HaloCode } };
        _halo.SetShaderParameter("tint", tint);
        AddChild(new MeshInstance3D
        {
            Name = "Halo",
            Mesh = new QuadMesh { Size = new Vector2(box.Size.Y * 1.5f, box.Size.Y * 1.9f) },
            MaterialOverride = _halo,
            Position = centre,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            SortingOffset = -1f, // behind the crystal
        });

        AddChild(_light = new OmniLight3D
        {
            Name = "Light",
            Position = centre + Vector3.Down * box.Size.Y * 0.35f, // low, so the ground and legs catch it
            LightColor = tint.Lerp(Colors.White, 0.15f),
            LightEnergy = LightEnergy,
            LightSpecular = 0,
            OmniRange = box.Size.Y * 2.6f,
            OmniAttenuation = 1.1f,
            DistanceFadeEnabled = true,
            DistanceFadeBegin = 45f,
            DistanceFadeLength = 15f,
        });

        AddChild(Motes(tint, centre.Y, box.Size.Y));
    }

    private static GpuParticles3D Motes(Color tint, float centre, float height)
    {
        var fade = new Gradient { Offsets = [0f, 0.25f, 0.7f, 1f], Colors = [Colors.Transparent, Colors.White, Colors.White, new Color(1, 1, 1, 0)] };
        var material = new ShaderMaterial { Shader = _moteShader ??= new Shader { Code = MoteCode } };
        material.SetShaderParameter("tint", tint.Lerp(Colors.White, 0.35f));
        float top = centre + height * 0.6f;
        return new GpuParticles3D
        {
            Name = "Motes",
            Amount = 22,
            Lifetime = 6,
            Preprocess = 6,
            LocalCoords = true,
            ProcessMaterial = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Ring,
                EmissionRingAxis = Vector3.Up,
                EmissionRingRadius = height * 0.55f,
                EmissionRingInnerRadius = height * 0.12f,
                EmissionRingHeight = 0.2f,
                Direction = Vector3.Up,
                Spread = 8,
                InitialVelocityMin = top / 6f * 0.6f,
                InitialVelocityMax = top / 6f,
                Gravity = Vector3.Zero,
                OrbitVelocityMin = 0,
                OrbitVelocityMax = 0,
                ScaleMin = 0.5f,
                ScaleMax = 1.2f,
                ColorRamp = new GradientTexture1D { Gradient = fade },
            },
            DrawPass1 = new QuadMesh { Size = new Vector2(0.09f, 0.09f), Material = material },
            CastShadow = ShadowCastingSettingOff,
            VisibilityRangeEnd = 60,
            VisibilityAabb = new Aabb(new Vector3(-height, 0, -height), new Vector3(height * 2, top * 1.3f, height * 2)),
        };
    }

    private const GeometryInstance3D.ShadowCastingSetting ShadowCastingSettingOff = GeometryInstance3D.ShadowCastingSetting.Off;

    public override void _Process(double delta)
    {
        // One clock for crystal, halo and light, so they breathe together.
        _time = (_time + delta) % (PulseSeconds * 100);
        float pulse = 0.5f + 0.5f * Mathf.Sin((float)(_time / PulseSeconds) * Mathf.Tau);
        _light.LightEnergy = LightEnergy * (0.7f + 0.3f * pulse);
        _crystal.SetShaderParameter("pulse", pulse);
        _crystal.SetShaderParameter("rise", (float)(_time / PulseSeconds % 1.0));
        _halo.SetShaderParameter("pulse", pulse);
    }

    /// <summary>Over the crystal's own material: light along its edges, and a band of it rising.</summary>
    private const string CrystalCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, shadows_disabled, fog_disabled;
        uniform vec3 tint : source_color = vec3(0.3, 0.6, 1.0);
        uniform float bottom = 0.0;
        uniform float height = 1.0;
        uniform float pulse = 0.0;
        uniform float rise = 0.0;
        varying float up;
        void vertex() { up = (VERTEX.y - bottom) / height; }
        void fragment() {
            float edge = pow(1.0 - clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0), 2.5);
            // The band starts below the tip and leaves above the top, so it never jumps.
            float band = exp(-pow((up - mix(-0.35, 1.35, rise)) * 5.0, 2.0));
            vec3 col = tint * (edge * mix(0.45, 0.8, pulse) + mix(0.03, 0.12, pulse));
            col += mix(tint, vec3(1.0), 0.35) * band * (0.22 + 0.4 * edge);
            ALBEDO = col;
            ALPHA = 1.0;
        }
        """;

    private const string Billboard = """
            MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3])
                * mat4(vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0), vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0), vec4(0.0, 0.0, 1.0, 0.0), vec4(0.0, 0.0, 0.0, 1.0));
        """;

    private const string HaloCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
        uniform vec3 tint : source_color = vec3(0.3, 0.6, 1.0);
        uniform float pulse = 0.0;
        void vertex() {
        """ + Billboard + """

        }
        void fragment() {
            float r = length(UV * 2.0 - 1.0);
            float soft = pow(clamp(1.0 - r, 0.0, 1.0), 2.0);
            ALBEDO = tint * soft * mix(0.22, 0.36, pulse);
            ALPHA = 1.0;
        }
        """;

    private const string MoteCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
        uniform vec3 tint : source_color = vec3(0.6, 0.8, 1.0);
        void vertex() {
        """ + Billboard + """

        }
        void fragment() {
            float r = length(UV * 2.0 - 1.0);
            ALBEDO = tint * (exp(-r * r * 5.0) + 0.6 * exp(-r * r * 30.0)) * step(r, 1.0) * COLOR.a;
            ALPHA = 1.0;
        }
        """;
}
