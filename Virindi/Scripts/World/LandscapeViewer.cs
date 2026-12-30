using System.Globalization;
using Godot;

namespace Virindi.World;

/// <summary>
/// Development aid: the terrain around one landblock seen from above, no login needed.
/// Extra arguments after <c>--landscape XXYY</c>: <c>--time 0.5</c> (time of day, 0..1),
/// <c>--sky 3</c> (day group), and <c>--heading 90 --pitch 10</c> (and optionally <c>--x 40 --y 60 --up 2</c>) (degrees: look from the
/// landblock's centre toward a compass heading instead of down at it, for viewing the sky).
/// <c>--lighting Classic|Enhanced|Ultra</c> shows that level without changing the setting;
/// <c>--game-shadows</c> has the sun follow the Shadows setting, as in play;
/// <c>--later s</c> takes a second picture with the sun moved on that many seconds;
/// <c>--shot file.png</c> saves a frame once the ground has loaded, and quits.
/// </summary>
public partial class LandscapeViewer : Node3D
{
    private readonly Main _main;
    private SkyController? _sky;
    private readonly int _x, _y;

    public LandscapeViewer(Main main, int landblockX, int landblockY)
    {
        _main = main;
        _x = landblockX;
        _y = landblockY;
    }

    public override void _Ready()
    {
        AcSpace.Origin = new System.Numerics.Vector3(_x * 192f + 96f, _y * 192f + 96f, 0);
        var terrain = new Terrain(_main.Dats!, _main.Models!, _main.GroundTextures, _main.Cells);
        AddChild(terrain);
        terrain.LoadAround(_x, _y);
        float ground = terrain.HeightAt(AcSpace.Origin.X, AcSpace.Origin.Y) ?? 0;

        var args = OS.GetCmdlineUserArgs();
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            double waited = 0;
            var timer = new Godot.Timer { WaitTime = 0.5, Autostart = true };
            timer.Timeout += () =>
            {
                waited += 0.5;
                if (terrain.PendingBlocks > 0 && waited < 40) return;
                timer.Stop();
                // A few more seconds for the bounce light and the shafts to settle.
                GetTree().CreateTimer(4.0).Timeout += () =>
                {
                    terrain.ReportRendering();
                    GetViewport().GetTexture().GetImage().SavePng(file);
                    if (Arg(args, "--later") is not double later || _sky is null) { GetTree().Quit(); return; }
                    // The same view with the sun moved on by some seconds of play: what crawls between the two.
                    _sky.FixedDayFraction += later / 7620;
                    GetTree().CreateTimer(1.0).Timeout += () =>
                    {
                        GetViewport().GetTexture().GetImage().SavePng(file.Replace(".png", "-later.png"));
                        GetTree().Quit();
                    };
                };
            };
            AddChild(timer);
        }
        var sky = new SkyController(_main, null) { ShadowDistance = 400f, UseShadowSetting = args.Contains("--game-shadows") };
        if (Arg(args, "--time") is double time) sky.FixedDayFraction = time;
        if (Arg(args, "--sky") is double group) sky.FixedDayGroup = (int)group;
        AddChild(sky);
        _sky = sky;

        var camera = new Camera3D { Far = 2000 };
        AddChild(camera);
        if (Arg(args, "--heading") is double heading)
        {
            // Stand at the centre, eye a few metres up, looking toward the heading.
            float h = Mathf.DegToRad((float)heading), p = Mathf.DegToRad((float)(Arg(args, "--pitch") ?? 10));
            // --x / --y: landblock-local metres (0..192) to stand at; --up: eye height above the ground.
            float lx = (float)(Arg(args, "--x") ?? 96), ly = (float)(Arg(args, "--y") ?? 96);
            float g = terrain.HeightAt(_x * 192f + lx, _y * 192f + ly) ?? ground;
            var eye = new Vector3(lx - 96, g + (float)(Arg(args, "--up") ?? 12), -(ly - 96));
            var look = new Vector3(Mathf.Sin(h) * Mathf.Cos(p), Mathf.Sin(p), -Mathf.Cos(h) * Mathf.Cos(p));
            camera.LookAtFromPosition(eye, eye + look, Mathf.Abs(look.Y) > 0.99f ? Vector3.Back : Vector3.Up);
            // "--stand 0x02…": that model on the ground "--ahead" metres off (5 without), and its shadow.
            int stand = Array.IndexOf(args, "--stand");
            if (stand >= 0 && _main.Models!.Get(Convert.ToUInt32(args[stand + 1], 16)) is { } figure)
            {
                var at = eye + new Vector3(look.X, 0, look.Z).Normalized() * (float)(Arg(args, "--ahead") ?? 5);
                at.Y = terrain.HeightAt(_x * 192f + 96 + at.X, _y * 192f + 96 - at.Z) ?? g;
                AddChild(new MeshInstance3D { Mesh = figure, Position = at });
            }
            // "--held 0x02…": an object with its default effect, 2 m ahead (a wand's glow in this light).
            int held = Array.IndexOf(args, "--held");
            if (held >= 0 && _main.Models!.Library.GetSetup(Convert.ToUInt32(args[held + 1], 16)) is { } setup)
            {
                var item = new Node3D { Position = eye + look.Normalized() * 2.2f };
                AddChild(item);
                if (_main.Models!.Get(setup.Id) is { } mesh) item.AddChild(new MeshInstance3D { Mesh = mesh });
                var effects = new Effects.EffectPlayer(Effects.EffectResources.For(_main.Dats!, _main.Models!), Effects.EffectPlayer.RestPose(setup));
                item.AddChild(effects);
                effects.Play(setup.DefaultScript);
            }
        }
        else
        {
            camera.LookAtFromPosition(new Vector3(0, ground + 90, 160), new Vector3(0, ground, 0), Vector3.Up);
        }
    }

    private static double? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length && double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }
}
