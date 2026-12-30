using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using Godot;
using Virindi.World;

namespace Virindi.Ui;

/// <summary>
/// The 3D scene behind the menu screens: the character's home town at dusk (see
/// <see cref="HomeTowns"/>), its buildings and trees from the dats, with the character standing
/// in the foreground under a warm light. The camera drifts slowly around them; drag with the
/// mouse to turn the character.
/// </summary>
public partial class TownBackdrop : Node3D
{
    // The plain human body and its motion table, for characters never seen in the world yet.
    private const uint HumanSetup = 0x02000001;
    private const uint HumanMotionTable = 0x09000001;
    /// <summary>Time of day the backdrop is held at: late Evensong-and-Half, the sun low in the west, first stars.</summary>
    private const double DuskFraction = 0.87;

    private readonly Main _main;
    private readonly bool _pedestal;
    private readonly float _cameraShift;
    private Node3D _figure = null!, _rig = null!, _scene = null!;
    private HomeTown? _town;
    private Terrain? _loading;
    private TextureRect _cover = null!;
    private bool _dragging, _clearRoster;
    private const float PedestalHeight = 0.3f;

    /// <param name="pedestal">Stand the character on a stone plinth (character select).</param>
    /// <param name="cameraShift">Moves the camera sideways so the character stands off-centre, clear of a centred panel.</param>
    public TownBackdrop(Main main, bool pedestal, float cameraShift = 0f)
    {
        _main = main;
        _pedestal = pedestal;
        _cameraShift = cameraShift;
        Name = "TownBackdrop";
    }

    public override void _Ready()
    {
        // Dereth's own sky, held at dusk on a clear day.
        AddChild(new SkyController(_main, null) { FixedDayFraction = DuskFraction, FixedDayGroup = 0 });
        // The character select screen has its roster down the right: stand the figure left of it.
        _clearRoster = _pedestal && GetParent() is CharacterSelectScreen;
        ShowCharacter(null);
    }

    /// <summary>Builds the town around <paramref name="town"/>'s coordinates (once per town).</summary>
    private void BuildTown(HomeTown town)
    {
        if (_town == town) return;
        _town = town;
        _scene?.QueueFree();
        _scene = new Node3D { Name = town.Name };
        AddChild(_scene);

        var spot = town.Global;
        int blockX = (int)(spot.X / 192f), blockY = (int)(spot.Y / 192f);
        AcSpace.Origin = new System.Numerics.Vector3(spot.X, spot.Y, 0);
        var terrain = new Terrain(_main.Dats!, _main.Models!, _main.GroundTextures, _main.Cells); // with the rooms behind the doors
        _scene.AddChild(terrain);
        // Even the centre block streams in. Keep the menu usable above the gradient
        // until the figure and nearby portals have a town beneath them.
        _loading = terrain;
        _cover = Screen.MenuGradient();
        _scene.AddChild(_cover);
        terrain.LoadAround(blockX, blockY);
        float ground = terrain.HeightAt(spot.X, spot.Y) ?? 0;
        AddLandmarks(terrain, spot);

        float lift = _pedestal ? PedestalHeight : 0f;
        var stage = new Node3D { Position = new Vector3(0, ground, 0) };
        _scene.AddChild(stage);
        if (_pedestal)
        {
            BuildPedestal(stage);
            stage.AddChild(Motes());
        }
        AddLights(stage, lift);

        // AC models face north, away from the camera, so the figure starts turned around.
        _figure = new Node3D { Position = new Vector3(0, lift, 0), RotationDegrees = new Vector3(0, 180, 0) };
        stage.AddChild(_figure);

        // The camera rides a slowly turning rig so the town drifts past behind the character.
        _rig = new Node3D { Position = stage.Position };
        _scene.AddChild(_rig);
        Camera3D camera;
        if (_pedestal)
        {
            // A little closer and lower than the login view, the character full length with their
            // feet above the bottom panels. HOffset slides the view sideways without turning it, so
            // the figure sits in the open area left of the roster on the character select screen.
            camera = new Camera3D { Position = new Vector3(0, lift + 1.25f, 4.6f), Fov = 50, Far = 1500, HOffset = _clearRoster ? 0.92f : 0f };
            _rig.AddChild(camera);
            camera.LookAtFromPosition(_rig.ToGlobal(camera.Position), _rig.ToGlobal(new Vector3(0, lift + 0.78f, 0)), Vector3.Up);
        }
        else
        {
            camera = new Camera3D { Position = new Vector3(_cameraShift, 1.6f + lift, 5.2f), Fov = 50, Far = 1500 };
            _rig.AddChild(camera);
            // LookAtFromPosition works in global space: convert the rig-local placement first.
            camera.LookAtFromPosition(_rig.ToGlobal(camera.Position), _rig.ToGlobal(new Vector3(_cameraShift, 1.1f + lift, 0)), Vector3.Up);
        }
        camera.MakeCurrent();
    }

    /// <summary>The town's portals and lifestone, which in the game come from the server.</summary>
    private async void AddLandmarks(Terrain terrain, System.Numerics.Vector2 spot)
    {
        List<AcClient.Core.World.Map.MapPlace> places;
        try { places = await Landmarks.Places(); } catch (Exception e) { GD.PushWarning($"Places not read: {e.Message}"); return; }
        if (!IsInstanceValid(terrain) || terrain.FixedEffects is not { } effects) return;
        effects.Range = 160; // the whole view is one still picture
        effects.Set("landmarks", null, Landmarks.All(places)
            .Where(m => System.Numerics.Vector2.Distance(new(m.At.X, m.At.Y), spot) is > 3 and < 160 && m.ShowsOutside(_main.Dats!, _main.Cells, _main.Models!.Library))
            .Select(m =>
            {
                float z = m.HeightIn(_main.Cells) is var h && float.IsNaN(h) ? terrain.HeightAt(m.At.X, m.At.Y) ?? 0 : h;
                var turn = new Basis(Vector3.Up, -m.Heading).Scaled(Vector3.One * m.Scale);
                return new Virindi.Effects.FixedEffects.Spot(m.SetupId, new Transform3D(turn, AcSpace.ToGodot(new System.Numerics.Vector3(m.At.X, m.At.Y, z))), m.Portal, Model: true);
            }).ToList());
    }

    /// <summary>Puts a character on show in their home town: their remembered look, or the plain human body.</summary>
    public void ShowCharacter(CharacterLook? look)
    {
        BuildTown(HomeTowns.For(look?.Heritage ?? 0));
        foreach (var child in _figure.GetChildren()) child.QueueFree();
        var stand_in = new WorldObject(0)
        {
            Name = "",
            SetupId = look?.SetupId ?? HumanSetup,
            MotionTableId = look is { MotionTableId: not 0 } ? look.MotionTableId : HumanMotionTable,
            Scale = look?.Scale ?? 1f,
            Appearance = look?.Appearance ?? ObjDesc.Empty,
        };
        // Animated through the same path as in-world objects, so the character breathes and idles.
        _figure.AddChild(new ObjectMarker(stand_in, false, _main.Models!));
    }

    // ------------------------------------------------------------------ the stage

    /// <summary>A carved stone plinth: a broad footing step, a narrower dais with a bronze band, and a faint inlaid ring.</summary>
    private static void BuildPedestal(Node3D stage)
    {
        var stone = StoneMaterial(new Color(0.36f, 0.31f, 0.26f));
        var darkStone = StoneMaterial(new Color(0.25f, 0.21f, 0.18f));
        var bronze = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.40f, 0.20f), Metallic = 0.85f, Roughness = 0.35f };

        void Add(Mesh mesh, Material material, float y) =>
            stage.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = new Vector3(0, y, 0) });

        // Footing step.
        Add(new CylinderMesh { TopRadius = 1.22f, BottomRadius = 1.3f, Height = 0.12f, RadialSegments = 48 }, darkStone, 0.06f);
        // Dais, slightly bevelled.
        Add(new CylinderMesh { TopRadius = 0.98f, BottomRadius = 1.04f, Height = 0.16f, RadialSegments = 48 }, stone, 0.12f + 0.08f);
        Add(new CylinderMesh { TopRadius = 0.94f, BottomRadius = 0.98f, Height = 0.02f, RadialSegments = 48 }, stone, PedestalHeight - 0.01f);
        // Bronze band round the dais's foot and a thin lip round its top.
        Add(new TorusMesh { InnerRadius = 1.0f, OuterRadius = 1.07f, Rings = 48, RingSegments = 8 }, bronze, 0.135f);
        Add(new TorusMesh { InnerRadius = 0.93f, OuterRadius = 0.97f, Rings = 48, RingSegments = 6 }, bronze, PedestalHeight - 0.005f);
        // A faintly glowing inlaid ring on the top face.
        Add(new TorusMesh { InnerRadius = 0.70f, OuterRadius = 0.73f, Rings = 48, RingSegments = 4 },
            new StandardMaterial3D
            {
                AlbedoColor = new Color(0.7f, 0.55f, 0.3f),
                Metallic = 0.6f,
                Roughness = 0.3f,
                EmissionEnabled = true,
                Emission = new Color(1f, 0.65f, 0.3f),
                EmissionEnergyMultiplier = 0.25f,
            },
            PedestalHeight - 0.008f);
    }

    /// <summary>Warm, slightly mottled stone: a noise texture for colour and for a shallow normal map, mapped triplanar.</summary>
    private static StandardMaterial3D StoneMaterial(Color tint)
    {
        var noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular, Frequency = 0.06f, FractalOctaves = 3 };
        return new StandardMaterial3D
        {
            AlbedoColor = tint,
            AlbedoTexture = new NoiseTexture2D { Noise = noise, Width = 256, Height = 256, Seamless = true,
                ColorRamp = new Gradient { Colors = [new Color(0.75f, 0.75f, 0.75f), new Color(1.15f, 1.12f, 1.08f)], Offsets = [0f, 1f] } },
            NormalEnabled = true,
            NormalTexture = new NoiseTexture2D { Noise = noise, Width = 256, Height = 256, Seamless = true, AsNormalMap = true, BumpStrength = 4f },
            NormalScale = 0.6f,
            Roughness = 0.85f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.8f, 0.8f, 0.8f),
        };
    }

    /// <summary>Key, rim and fill lights round the character: warm from the front, cool from behind so the silhouette stands out.</summary>
    private void AddLights(Node3D stage, float lift)
    {
        // Warm key, front-left and above, casting the figure's shadow on the plinth.
        stage.AddChild(new OmniLight3D
        {
            Name = "Key",
            Position = new Vector3(-1.8f, lift + 3.2f, 2.6f),
            LightColor = new Color(1f, 0.82f, 0.6f),
            LightEnergy = 2.6f,
            OmniRange = 9f,
            ShadowEnabled = _pedestal,
        });
        // Cool rim from behind and above.
        stage.AddChild(new OmniLight3D
        {
            Name = "Rim",
            Position = new Vector3(1.2f, lift + 2.6f, -2.2f),
            LightColor = new Color(0.55f, 0.7f, 1f),
            LightEnergy = 3.0f,
            OmniRange = 6f,
        });
        // Soft fill from the right, a touch lilac to match the dusk sky.
        stage.AddChild(new OmniLight3D
        {
            Name = "Fill",
            Position = new Vector3(2.4f, lift + 1.4f, 2.4f),
            LightColor = new Color(0.75f, 0.72f, 0.9f),
            LightEnergy = 0.8f,
            OmniRange = 8f,
        });
    }

    /// <summary>A few faint embers drifting slowly upward round the plinth.</summary>
    private static GpuParticles3D Motes()
    {
        var fade = new Gradient
        {
            Offsets = [0f, 0.2f, 0.75f, 1f],
            Colors = [new Color(1f, 0.75f, 0.4f, 0f), new Color(1f, 0.75f, 0.4f, 0.9f), new Color(1f, 0.85f, 0.6f, 0.6f), new Color(1f, 0.85f, 0.6f, 0f)],
        };
        return new GpuParticles3D
        {
            Name = "Motes",
            Amount = 24,
            Lifetime = 9,
            Preprocess = 9,
            Position = new Vector3(0, 1.0f, 0),
            VisibilityAabb = new Aabb(new Vector3(-4, -2, -4), new Vector3(8, 6, 8)),
            ProcessMaterial = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
                EmissionBoxExtents = new Vector3(2.2f, 1.0f, 1.6f),
                Direction = new Vector3(0, 1, 0),
                Spread = 60,
                InitialVelocityMin = 0.03f,
                InitialVelocityMax = 0.12f,
                Gravity = new Vector3(0, 0.015f, 0),
                TurbulenceEnabled = true,
                TurbulenceNoiseStrength = 0.4f,
                TurbulenceNoiseScale = 2f,
                ScaleMin = 0.5f,
                ScaleMax = 1.2f,
                ColorRamp = new GradientTexture1D { Gradient = fade },
            },
            DrawPass1 = new QuadMesh
            {
                Size = new Vector2(0.035f, 0.035f),
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    VertexColorUseAsAlbedo = true,
                    AlbedoColor = new Color(1.4f, 1.2f, 0.9f),
                    // A soft round glow rather than a hard square.
                    AlbedoTexture = new GradientTexture2D
                    {
                        Width = 32, Height = 32,
                        Fill = GradientTexture2D.FillEnum.Radial,
                        FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(0.5f, 0f),
                        Gradient = new Gradient { Offsets = [0f, 0.4f, 1f], Colors = [Colors.White, new Color(1, 1, 1, 0.5f), new Color(1, 1, 1, 0)] },
                    },
                },
            },
        };
    }

    /// <summary>Degrees per second the character turns (the turn arrows hold this; 0 = still).</summary>
    public float TurnSpeed { get; set; }

    public override void _Process(double delta)
    {
        if (_loading is { } terrain && terrain.PendingWithin(1) == 0)
        {
            _loading = null;
            var fade = _cover.CreateTween();
            fade.TweenProperty(_cover, "modulate:a", 0f, 0.35f).SetTrans(Tween.TransitionType.Sine);
            fade.TweenCallback(Callable.From(_cover.QueueFree));
        }
        _rig.RotateY((float)delta * 0.03f);
        if (TurnSpeed != 0) _figure.RotateY(Mathf.DegToRad(TurnSpeed) * (float)delta);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _dragging = b.Pressed;
        else if (e is InputEventMouseMotion m && _dragging) _figure.RotateY(m.Relative.X * 0.01f);
    }
}
