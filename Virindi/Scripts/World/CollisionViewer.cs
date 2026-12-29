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
/// "--crowd" surrounds the player with four creature-sized body cylinders that keep walking into
/// them; the print adds "drift", how far the player was moved while not moving themselves (should
/// stay 0: bodies block, never push). "--crowd-legacy" puts the bodies back on the player's
/// collision mask, as before, to show the old shove.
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
    private readonly bool _crowdLegacy = OS.GetCmdlineUserArgs().Contains("--crowd-legacy");
    private readonly bool _crowd = OS.GetCmdlineUserArgs().Any(a => a is "--crowd" or "--crowd-legacy");
    private readonly List<(Node3D Body, Vector3 Side)> _crowdBodies = new();
    private Vector3? _idleFrom;
    private float _drift;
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
        if (_crowd) MakeCrowd(AcSpace.ToGodot(_motion.Position!.Value.Global));
        // "--orbit": the game's third-person camera (with its collision) instead of the fixed close one.
        _camera = _orbit ? new OrbitCamera() : new Camera3D { Far = 2000, Fov = 70 };
        AddChild(_camera);
        var layer = new CanvasLayer();
        _label = new Label { Position = new Vector2(16, 16), Modulate = Colors.Black };
        _label.AddThemeFontSizeOverride("font_size", 28);
        layer.AddChild(_label);
        AddChild(layer);
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--drop-check") is >= 0 and var drop) CheckDrops(args[(drop + 1)..]);
        if (Array.IndexOf(args, "--chase") is >= 0 and var chase && ParsePath([args[chase + 1]]).FirstOrDefault() is var pack)
        {
            _avatar.Visible = false;
            SysVector3 Ground(SysVector3 at)
            {
                var space = GetWorld3D().DirectSpaceState;
                var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(AcSpace.ToGodot(new SysVector3(_x * 192f + at.X, _y * 192f + at.Y, at.Z + 1.5f)),
                    AcSpace.ToGodot(new SysVector3(_x * 192f + at.X, _y * 192f + at.Y, at.Z - 4)), CollisionCache.WorldLayer));
                return hit.Count > 0 ? at with { Z = hit["position"].AsVector3().Y } : at;
            }
            GetTree().CreateTimer(1).Timeout += () => AddChild(new ChaseCheck(_main, _x, _y, local, new SysVector3(pack.At.X, pack.At.Y, pack.Z ?? _terrain.HeightAt(_x * 192f + pack.At.X, _y * 192f + pack.At.Y) ?? local.Z), Ground));
        }
    }

    /// <summary>
    /// "--edge-check": walks 5 s in 12 directions from every high floor of the landblock (4 m or
    /// more above the ground), then from the ground (or a dungeon's rooms), with and without
    /// <see cref="CollisionMover.EdgeSlide"/>. Prints how many walks ended in a fall, and how many
    /// the edge rule stopped short though walking on would not have been one (should be about 0).
    /// </summary>
    private void CheckEdges()
    {
        var space = GetWorld3D().DirectSpaceState;
        List<SysVector3> high = new(), low = new();
        void Look(List<SysVector3> into, float x, float y, float top, float bottom)
        {
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(AcSpace.ToGodot(new SysVector3(_x * 192f + x, _y * 192f + y, top)),
                AcSpace.ToGodot(new SysVector3(_x * 192f + x, _y * 192f + y, bottom)), CollisionCache.WorldLayer));
            if (hit.Count == 0 || hit["normal"].AsVector3().Y <= 0.95f) return;
            var at = new SysVector3(x, y, hit["position"].AsVector3().Y + 0.02f);
            // In a dungeon, only floors inside a room: not the outside of one, over another.
            if (_terrain.IsDungeon(_x, _y) && new AcClient.Core.Dat.Physics.CellLocator(_main.Cells!.Library).Find(_x, _y, at) == 0) return;
            into.Add(at);
        }
        if (_terrain.IsDungeon(_x, _y))
            foreach (var (cell, _) in _main.Cells!.Library.GetCells(_x, _y)) Look(low, cell.Frame.Origin.X, cell.Frame.Origin.Y, cell.Frame.Origin.Z + 1.5f, cell.Frame.Origin.Z - 3);
        else
            for (float x = 3; x < 192; x += 6)
                for (float y = 3; y < 192; y += 6)
                {
                    float ground = _terrain.HeightAt(_x * 192f + x, _y * 192f + y) ?? 0;
                    Look(high, x, y, ground + 60, ground + 4);
                    Look(low, x, y, ground + 1.5f, ground - 1);
                }
        CheckEdges("high floors", high);
        CheckEdges("low floors", low);
    }

    private void CheckEdges(string what, List<SysVector3> all)
    {
        var starts = all.Where((_, i) => i % Math.Max(1, all.Count / 25) == 0).ToList();
        int walks = 0, fallsBefore = 0, falls = 0, stopped = 0, shown = 0;
        double before = 0, after = 0;
        foreach (var start in starts)
            for (int d = 0; d < 12; d++)
            {
                _collision.Mover.EdgeSlide = false;
                var (free, fellFree, _) = Walk(start, d * MathF.Tau / 12);
                _collision.Mover.EdgeSlide = true;
                var (kept, fell, end) = Walk(start, d * MathF.Tau / 12);
                walks++;
                if (fellFree) fallsBefore++;
                if (fell && ++falls <= 10) GD.Print($"  fell: from {start} heading {d * 30}, {_leftAt}");
                before += free;
                after += kept;
                if (!fellFree && kept < free - 1.5f && ++stopped > 0 && shown++ < 12)
                    GD.Print($"  stopped short: from {start} heading {d * 30}: {kept:0.0} of {free:0.0} m, at {end}");
            }
        GD.Print($"{what}: {starts.Count} starts, {walks} walks; falls {fallsBefore} without the edge rule, {falls} with it; stopped short {stopped}; {before / Math.Max(1, walks):0.0} and {after / Math.Max(1, walks):0.0} m walked");
    }

    private readonly List<(ObjectMarker Marker, SysVector3 From)> _dropped = new();

    /// <summary>
    /// "--drop-check setup x y z [across]": lets loose items (that model) go in a row of five along y and three
    /// deep along x, <c>across</c> metres apart, from landblock-local x y z, and prints where each
    /// landed after 3 s, over what the solid world has there. With --shot, a picture of them.
    /// </summary>
    private async void CheckDrops(string[] args)
    {
        float F(int i) => float.Parse(args[i], CultureInfo.InvariantCulture);
        uint setup = Convert.ToUInt32(args[0], 16);
        float apart = args.Length > 4 && float.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float a) ? a : 0.25f;
        for (int i = 0; i < 15; i++)
        {
            var local = new SysVector3(F(1) + (i / 5 - 1) * apart, F(2) + (i % 5 - 2) * apart, F(3));
            uint room = _main.Cells is { } cells ? new AcClient.Core.Dat.Physics.CellLocator(cells.Library).Find(_x, _y, local) : 0;
            var item = new WorldObject(0x80000100 + (uint)i)
            {
                Name = "Dropped", SetupId = setup, Type = ItemType.Misc,
                PhysicsState = AcClient.Core.World.Interaction.PhysicsState.Gravity | AcClient.Core.World.Interaction.PhysicsState.Ethereal,
                Position = new Position(room != 0 ? room : OutdoorCells.CellId(_x, _y, local.X, local.Y), local, System.Numerics.Quaternion.Identity),
            };
            var marker = new ObjectMarker(item, false, _main.Models!);
            AddChild(marker);
            marker.LetFall((x, y) => _terrain.HasCollision(x, y, 3));
            marker.Sync();
            _dropped.Add((marker, local));
        }
        _avatar.Visible = false;
        await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
        foreach (var (marker, from) in _dropped)
        {
            var bounds = marker.LocalBounds() ?? default;
            float bottom = marker.GlobalPosition.Y + bounds.Position.Y;
            GD.Print($"drop: from {from.X:0.00} {from.Y:0.00} {from.Z:0.00}, bottom now {bottom:0.000}, fell {from.Z - marker.GlobalPosition.Y:0.000}, landed {marker.GetNode<ItemFall>("Fall").Landed}, size {bounds.Size}");
        }
        int shot = Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot");
        if (shot >= 0)
        {
            var at = AcSpace.ToGodot(new SysVector3(_x * 192f + F(1), _y * 192f + F(2), F(3)));
            _camera.LookAtFromPosition(at + new Vector3(2.0f, 0.7f, 1.2f), at + Vector3.Down * 0.4f, Vector3.Up);
            SetProcess(false);
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(OS.GetCmdlineUserArgs()[shot + 1]);
        }
        GetTree().Quit();
    }

    private string _leftAt = "";

    private (float Far, bool Fell, SysVector3 End) Walk(SysVector3 start, float heading)
    {
        uint cell = _main.Cells is { } cells ? new AcClient.Core.Dat.Physics.CellLocator(cells.Library).Find(_x, _y, start) : 0;
        _motion.Reset(new Position(cell != 0 ? cell : OutdoorCells.CellId(_x, _y, start.X, start.Y), start, OutdoorCells.RotationFor(heading)));
        _leftAt = "";
        float ground = start.Z;
        bool fell = false;
        for (int i = 0; i < 150; i++)
        {
            _collision.Begin(_motion);
            _motion.Update(new MovementInput { Forward = 1 }, 1 / 30f);
            _collision.End(_motion, 1 / 30f);
            float z = _motion.Position!.Value.Global.Z;
            if (_motion.OnGround) { ground = z; if (!fell) _leftAt = ""; }
            else if (_leftAt == "") _leftAt = $"off the ground at {_motion.Position!.Value.Local} after {i} steps, cell {_motion.Position!.Value.Cell:X8}";
            else if (ground - z > 1.6f) fell = true;
        }
        var end = _motion.Position!.Value.Global - new SysVector3(_x * 192f, _y * 192f, 0);
        return (new System.Numerics.Vector2(end.X - start.X, end.Y - start.Y).Length(), fell, end);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _time += delta;
        if (_time > 1.0 && _dropped.Count == 0) CollisionDebugView.Show(_terrain); // once the bodies exist

        if (_time > 1.0 && OS.GetCmdlineUserArgs().Contains("--edge-check")) { CheckEdges(); GetTree().Quit(); return; }
        if (_motion.Position is { } before) MoveCrowd(AcSpace.ToGodot(before.Global), dt);
        var input = Autopilot();
        _collision.Begin(_motion);
        _motion.Update(input, dt);
        _collision.End(_motion, dt);
        if (_motion.Position is not { } p) return;
        if (_crowd) MeasureDrift(AcSpace.ToGodot(p.Global), input.IsIdle && _motion.OnGround);

        var feet = AcSpace.ToGodot(p.Global) + new Vector3(0, _collision.VisualOffset, 0);
        _avatar.Position = feet + new Vector3(0, _collision.Mover.Height / 2, 0);
        float h = _motion.Heading;
        var back = new Vector3(-MathF.Sin(h), 0, MathF.Cos(h)); // Godot direction opposite the AC heading
        // Close behind and above, so the camera stays inside rooms.
        if (_camera is OrbitCamera orbit) { orbit.Target = feet; orbit.TargetHeading = h; }
        else _camera.LookAtFromPosition(feet + back * 2.6f + new Vector3(0, 2.1f, 0), feet + new Vector3(0, 1.0f, 0) - back * 2f, Vector3.Up);

        string text = $"cell 0x{p.Cell:X8}  {p.Local.X:0.0} {p.Local.Y:0.0} z {p.Local.Z:0.00}  {(_motion.OnGround ? "ground" : "air")}  wp {_next}/{_path.Count}" +
                      (_crowd ? $"  drift {_drift:0.000} m" : "") +
                      (_orbit ? $"  cam {_camera.GlobalPosition.DistanceTo(feet + new Vector3(0, 1.6f, 0)):0.00} m" : "");
        _label.Text = text;
        if ((_sincePrint += delta) >= 0.5) { _sincePrint = 0; GD.Print($"t {_time:0.0} {text}"); }
    }

    /// <summary>Four 0.5 m by 1.8 m bodies (a human-sized creature) two metres off the player on each side.</summary>
    private void MakeCrowd(Vector3 feet)
    {
        if (_crowdLegacy)
        {
            _collision.Mover.Body.CollisionMask |= CollisionCache.ObstacleLayer;
            _collision.Mover.ObstacleMask = 0;
        }
        foreach (var side in new[] { Vector3.Right, Vector3.Left, Vector3.Forward, Vector3.Back })
        {
            var holder = new Node3D { Name = "Creature", Position = feet + side * 2 };
            holder.AddChild(CollisionCache.NewObstacleBody(0.5f, 1.8f, out _));
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1.8f },
                Position = new Vector3(0, 0.9f, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.8f, 0.3f) },
            });
            AddChild(holder);
            _crowdBodies.Add((holder, side));
        }
    }

    /// <summary>Each body walks (3 m/s) to a spot 0.2 m off the player's centre: deep inside the player's capsule.</summary>
    private void MoveCrowd(Vector3 feet, float dt)
    {
        foreach (var (body, side) in _crowdBodies)
        {
            var target = feet + side * 0.2f;
            var to = target - body.Position;
            body.Position += to.Length() <= 3 * dt ? to : to.Normalized() * 3 * dt;
        }
    }

    private void MeasureDrift(Vector3 feet, bool idle)
    {
        if (!idle) { _idleFrom = null; return; }
        _idleFrom ??= feet;
        var d = feet - _idleFrom.Value;
        _drift = MathF.Max(_drift, new Vector2(d.X, d.Z).Length());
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
