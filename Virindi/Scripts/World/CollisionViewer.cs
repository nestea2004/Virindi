using System.Globalization;
using AcClient.Core.World;
using AcClient.Core.World.Movement;
using Godot;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>A scripted stop: landblock-local AC x/y, an optional start height, and whether to jump on arrival.</summary>
public readonly record struct Waypoint(System.Numerics.Vector2 At, float? Z = null, bool Jump = false);

/// <summary>
/// Development aid, no login needed: a capsule "player" with the real prediction and collision
/// walks a scripted path of landblock-local AC x,y waypoints (e.g. into a Holtburg building and up its
/// stairs), with collision shapes drawn; it walks, or runs with --run. Prints position, cell and ground contact twice a second.
/// </summary>
public partial class CollisionViewer : Node3D
{
    private readonly Main _main;
    private readonly int _x, _y;
    private readonly List<Waypoint> _path;
    private readonly PlayerMotion _motion;
    private Terrain _terrain = null!;
    private CollisionResolver _collision = null!;
    private MeshInstance3D _avatar = null!;
    private Camera3D _camera = null!;
    private Label _label = null!;
    private readonly bool _run = OS.GetCmdlineUserArgs().Contains("--run"); // walk unless "--run"
    private readonly bool _orbit = OS.GetCmdlineUserArgs().Contains("--orbit");
    private int _next = 1;
    private double _sincePrint, _time;

    /// <param name="path">Landblock-local AC x/y waypoints; the walk starts at the first.</param>
    public CollisionViewer(Main main, int landblockX, int landblockY, IEnumerable<Waypoint> path)
    {
        _main = main;
        _x = landblockX;
        _y = landblockY;
        _path = path.ToList();
        if (_path.Count == 0) _path.Add(new Waypoint(new System.Numerics.Vector2(96, 96)));
        _motion = new PlayerMotion { RunRate = 1.5f };
    }

    /// <summary>Parses "x,y", "x,y,z" (a start height) and "x,y,j" (jump there) waypoints; anything else is skipped.</summary>
    public static IEnumerable<Waypoint> ParsePath(IEnumerable<string> args)
    {
        static bool Num(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        foreach (var arg in args)
        {
            var parts = arg.Split(',');
            if (parts.Length is < 2 or > 3 || !Num(parts[0], out float x) || !Num(parts[1], out float y)) continue;
            var at = new System.Numerics.Vector2(x, y);
            if (parts.Length == 2) yield return new Waypoint(at);
            else if (parts[2] == "j") yield return new Waypoint(at, Jump: true);
            else if (Num(parts[2], out float z)) yield return new Waypoint(at, z);
        }
    }

    public override void _Ready()
    {
        AcSpace.Origin = new SysVector3(_x * 192f, _y * 192f, 0);
        _terrain = new Terrain(_main.Dats!, _main.Models!, _main.GroundTextures, _main.Cells);
        AddChild(_terrain);
        var started = DateTime.UtcNow;
        _terrain.LoadAround(_x, _y);
        var loaded = DateTime.UtcNow;
        for (int dx = -2; dx <= 2; dx++)
        for (int dy = -2; dy <= 2; dy++)
            _terrain.EnsureCollisionAround(_x + dx, _y + dy, neighbourBudget: 0);
        if (_terrain.CollisionBlockCount == 0 && _main.Cells is { } interiors)
        {
            // A dungeon-only landblock (no terrain): its cells, drawn and solid, on their own.
            if (interiors.Build(_x, _y) is { } drawn) AddChild(drawn);
            var body = CollisionCache.NewBody("Cells");
            interiors.AddCollision(body, _x, _y);
            AddChild(body);
        }
        var built = DateTime.UtcNow;
        int bodies = _terrain.FindChildren("*", nameof(StaticBody3D), owned: false).Count;
        int shapes = _terrain.FindChildren("*", nameof(CollisionShape3D), owned: false).Count;
        GD.Print($"collision: terrain {(loaded - started).TotalMilliseconds:0} ms, collision {(built - loaded).TotalMilliseconds:0} ms for " +
                 $"{_terrain.CollisionBlockCount} landblocks: {bodies} bodies, {shapes} shape instances, {_terrain.Collision.ShapeCount} distinct shapes");

        var start = _path[0].At;
        float z = _path[0].Z ?? _terrain.HeightAt(_x * 192f + start.X, _y * 192f + start.Y) ?? 0;
        float heading = _path.Count > 1 ? MathF.Atan2(_path[1].At.X - start.X, _path[1].At.Y - start.Y) : 0;
        var local = new SysVector3(start.X, start.Y, z);
        uint cell = _main.Cells is { } cells ? new AcClient.Core.Dat.Physics.CellLocator(cells.Library).Find(_x, _y, local) : 0;
        if (cell == 0) cell = OutdoorCells.CellId(_x, _y, start.X, start.Y);
        _motion.Reset(new Position(cell, local, OutdoorCells.RotationFor(heading)));

        AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.68f, 0.85f), AmbientLightColor = Colors.White, AmbientLightEnergy = 0.5f } });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -30, 0) });
        _collision = new CollisionResolver(this, _terrain);
        _avatar = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = _collision.Mover.Radius, Height = _collision.Mover.Height },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.4f, 0.2f) },
        };
        AddChild(_avatar);
        // "--orbit": the game's third-person camera (with its collision) instead of the fixed close one.
        _camera = _orbit ? new OrbitCamera() : new Camera3D { Far = 2000, Fov = 70 };
        AddChild(_camera);
        var layer = new CanvasLayer();
        _label = new Label { Position = new Vector2(16, 16), Modulate = Colors.Black };
        _label.AddThemeFontSizeOverride("font_size", 28);
        layer.AddChild(_label);
        AddChild(layer);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _time += delta;
        if (_time > 1.0) CollisionDebugView.Show(_terrain); // once the bodies exist

        _collision.Begin(_motion);
        _motion.Update(Autopilot(), dt);
        _collision.End(_motion, dt);
        if (_motion.Position is not { } p) return;

        var feet = AcSpace.ToGodot(p.Global) + new Vector3(0, _collision.VisualOffset, 0);
        _avatar.Position = feet + new Vector3(0, _collision.Mover.Height / 2, 0);
        float h = _motion.Heading;
        var back = new Vector3(-MathF.Sin(h), 0, MathF.Cos(h)); // Godot direction opposite the AC heading
        // Close behind and above, so the camera stays inside rooms.
        if (_camera is OrbitCamera orbit) { orbit.Target = feet; orbit.TargetHeading = h; }
        else _camera.LookAtFromPosition(feet + back * 2.6f + new Vector3(0, 2.1f, 0), feet + new Vector3(0, 1.0f, 0) - back * 2f, Vector3.Up);

        string text = $"cell 0x{p.Cell:X8}  {p.Local.X:0.0} {p.Local.Y:0.0} z {p.Local.Z:0.00}  {(_motion.OnGround ? "ground" : "air")}  wp {_next}/{_path.Count}" +
                      (_orbit ? $"  cam {_camera.GlobalPosition.DistanceTo(feet + new Vector3(0, 1.6f, 0)):0.00} m" : "");
        _label.Text = text;
        if ((_sincePrint += delta) >= 0.5) { _sincePrint = 0; GD.Print($"t {_time:0.0} {text}"); }
    }

    /// <summary>Turns toward the next waypoint and runs when roughly facing it.</summary>
    private MovementInput Autopilot()
    {
        if (_next >= _path.Count || _motion.Position is not { } p) return MovementInput.None;
        var target = _path[_next].At;
        var to = new System.Numerics.Vector2(target.X - p.Local.X, target.Y - p.Local.Y);
        if (to.Length() < 0.6f)
        {
            bool jump = _path[_next++].Jump && _motion.OnGround;
            return new MovementInput(Forward: jump ? 1 : 0, Walk: !_run, Jump: jump);
        }
        float error = MathF.Atan2(to.X, to.Y) - _motion.Heading;
        error = MathF.Atan2(MathF.Sin(error), MathF.Cos(error));
        int turn = error > 0.08f ? 1 : error < -0.08f ? -1 : 0;
        int forward = MathF.Abs(error) < 0.6f ? 1 : 0;
        return new MovementInput(Forward: forward, Turn: turn, Walk: !_run);
    }
}
