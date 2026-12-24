using AcClient.Core.Dat.Effects;
using Godot;

namespace Virindi.Effects;

/// <summary>
/// Development aid: shows an effect against a dark backdrop. The id may be a physics script
/// (0x33…), an emitter (0x32…, run on its own) or a Setup (0x02…: the model, at rest, with its
/// default script). "--loop" restarts a script every few seconds once it has finished;
/// "--distance 6" sets the camera distance; "--portal" draws a Setup as a portal in the world
/// (vortex, light, ground); "--shot file.png" saves a frame and quits.
/// </summary>
public partial class EffectsPreview : Node3D
{
    private readonly Main _main;
    private readonly uint _id;
    private EffectPlayer _player = null!;
    private Label _label = null!;
    private Emitter? _lone;
    private bool _loop;
    private float _move;
    private double _idle;

    public EffectsPreview(Main main, uint id)
    {
        _main = main;
        _id = id;
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        int d = Array.IndexOf(args, "--distance");
        float? distance = d >= 0 && d + 1 < args.Length ? float.Parse(args[d + 1], System.Globalization.CultureInfo.InvariantCulture) : null;
        _loop = Array.IndexOf(args, "--loop") >= 0;
        int mv = Array.IndexOf(args, "--move");
        _move = mv >= 0 && mv + 1 < args.Length ? float.Parse(args[mv + 1], System.Globalization.CultureInfo.InvariantCulture) : 0;

        AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.06f, 0.07f, 0.1f), AmbientLightColor = Colors.White, AmbientLightEnergy = 0.6f } });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-40, 30, 0) });

        var models = _main.Models!;
        var resources = EffectResources.For(_main.Dats!, models);
        var anchor = new Node3D { Name = "Anchor" };
        AddChild(anchor);
        _player = new EffectPlayer(resources);
        anchor.AddChild(_player);

        float height = 2f;
        var centre = new Vector3(0, 1f, 0);
        string what;
        switch (_id >> 24)
        {
            case 0x02 when models.Library.GetSetup(_id) is { } setup:
                if (models.Get(_id) is { } mesh)
                {
                    anchor.AddChild(new MeshInstance3D { Mesh = mesh });
                    var box = mesh.GetAabb();
                    height = Math.Max(box.Size.Y, 1f);
                    centre = box.GetCenter();
                }
                _player.PartTransform = EffectPlayer.RestPose(setup);
                // "--portal": as a portal is drawn in the world, with its vortex and light.
                if (Array.IndexOf(args, "--portal") >= 0)
                {
                    PortalVortex.Attach(anchor, setup, resources, _player.PartTransform);
                    foreach (var light in setup.Lights) anchor.AddChild(World.DungeonLight.Make(light));
                    anchor.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(20, 20) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.27f, 0.22f) } });
                }
                bool played = setup.DefaultScript != 0 && _player.Play(setup.DefaultScript);
                what = $"setup 0x{_id:X8}, default script " + (played ? $"0x{setup.DefaultScript:X8}" : "none");
                break;
            case 0x32 when resources.Library.GetEmitter(_id) is { } info:
                StartLone(info, anchor);
                what = $"emitter 0x{_id:X8} {info.ParticleType}, gfx 0x{info.DrawGfxObjId:X8}";
                break;
            default:
                what = _player.Play(_id) ? $"script 0x{_id:X8} ({resources.Library.GetScript(_id)!.Hooks.Count} hooks)" : $"0x{_id:X8}: not an effect";
                break;
        }

        _label = new Label { Position = new Vector2(16, 16) };
        _label.SetMeta("what", what);
        var layer = new CanvasLayer();
        layer.AddChild(_label);
        AddChild(layer);

        float dist = distance ?? Math.Max(height * 2.4f, 5f);
        var camera = new Camera3D { Fov = 45 };
        AddChild(camera);
        camera.LookAtFromPosition(centre + new Vector3(0, height * 0.35f, dist), centre, Vector3.Up);
        // "--shot file.png": save one frame after a moment and quit.
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(3.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
    }

    /// <summary>(Re)starts the lone emitter under the anchor.</summary>
    private void StartLone(ParticleEmitterInfo info, Node3D? anchor = null)
    {
        _lone?.QueueFree();
        _lone = new Emitter(info, System.Numerics.Vector3.Zero, EffectResources.For(_main.Dats!, _main.Models!).Visual(info.DrawGfxObjId));
        (anchor ?? GetNode<Node3D>("Anchor")).AddChild(_lone);
    }

    public override void _Process(double delta)
    {
        // "--move 8": the effect's object flies sideways at 8 m/s and wraps round (projectile trails emit per metre).
        if (_move != 0 && GetNodeOrNull<Node3D>("Anchor") is { } a)
            a.Position = new Vector3(Mathf.Wrap(a.Position.X + _move * (float)delta, -4f, 4f), 0, 0);
        if (_lone is not null)
        {
            _lone.Step(delta);
            if (_lone.IsFinished && _loop) StartLone(_lone.Simulation.Info);
        }
        else if (_loop && _id >> 24 == 0x33 && _player.EmitterCount == 0 && (_idle += delta) > 0.5)
        {
            _idle = 0;
            _player.Play(_id);
        }
        int particles = _lone?.Simulation.Count ?? _player.ParticleCount;
        _label.Text = $"{_label.GetMeta("what")}\nemitters {(_lone is null ? _player.EmitterCount : 1)}, particles {particles}";
    }
}
