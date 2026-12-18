using AcClient.Core.Dat;
using Godot;

namespace Virindi.World;

/// <summary>
/// Development aid: the indoor cells of one landblock (a dungeon, or a town's building interiors)
/// seen from above, no login needed. Cell walls and ceilings are single-sided and face inward, so
/// from outside they cull away and the rooms show through.
/// </summary>
public partial class DungeonViewer : Node3D
{
    private readonly DatCollection _dats;
    private readonly ModelCache _models;
    private readonly TextureCache _textures;
    private readonly int _x, _y;

    private readonly Main? _main;

    public DungeonViewer(Main main, int landblockX, int landblockY)
        : this(main.Dats!, main.Models!, main.Textures!, landblockX, landblockY) => _main = main;

    public DungeonViewer(DatCollection dats, ModelCache models, TextureCache textures, int landblockX, int landblockY)
    {
        _dats = dats;
        _models = models;
        _textures = textures;
        _x = landblockX;
        _y = landblockY;
    }

    /// <summary>Also draw the landblock's outdoor building shells (to check interiors line up).</summary>
    public bool ShowShells { get; init; }

    /// <summary>Camera elevation in degrees above the horizon.</summary>
    public float Elevation { get; init; } = 60f;

    /// <summary>Dev: look from inside the largest room, at about head height, instead of from above.</summary>
    public bool Inside { get; init; }

    public override void _Ready()
    {
        // Dev: "--world" shows the cells as the game does (the real Terrain, sky, sun and
        // shadows) instead of on their own; use with --eye (allow ~40 frames for it to load).
        if (_main is not null && OS.GetCmdlineUserArgs().Contains("--world")) { ReadyWorld(_main); return; }
        // Dev: "--holes" paints the background magenta so missing faces stand out from shadow.
        // Ambient light is a fixed colour, not the (near-black) background: faces turned from the
        // light would otherwise go as dark as the background and pass for holes.
        bool holes = OS.GetCmdlineUserArgs().Contains("--holes");
        AddChild(new WorldEnvironment { Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = holes ? new Color(1f, 0f, 1f) : new Color(0.08f, 0.08f, 0.1f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, AmbientLightEnergy = 0.5f,
        } });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-60, -30, 0) });

        var cells = new CellBuilder(_dats, _models, _textures).Build(_x, _y);
        if (cells is null)
        {
            GD.PushWarning($"Landblock {_x:X2}{_y:X2} has no indoor cells.");
            cells = new Node3D();
        }
        AddChild(cells);
        if (ShowShells) AddShells();

        var bounds = BoundsOf(cells) ?? new Aabb(new Vector3(0, 0, -192), new Vector3(192, 1, 192));
        float extent = Mathf.Max(bounds.Size.Length(), 10f);
        var centre = bounds.GetCenter();
        float pitch = Mathf.DegToRad(Elevation);
        var offset = new Vector3(0, Mathf.Sin(pitch), Mathf.Cos(pitch)) * extent * 0.7f;
        var camera = new Camera3D { Far = extent * 4 + 100, Fov = 55 };
        AddChild(camera);
        camera.LookAtFromPosition(centre + offset, centre, Vector3.Up);
        if (Inside)
        {
            Aabb best = default;
            foreach (var m in cells.GetChildren().OfType<MeshInstance3D>())
            {
                if (!m.Name.ToString().StartsWith("Cell")) continue;
                var box = m.GlobalTransform * m.GetAabb();
                if (box.Size.X * box.Size.Z > best.Size.X * best.Size.Z) best = box;
            }
            var eye = best.GetCenter() with { Y = best.Position.Y + 2.5f };
            var ahead = best.Size.X > best.Size.Z ? new Vector3(best.Size.X * 0.45f, 0, 0) : new Vector3(0, 0, -best.Size.Z * 0.45f);
            camera.LookAtFromPosition(eye, eye + ahead + new Vector3(0, OS.GetCmdlineUserArgs().Contains("--up") ? 6 : 0, 0), Vector3.Up);
            GD.Print($"Inside room {best}");
        }
        // Dev: "--eye 12.3 -28.5 2 90": look from a landblock-local AC position (x east, y north,
        // z up) at a heading in degrees (0 = north, 90 = east), optionally then a pitch in degrees
        // (positive looks up; default slightly down).
        var args = OS.GetCmdlineUserArgs();
        int eyeAt = Array.IndexOf(args, "--eye");
        if (eyeAt >= 0 && eyeAt + 4 < args.Length)
        {
            float F(int i) => float.Parse(args[eyeAt + i], System.Globalization.CultureInfo.InvariantCulture);
            var eye = new Vector3(F(1), F(3), -F(2));
            float heading = Mathf.DegToRad(F(4));
            float pitch2 = eyeAt + 5 < args.Length && float.TryParse(args[eyeAt + 5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float p)
                ? Mathf.Tan(Mathf.DegToRad(p)) : -0.15f;
            var ahead = new Vector3(Mathf.Sin(heading), pitch2, -Mathf.Cos(heading));
            camera.Fov = 70;
            camera.Near = 0.05f;
            camera.LookAtFromPosition(eye, eye + ahead, Vector3.Up);
        }
        GD.Print($"Dungeon view {_x:X2}{_y:X2}: {cells.GetChildCount()} nodes, bounds {bounds}");
    }

    private void ReadyWorld(Main main)
    {
        AcSpace.Origin = new System.Numerics.Vector3(_x * 192f + 96f, _y * 192f + 96f, 0);
        var terrain = new Terrain(main.Dats!, main.Models!, main.GroundTextures, main.Cells);
        AddChild(terrain);
        terrain.LoadAround(_x, _y);
        AddChild(new SkyController(main, null) { ShadowDistance = 200f });
        var camera = new Camera3D { Far = 2000, Near = 0.05f, Fov = 70 };
        AddChild(camera);
        var args = OS.GetCmdlineUserArgs();
        int eyeAt = Array.IndexOf(args, "--eye");
        if (eyeAt < 0 || eyeAt + 4 >= args.Length) { GD.PushWarning("--world needs --eye x y z heading [pitch]"); return; }
        float F(int i) => float.Parse(args[eyeAt + i], System.Globalization.CultureInfo.InvariantCulture);
        var eye = AcSpace.ToGodot(new System.Numerics.Vector3(_x * 192f + F(1), _y * 192f + F(2), F(3) + CellBuilder.FloorLift));
        float heading = Mathf.DegToRad(F(4));
        float pitch = eyeAt + 5 < args.Length && float.TryParse(args[eyeAt + 5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float p)
            ? Mathf.Tan(Mathf.DegToRad(p)) : -0.15f;
        camera.LookAtFromPosition(eye, eye + new Vector3(Mathf.Sin(heading), pitch, -Mathf.Cos(heading)), Vector3.Up);
    }

    private void AddShells()
    {
        if (_dats.GetLandblockInfo(_x, _y) is not { } info) return;
        foreach (var placed in info.Buildings)
        {
            if (_models.Get(placed.ModelId) is not { } mesh) continue;
            var o = placed.Origin;
            var q = placed.Orientation;
            AddChild(new MeshInstance3D
            {
                Mesh = mesh,
                Position = new Vector3(o.X, o.Z, -o.Y),
                Quaternion = new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized(),
            });
        }
    }

    private static Aabb? BoundsOf(Node3D root)
    {
        Aabb? total = null;
        foreach (var child in root.GetChildren())
        {
            if (child is not MeshInstance3D { Mesh: { } mesh } instance) continue;
            var box = instance.Transform * mesh.GetAabb();
            total = total is { } t ? t.Merge(box) : box;
        }
        return total;
    }
}
