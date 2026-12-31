using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using Godot;

namespace Virindi.World;

/// <summary>
/// Development aid: one dat model on a turntable, lit, with its id on screen. Drawn through
/// <see cref="ObjectMarker"/>, so it animates and can be re-coloured like objects in the world.
/// Extra options after "--": "--motion 44000007" plays a motion (hex), "--mtable 09000001" picks
/// the motion table, "--palette 0400xxxx" swaps the whole palette of indexed textures,
/// "--still" stops the turntable, "--then 4000000B" switches to a second motion after a second
/// (to watch a transition, e.g. a door swinging open from 4000000C). "--cast 1000006F" stands in
/// the magic stance and repeats that spell gesture, with its particle effects. "--shot file.png"
/// saves a frame and quits.
/// </summary>
public partial class ModelViewer : Node3D
{
    private readonly Main _main;
    private readonly uint _id;
    private Node3D _turntable = null!;
    private bool _spin = true;
    private ObjectMarker? _marker;
    private uint _then;
    private double _thenIn = 1.0;
    private uint _cast;
    private double _castIn = 0.5;
    private ushort _castStamp;
    private uint _effectType, _effectTable;
    private double _effectIn = 0.3;
    private Virindi.Effects.EffectResources? _resources;

    public ModelViewer(Main main, uint id)
    {
        _main = main;
        _id = id;
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        uint Hex(string name, uint fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? Convert.ToUInt32(args[i + 1], 16) : fallback;
        }
        // "--sounds": plays the model's animation sounds and says each ("--model 020000CE --motion 4000000C --then 4000000B" opens a door).
        if (args.Contains("--sounds") && _main.Dats?.Portal is { } portal)
            AddChild(new Virindi.Audio.AudioManager(new AcClient.Core.Dat.Sound.SoundLibrary(portal), _main.Models!.Library.GetSetup) { Tell = true });
        uint motion = Hex("--motion", 0), palette = Hex("--palette", 0);
        // Humans get their motion table from the server; default to the human one for them.
        uint table = Hex("--mtable", _id is 0x02000001 or 0x0200004E ? 0x09000001u : 0);
        _spin = Array.IndexOf(args, "--still") < 0;

        AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.16f, 0.17f, 0.2f), AmbientLightColor = Colors.White, AmbientLightEnergy = 0.5f } });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-40, 30, 0) });

        _turntable = new Node3D();
        AddChild(_turntable);

        var obj = new WorldObject(args.Contains("--player") ? 0x50000001u : 0x80000001u) { Name = "viewer", SetupId = _id, MotionTableId = table };
        if (args.Contains("--creature")) obj.Type = ItemType.Creature;
        if (args.Contains("--armor")) obj.Type = ItemType.Armor; // lying loose, so with its inside drawn
        if (palette != 0)
            obj.Appearance = new ObjDesc { PaletteBase = palette, SubPalettes = [new SubPalette(palette, 0, 0)] };
        // "--look file": dressed as an ObjDesc saved as base64.
        if (Array.IndexOf(args, "--look") is >= 0 and var look && look + 1 < args.Length)
        {
            var reader = new AcClient.Core.Net.PacketReader(Convert.FromBase64String(System.IO.File.ReadAllText(args[look + 1])));
            obj.Appearance = ObjDesc.Read(ref reader);
        }
        // "--see 0.5" makes it see-through, "--turn 2" spins it (radians a second), as the server can;
        // "--act 1000011E" acts a gesture out once with its effects (this one fades the body out);
        // "--player" makes it a player.
        float Number(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture) : 0f;
        obj.Translucency = Number("--see");
        obj.Omega = new System.Numerics.Vector3(0, 0, Number("--turn"));
        uint act = Hex("--act", 0);
        // "--lifestone": drawn as one in the world, with its glow, on a patch of ground.
        bool lifestone = args.Contains("--lifestone");
        if (lifestone)
        {
            obj.Type = ItemType.LifeStone;
            AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(30, 30) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.27f, 0.22f) } });
        }
        _cast = Hex("--cast", 0);
        _effectType = Hex("--effect-type", 0);
        _effectTable = Hex("--table", 0x340000C9);
        var effects = _cast != 0 || _effectType != 0 || act != 0 || lifestone ? Virindi.Effects.EffectResources.For(_main.Dats!, _main.Models!) : null;
        var marker = new ObjectMarker(obj, false, _main.Models!, effects);
        _resources = effects;
        _turntable.AddChild(marker);
        if (_cast != 0) marker.SetMotion(MotionState.Idle with { Stance = 0x80000049 });
        else if (motion != 0) marker.SetMotion(MotionState.Idle with { ForwardCommand = motion, ForwardSpeed = 1f });
        _marker = marker;
        // "--turn-to 90": told to face that heading, as an NPC is when used; prints what it plays each half second.
        if (args.Contains("--turn-to"))
        {
            marker.SetMotion(MotionState.Idle);
            marker.SetMotion(MotionState.Idle with { TurnCommand = AcClient.Core.Messages.MotionCommands.TurnRight, TurnsTo = true });
            marker.FaceHeading(Mathf.DegToRad(Number("--turn-to")));
            var told = new Godot.Timer { WaitTime = 0.5, Autostart = true };
            told.Timeout += () => GD.Print($"turn check: heading {-marker.RotationDegrees.Y:0}, playing {marker.PlayingMotion:X8}");
            AddChild(told);
        }
        if (act != 0) marker.ActGesture(act);
        _then = Hex("--then", 0);
        // "--hold 0200xxxx --at 2": another model held in a hand (1 right, 2 left, 3 shield),
        // "--placement N" choosing its layout, to check held weapons line up.
        if (Hex("--hold", 0) is var held and not 0)
        {
            uint at = Hex("--at", 1), placement = Hex("--placement", 0);
            var item = new WorldObject(0x80000002) { Name = "held", SetupId = held, WielderId = obj.Guid, ParentLocation = at, PlacementId = placement == 0 ? null : placement };
            var itemMarker = new ObjectMarker(item, false, _main.Models!);
            if (!marker.Hold(itemMarker, at)) { GD.PrintErr($"no holding location {at}"); itemMarker.QueueFree(); }
        }

        var label = new Label { Text = $"0x{_id:X8}" + (table != 0 ? $"  table 0x{table:X8}" : "") + (motion != 0 ? $"  motion 0x{motion:X8}" : "") + (palette != 0 ? $"  palette 0x{palette:X8}" : ""), Position = new Vector2(16, 16) };
        var layer = new CanvasLayer();
        layer.AddChild(label);
        AddChild(layer);

        float height = Math.Max(marker.PickHeight, 0.5f);
        var centre = new Vector3(0, height * 0.5f, 0);
        var camera = new Camera3D { Fov = 40 };
        AddChild(camera);
        // "--target": show the target indicator on the model, seen from above as in play.
        if (OS.GetCmdlineUserArgs().Contains("--target"))
        {
            var ring = new TargetIndicator();
            AddChild(ring);
            ring.SetTarget(marker);
            camera.LookAtFromPosition(centre + new Vector3(0, height * 1.5f, height * 3.4f), centre + new Vector3(0, height * 0.15f, 0), Vector3.Up);
            return;
        }
        camera.LookAtFromPosition(centre + new Vector3(0, height * 0.3f, height * 2.2f), centre, Vector3.Up);
        // "--front": from the front and close to, level with the waist.
        if (args.Contains("--front"))
        {
            _turntable.RotateY(Mathf.Pi);
            camera.LookAtFromPosition(centre + new Vector3(0, height * 0.12f, height * 0.75f), centre + new Vector3(0, height * 0.08f, 0), Vector3.Up);
        }
        // "--surfaces": print each part's surfaces (flags, translucency, luminosity, diffuse).
        if (args.Contains("--surfaces") && _main.Models!.Textures is { } textures)
        {
            var setup = _id >> 24 == 0x02 ? _main.Models.Library.GetSetup(_id) : null;
            foreach (uint part in setup?.Parts ?? [_id])
                foreach (var sub in _main.Models.Library.GetGfxObj(part)?.Submeshes ?? [])
                    if (textures.Library.GetSurfaceInfo(sub.SurfaceId) is { } info)
                    {
                        GD.Print($"part 0x{part:X8} surface 0x{sub.SurfaceId:X8}: {info.Flags} colour 0x{info.ColorArgb:X8} texture 0x{info.TextureId:X8} translucency {info.Translucency:0.###} luminosity {info.Luminosity:0.###} diffuse {info.Diffuse:0.###}, {sub.TriangleCount} triangles");
                        if (textures.Library.GetSurface(sub.SurfaceId) is { } image)
                        {
                            double r = 0, g = 0, b = 0, a = 0; int n = image.Pixels.Length / 4;
                            for (int i = 0; i < image.Pixels.Length; i += 4) { r += image.Pixels[i]; g += image.Pixels[i + 1]; b += image.Pixels[i + 2]; a += image.Pixels[i + 3]; }
                            GD.Print($"  texture {image.Width}x{image.Height}, average rgba {r / n:0} {g / n:0} {b / n:0} {a / n:0}");
                            if (textures.Library.ResolveRenderSurfaceId(info.TextureId) is uint rs && textures.Library.GetRenderSurface(rs) is { } tex)
                                GD.Print($"  render surface 0x{rs:X8}: {tex.Format}, default palette 0x{tex.DefaultPaletteId:X8}, surface palette 0x{info.PaletteId:X8}");
                        }
                    }
        }
        // "--shot file.png": save a frame after a moment, and quit.
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(Array.IndexOf(args, "--shot-at") is >= 0 and var sa && sa + 1 < args.Length ? double.Parse(args[sa + 1], System.Globalization.CultureInfo.InvariantCulture) : 2.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
    }

    public override void _Process(double delta)
    {
        if (_spin) _turntable.RotateY((float)delta * 0.6f);
        // "--effect-type 1E [--table 340000C9]": an effect played the way the server's PlayEffect plays it.
        if (_effectType != 0 && _marker is not null && _resources is not null && (_effectIn -= delta) <= 0)
        {
            _marker.EnsureEffects(_resources).PlayType(_effectTable, _effectType, 1f);
            _effectIn = 4.0;
        }
        if (_cast != 0 && _marker is not null && (_castIn -= delta) <= 0)
        {
            // The way ACE sends a cast: the gesture as an action over the magic stance.
            _marker.PlayActions(MotionState.Idle with { Stance = 0x80000049, Actions = [new MotionAction(_cast, ++_castStamp, 1f)] });
            _castIn = 3.0;
        }
        if (_then != 0 && (_thenIn -= delta) <= 0)
        {
            _marker?.SetMotion(MotionState.Idle with { ForwardCommand = _then, ForwardSpeed = 1f });
            _then = 0;
        }
    }
}
