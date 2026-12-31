using AcClient.Core.Dat;
using AcClient.Core.Dat.Sky;
using AcClient.Core.Dat.Textures;
using Godot;

namespace Virindi.World;

/// <summary>
/// Dereth's sky from the Region's SkyDesc: the day's sky variant (day group), the sun light,
/// ambient light and fog keyframed over the day, and the sky objects (sky box, stars, moons,
/// clouds, sun) as their own GfxObjs.
/// <para>
/// The sky objects live in a separate world rendered by a <see cref="SkyViewport"/> with a camera
/// that turns with the active one but stays at the origin; the main environment draws that
/// picture as its background through a sky shader. So the sky is always behind everything, at
/// any size, without fighting the world's depth buffer or the camera's far plane. Weather that
/// falls around the player (rain, Properties bit 4) is drawn in the main world instead,
/// following the camera.
/// </para>
/// Without sky data it falls back to a plain gradient sky and a fixed sun.
/// </summary>
public partial class SkyController : Node3D
{
    /// <summary>The light never sinks below this (degrees) so shadows stay short at dawn, dusk and night.</summary>
    private const float MinLightPitch = 20f;
    /// <summary>Seconds between lighting/fog/object re-evaluations (objects still follow the camera every frame).</summary>
    private const double UpdateInterval = 0.1;

    private static readonly Dictionary<DatCollection, RegionSky?> Loaded = new();

    private readonly Main _main;
    private readonly Func<double>? _serverTime;
    private readonly RegionSky? _sky;
    private readonly DerethTime _clock;
    private readonly WorldEnvironment _environment = new() { Name = "Environment" };
    private readonly DirectionalLight3D _light = new() { Name = "Sun", ShadowEnabled = true, DirectionalShadowMaxDistance = 150f };
    private readonly Node3D _weather = new() { Name = "Weather", TopLevel = true };
    private SkyViewport? _viewport;
    private SkyPieces? _weatherPieces;
    private Func<uint, SurfaceInfo?>? _surfaceInfo;
    private ShaderMaterial? _skyMaterial;
    private int _groupIndex = -1;
    private double _sinceUpdate = double.MaxValue, _elapsed;

    /// <param name="serverTime">The server's clock in seconds (ACE Portal Year ticks); NaN or null uses <see cref="FixedDayFraction"/>.</param>
    public SkyController(Main main, Func<double>? serverTime)
    {
        _main = main;
        _serverTime = serverTime;
        Name = "Sky";
        ProcessPriority = 1000; // after the cameras have moved this frame
        if (main.Dats is { } dats)
        {
            if (!Loaded.TryGetValue(dats, out _sky))
            {
                Loaded[dats] = _sky = RegionSky.Load(dats.Portal, out string? error);
                if (error is not null) GD.PushWarning($"Sky unavailable: {error}");
            }
        }
        _clock = new DerethTime(_sky?.Time ?? DerethTime.RetailCalendar);
    }

    /// <summary>Time of day (0..1, 0.25 = Dawnsong, 0.5 = Midsong) used when there is no server clock.</summary>
    public double FixedDayFraction { get; set; } = 0.55;

    /// <summary>Forces a day group (sky variant) instead of the day's roll; null = by day.</summary>
    public int? FixedDayGroup { get; set; }

    /// <summary>Fog never starts nearer or ends nearer than these (metres), so the dats' thick night fog stays playable.</summary>
    public float MinFogStart { get; set; } = 40f;
    public float MinFogEnd { get; set; } = 700f;

    /// <summary>How far from the camera the sun casts shadows.</summary>
    public float ShadowDistance
    {
        get => _light.DirectionalShadowMaxDistance;
        set => _light.DirectionalShadowMaxDistance = value;
    }

    /// <summary>Where the player is while below ground (in a room with no view outside), in Godot's world; null under the sky.</summary>
    public Func<Vector3?>? Underground { get; set; }

    /// <summary>The faint light that goes with the player below ground.</summary>
    private readonly OmniLight3D _carried = new() { Name = "Carried light", LightColor = new Color(1f, 0.95f, 0.87f), LightSpecular = 0, OmniRange = DungeonLight.CarriedRange, Visible = false };
    /// <summary>0 under the sky, 1 below ground; between the two on the way in or out.</summary>
    private float _below = -1;
    /// <summary>How high over the player's feet the carried light hangs, and where it is going (m).</summary>
    private float _headroom = DungeonLight.CarriedHeight, _headroomGoal = DungeonLight.CarriedHeight;
    private const float BelowSeconds = 0.6f;
    private const double Midday = 0.5; // Midsong: what "Always daylight" shows
    private const float NightAmbient = 1.25f;

    /// <summary>The sky as last evaluated, or null before the first frame or without sky data.</summary>
    public SkyState? State { get; private set; }

    /// <summary>The day group shown, or null without sky data.</summary>
    public DayGroup? DayGroup => _sky is { } s && _groupIndex >= 0 && _groupIndex < s.DayGroups.Count ? s.DayGroups[_groupIndex] : null;

    /// <summary>The Derethian date and hour now (by the server clock, or the fixed time of day).</summary>
    public string Describe() => ServerTime() is double t ? _clock.Describe(t) : _clock.HourAt(FixedDayFraction)?.Name ?? "";

    public override void _Ready()
    {
        GameSettings.Changed += OnSettingChanged;
        TreeExiting += () => GameSettings.Changed -= OnSettingChanged;
        if (UseShadowSetting) GameSettings.Current.ApplyToLight(_light);
        AddChild(_environment);
        AddChild(_light);
        AddChild(_weather);
        AddChild(_carried);
        AddChild(new LampShadows(_carried, () => Underground?.Invoke() ?? GetViewport().GetCamera3D()?.GlobalPosition));

        if (_sky is null || _sky.DayGroups.Count == 0 || _main.Models is null)
        {
            _environment.Environment = FallbackEnvironment();
            _light.RotationDegrees = new Vector3(-50, -30, 0);
            _light.LightEnergy = 1.1f;
            ApplyQuality();
            return;
        }

        var surfaces = new TextureLibrary(_main.Dats!.Portal, _main.Dats.HighRes);
        _surfaceInfo = surfaces.GetSurfaceInfo;
        _viewport = new SkyViewport(_main.Models, _surfaceInfo);
        AddChild(_viewport);
        _skyMaterial = new ShaderMaterial { Shader = new Shader { Code = SkyShader } };
        _skyMaterial.SetShaderParameter("sky_view", _viewport.GetTexture());
        _environment.Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Godot.Sky { SkyMaterial = _skyMaterial, RadianceSize = Godot.Sky.RadianceSizeEnum.Size32 },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogDensity = 1f,
            FogSkyAffect = 0f,
            FogDepthCurve = 1f,
        };
        ApplyQuality();
    }

    /// <summary>The game's sun follows Options' Shadows setting (dev viewers keep their own <see cref="ShadowDistance"/>).</summary>
    public bool UseShadowSetting { get; init; }

    private void OnSettingChanged(string name)
    {
        if (UseShadowSetting && name is nameof(GameSettings.Shadows) or "*") GameSettings.Current.ApplyToLight(_light);
        if (name is not (nameof(GameSettings.Lighting) or nameof(GameSettings.Shadows) or "*")) return;
        ApplyQuality();
        if (State is { } now) ApplyLight(now);
    }

    private LightingSetting Quality => QualityOverride ?? GameSettings.Current.Lighting;

    /// <summary>Dev viewers: a lighting level to show instead of the saved setting (never written back), from <c>--lighting Classic|Enhanced|Ultra</c>.</summary>
    public static LightingSetting? QualityOverride { get; set; } = FromArgs();

    private static LightingSetting? FromArgs()
    {
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--lighting");
        return at >= 0 && at + 1 < args.Length && Enum.TryParse<LightingSetting>(args[at + 1], true, out var level) ? level : null;
    }

    /// <summary>
    /// The Lighting setting's effects (see <see cref="LightingSetting"/>). Classic leaves the
    /// environment as the retail look had it. Effects that only make sense under the sky
    /// (bounce light, light shafts) are switched off below ground in <see cref="ApplyLight"/>.
    /// </summary>
    private void ApplyQuality()
    {
        var env = _environment.Environment;
        if (env is null) return;
        bool enhanced = Quality >= LightingSetting.Enhanced, ultra = Quality == LightingSetting.Ultra;

        // Film-style colour: brighter highlights roll off instead of clipping. A little exposure
        // keeps the midtones where the retail look had them.
        env.TonemapMode = enhanced ? Godot.Environment.ToneMapper.Filmic : _sky is null ? Godot.Environment.ToneMapper.Filmic : Godot.Environment.ToneMapper.Linear;
        env.TonemapExposure = enhanced ? 1.2f : 1f;
        env.TonemapWhite = enhanced ? 4f : 1f;

        // Soft shadows where things meet: under eaves, in doorways, round rocks and feet.
        env.SsaoEnabled = enhanced;
        env.SsaoRadius = 2f;
        env.SsaoIntensity = 2.6f;
        env.SsaoPower = 1.6f;
        env.SsaoDetail = 0.6f;
        env.SsaoLightAffect = 0.15f;

        // Bright things (lifestones, portals, the sun's glare off water, spells) glow a little.
        env.GlowEnabled = enhanced;
        env.GlowIntensity = 0.45f;
        env.GlowStrength = 1f;
        env.GlowBloom = 0.02f;
        env.GlowHdrThreshold = 0.9f;
        env.GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Screen;

        // Light shafts in the haze, thin enough not to wash out the distance.
        env.VolumetricFogEnabled = enhanced;
        env.VolumetricFogDensity = 0.0012f;
        env.VolumetricFogLength = 120f;
        env.VolumetricFogAnisotropy = 0.6f;
        env.VolumetricFogSkyAffect = 0f;
        env.VolumetricFogGIInject = 0f;
        _light.LightVolumetricFogEnergy = 1.2f;

        // Ultra: light bounces off the ground and walls, onto the undersides of things.
        env.SdfgiEnabled = ultra;
        env.SdfgiUseOcclusion = true;
        env.SdfgiCascades = 4;
        env.SdfgiMinCellSize = 0.4f;
        env.SdfgiEnergy = 0.45f;
        env.SdfgiBounceFeedback = 0.35f;
        env.SsilEnabled = ultra;
        env.SsilRadius = 4f;
        env.SsilIntensity = 0.5f;

        // Softer edges to the sun's shadows (they blur with distance from what casts them).
        // Any wider and the blur outgrows the shadow map, and characters get speckled; on Low any blur does.
        _light.LightAngularDistance = enhanced && !(UseShadowSetting && GameSettings.Current.Shadows == ShadowSetting.Low) ? 0.5f : 0f;
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        var camera = GetViewport().GetCamera3D();
        if (_viewport is null || _sky is null) return;

        _sinceUpdate += delta;
        if (_sinceUpdate >= UpdateInterval)
        {
            _sinceUpdate = 0;
            Evaluate();
        }
        var at = Underground?.Invoke();
        float goal = at is null ? 0 : 1;
        if (_below != goal)
        {
            _below = _below < 0 ? goal : Mathf.MoveToward(_below, goal, (float)delta / BelowSeconds);
            if (State is { } now) ApplyLight(now);
        }
        if (at is { } here)
        {
            _headroom = Mathf.MoveToward(_headroom, _headroomGoal, (float)delta * 3);
            _carried.GlobalPosition = here + Vector3.Up * _headroom;
        }
        _viewport.Follow(camera, GetViewport().GetVisibleRect().Size);
        if (camera is not null) _weather.GlobalPosition = camera.GlobalPosition;
        if (State is { } state)
        {
            _viewport.Pieces.Update(state, _elapsed);
            _weatherPieces?.Update(state, _elapsed);
        }
    }

    /// <summary>Keeps the carried light under the ceiling.</summary>
    public override void _PhysicsProcess(double delta)
    {
        if (_below <= 0 || Underground?.Invoke() is not { } here) return;
        var ray = PhysicsRayQueryParameters3D.Create(here + Vector3.Up * 1.5f, here + Vector3.Up * (DungeonLight.CarriedHeight + DungeonLight.CarriedClear), CollisionCache.WorldLayer);
        ray.HitBackFaces = true;
        var hit = GetViewport().World3D.DirectSpaceState.IntersectRay(ray);
        float room = hit.Count == 0 ? DungeonLight.CarriedHeight : hit["position"].AsVector3().Y - here.Y - DungeonLight.CarriedClear;
        _headroomGoal = Mathf.Clamp(room, DungeonLight.CarriedLowest, DungeonLight.CarriedHeight);
    }

    private double? ServerTime() => _serverTime?.Invoke() is double t && !double.IsNaN(t) ? t : null;

    private void Evaluate()
    {
        double? now = ServerTime();
        double fraction = UseShadowSetting && GameSettings.Current.AlwaysDaylight ? Midday : now is double t ? _clock.DayFraction(t) : FixedDayFraction;
        int group = FixedDayGroup ?? (now is double t2 ? SkyEvaluator.PickDayGroup(_sky!.DayGroups, _clock.DayNumber(t2)) : 0);
        group = Math.Clamp(group, 0, _sky!.DayGroups.Count - 1);
        if (group != _groupIndex)
        {
            _groupIndex = group;
            var dayGroup = _sky.DayGroups[group];
            _viewport!.Pieces.Build(dayGroup, foreground: false);
            _weatherPieces ??= new SkyPieces(_main.Models!, _surfaceInfo!, _weather, inWorld: true);
            _weatherPieces.Build(dayGroup, foreground: true);
        }

        var state = SkyEvaluator.Evaluate(_sky.DayGroups[_groupIndex], fraction);
        State = state;
        ApplyLight(state);
    }

    private void ApplyLight(SkyState s)
    {
        var env = _environment.Environment;
        float below = Math.Max(_below, 0), above = 1 - below, brightness = GameSettings.Current.DungeonBrightness;
        var (ambient, sun) = SkyLight.From(s);
        var (sunColor, sunEnergy) = SkyLight.ColourAndEnergy(sun);
        var (ambientColor, ambientEnergy) = SkyLight.ColourAndEnergy(ambient);
        // The light is never lower than MinLightPitch, so shadows stay short; the ground still gets
        // only as much as the real height of the sun or moon gives it.
        float realPitch = Math.Max(s.SunPitch, 0.5f);
        if (realPitch < MinLightPitch) sunEnergy *= Mathf.Sin(Mathf.DegToRad(realPitch)) / Mathf.Sin(Mathf.DegToRad(MinLightPitch));
        // AC lights the world mostly with flat ambient, so buildings hardly cast a shadow. Enhanced
        // moves some of it into the sun: about the same overall brightness, with shape and shadows.
        // At night there is no sun to move it to: there the ambient stays whole, with a little more for
        // what the film-style colour takes from the darkest tones.
        float day = Mathf.SmoothStep(3f, 18f, s.SunPitch);
        if (Quality >= LightingSetting.Enhanced) { ambientEnergy *= Mathf.Lerp(Mathf.Lerp(NightAmbient, 0.7f, day), 1f, below); sunEnergy *= 1.35f; }
        DungeonLight.SetNight(GetTree(), 1 - day);
        _light.LightColor = sunColor;
        _light.LightEnergy = sunEnergy * above;
        _light.Visible = above > 0;
        _weather.Visible = above > 0 && (!UseShadowSetting || GameSettings.Current.Weather);
        _carried.Visible = below > 0;
        _carried.LightEnergy = DungeonLight.CarriedEnergy * brightness * below;
        env.BackgroundEnergyMultiplier = above; // the openings a dungeon has lead nowhere: black
        bool hazy = !UseShadowSetting || GameSettings.Current.DistanceFog; // the login screen's town keeps its look
        env.FogEnabled = above > 0 && hazy;
        env.FogDensity = above;
        // Below ground the dungeon lighting stays as tuned: no shafts of sunlight, no bounce from outside.
        env.VolumetricFogEnabled = Quality >= LightingSetting.Enhanced && above > 0.5f && hazy;
        bool filmic = (Quality >= LightingSetting.Enhanced && above > 0.5f) || _sky is null;
        env.TonemapMode = filmic ? Godot.Environment.ToneMapper.Filmic : Godot.Environment.ToneMapper.Linear;
        env.TonemapExposure = filmic && _sky is not null ? 1.2f : 1f;
        env.TonemapWhite = filmic && _sky is not null ? 4f : 1f;
        env.SsilEnabled = Quality == LightingSetting.Ultra && above > 0.5f;
        // Bounce light replaces the ambient light instead of adding to it: without a sun all goes black.
        env.SdfgiEnabled = env.SsilEnabled && day > 0.5f;
        // Bounce light already lifts the shadows: less flat ambient on top of it.
        if (env.SdfgiEnabled) ambientEnergy *= 0.7f;

        // Toward the light in Godot axes, lifted so it never skims the ground; the light shines the other way.
        float pitch = Mathf.DegToRad(Math.Max(s.SunPitch, MinLightPitch));
        float heading = Mathf.DegToRad(s.SunHeading);
        var toSun = new Vector3(Mathf.Sin(heading) * Mathf.Cos(pitch), Mathf.Sin(pitch), -Mathf.Cos(heading) * Mathf.Cos(pitch));
        var up = Mathf.Abs(toSun.Y) > 0.99f ? Vector3.Back : Vector3.Up;
        _light.Basis = Basis.LookingAt(-toSun, up);

        (env.AmbientLightColor, env.AmbientLightEnergy) = DungeonLight.WithFloor(
            ambientColor.Lerp(new Color(DungeonLight.Ambient, DungeonLight.Ambient, DungeonLight.Ambient), below),
            Mathf.Lerp(ambientEnergy, brightness, below));

        var fog = ToColor(s.FogColor);
        env.FogLightColor = fog;
        env.FogDepthBegin = Math.Max(s.FogStart, MinFogStart);
        env.FogDepthEnd = Math.Max(Math.Max(s.FogEnd, MinFogEnd), env.FogDepthBegin + 50f);
        _skyMaterial?.SetShaderParameter("radiance_color", fog);
    }

    private static Color ToColor(System.Numerics.Vector3 c) => new(c.X, c.Y, c.Z);

    private static Godot.Environment FallbackEnvironment() => new()
    {
        BackgroundMode = Godot.Environment.BGMode.Sky,
        Sky = new Godot.Sky
        {
            SkyMaterial = new ProceduralSkyMaterial
            {
                SkyTopColor = new Color(0.22f, 0.40f, 0.70f),
                SkyHorizonColor = new Color(0.70f, 0.78f, 0.86f),
                GroundBottomColor = new Color(0.20f, 0.20f, 0.18f),
                GroundHorizonColor = new Color(0.62f, 0.66f, 0.68f),
            },
        },
        AmbientLightSource = Godot.Environment.AmbientSource.Sky,
        AmbientLightEnergy = 0.7f,
        TonemapMode = Godot.Environment.ToneMapper.Filmic,
        FogEnabled = true,
        FogMode = Godot.Environment.FogModeEnum.Depth,
        FogLightColor = new Color(0.68f, 0.74f, 0.82f),
        FogDepthBegin = 150f,
        FogDepthEnd = 1500f,
    };

    // The sky world's picture, full screen; the radiance pass (unused for lighting) gets a flat colour.
    private const string SkyShader = """
        shader_type sky;
        uniform sampler2D sky_view : source_color, filter_linear;
        uniform vec3 radiance_color : source_color = vec3(0.7, 0.75, 0.85);
        void sky() {
            if (AT_CUBEMAP_PASS) {
                COLOR = radiance_color;
            } else {
                COLOR = texture(sky_view, SCREEN_UV).rgb;
            }
        }
        """;
}
