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
    /// <summary>"--orbit --camera-keys": holds each numpad camera key for half a second and prints what the camera did.</summary>
    private async void CheckCameraKeys(OrbitCamera camera)
    {
        async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        void Send(Key key, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down });
        await Wait(2);
        foreach (var key in new[] { Key.Kp4, Key.Kp6, Key.Kp8, Key.Kp2, Key.KpAdd, Key.KpSubtract, Key.Kp0, Key.KpPeriod, Key.Kp8, Key.Kp4, Key.KpAdd })
        {
            var a = camera.View;
            Send(key, true);
            await Wait(0.1);
            var early = camera.View;
            await Wait(0.4);
            Send(key, false);
            await Wait(0.8);
            var b = camera.View;
            await Wait(0.3);
            GD.Print($"camera key {key}: yaw {b.Yaw - a.Yaw:+0.00;-0.00;0} pitch {b.Pitch - a.Pitch:+0.00;-0.00;0} distance {a.Distance:0.0} to {b.Distance:0.0}, after 0.1 s yaw {early.Yaw - a.Yaw:+0.00;-0.00;0}, " +
                     $"first person {camera.FirstPerson}, following {camera.Following}, {(camera.View == b ? "still" : "moving")}");
        }
        GetTree().Quit();
    }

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
        if (_terrain.IsDungeon(_x, _y) && _terrain.CollisionBlockCount == 0 && _main.Cells is { } interiors)
        {
            // A dungeon-only landblock (no terrain): its cells, drawn and solid, on their own.
            if (interiors.Build(_x, _y) is { } drawn) AddChild(drawn);
            var body = CollisionCache.NewBody("Cells");
            interiors.AddCollision(body, body, _x, _y);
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
        if (_camera is OrbitCamera eyes && OS.GetCmdlineUserArgs().Contains("--first-person")) { eyes.SetFirstPerson(true); _avatar.Visible = false; } // with --orbit
        AddChild(_camera);
        if (_camera is OrbitCamera keyed && OS.GetCmdlineUserArgs().Contains("--camera-keys")) CheckCameraKeys(keyed); // with --orbit
        var layer = new CanvasLayer();
        _label = new Label { Position = new Vector2(16, 16), Modulate = Colors.Black };
        _label.AddThemeFontSizeOverride("font_size", 28);
        layer.AddChild(_label);
        AddChild(layer);
        var args = OS.GetCmdlineUserArgs();
        if (!args.Contains("--drop-check") && Array.IndexOf(args, "--shot") is >= 0 and var shot && shot + 1 < args.Length)
            GetTree().CreateTimer(8).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(args[shot + 1]); GetTree().Quit(); };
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

    /// <summary>
    /// "--hole-check": goes across each place where a room takes the ground away in the open
    /// (<see cref="Terrain.OpenGroundIn"/>), from eight sides, starting 4 m off: walking, jumping on the way, and
    /// walking without the ledge rule, with the rooms counting there ("before") and not ("now"). Prints how many ended up
    /// in the rooms below, how many were held up short of the middle and by what, and how far feet sank outdoors.
    /// </summary>
    private void CheckHoles()
    {
        if (_terrain.OpenGroundIn(_x, _y) is not { } open) { GD.Print($"holes {_x:X2}{_y:X2}: none"); return; }
        var t = open.Triangles;
        var spots = Enumerable.Range(0, t.Count / 3).Select(i => (At: (t[3 * i] + t[3 * i + 1] + t[3 * i + 2]) / 3,
            Area: SysVector3.Cross(t[3 * i + 1] - t[3 * i], t[3 * i + 2] - t[3 * i]).Length() / 2)).Where(s => s.Area > 0.05f).OrderByDescending(s => s.Area).ToList();
        var locator = new AcClient.Core.Dat.Physics.CellLocator(_main.Cells!.Library);
        foreach (bool now in new[] { false, true })
        foreach (string how in new[] { "walk", "jump", "no ledge rule" })
        {
            _collision.GroundOverRooms = now;
            _collision.Mover.EdgeSlide = how != "no ledge rule";
            int walks = 0, fellIn = 0, held = 0, sank = 0, shown = 0;
            var blockers = new Dictionary<string, int>();
            float deepest = 0;
            foreach (var (at, _) in spots.Take(12))
                for (int d = 0; d < 8; d++)
                {
                    float heading = d * MathF.Tau / 8, sx = at.X - 4 * MathF.Sin(heading), sy = at.Y - 4 * MathF.Cos(heading);
                    if (sx < 1 || sy < 1 || sx > 191 || sy > 191 || _terrain.HeightAt(_x * 192f + sx, _y * 192f + sy) is not { } z) continue;
                    var start = new SysVector3(sx, sy, z + 0.02f);
                    if (locator.Find(_x, _y, start) != 0) continue; // begins in a room
                    _motion.Reset(new Position(OutdoorCells.CellId(_x, _y, sx, sy), start, OutdoorCells.RotationFor(heading)));
                    walks++;
                    float low = 0, nearest = 4;
                    string? into = null, lowAt = null;
                    for (int i = 0; i < 100; i++)
                    {
                        Step(new MovementInput { Forward = 1, Jump = how == "jump" && i is > 10 and < 25 });
                        var p = _motion.Position!.Value;
                        nearest = MathF.Min(nearest, new System.Numerics.Vector2(p.Global.X - _x * 192f - at.X, p.Global.Y - _y * 192f - at.Y).Length());
                        float under = (_terrain.HeightAt(p.Global.X, p.Global.Y) ?? p.Global.Z) - p.Global.Z;
                        if (!p.IsIndoors && low <= 0.1f && under > 0.1f) lowAt = $"{under:0.00} m at {p.Local} after {i} steps, rooms {(_collision.Mover.OverRooms ? "off" : "on")}, {(_motion.OnGround ? "standing" : "in the air")}";
                        if (!p.IsIndoors) low = MathF.Max(low, under);
                        else if (under > 1f) { into = $"{under:0.0} m under the ground at {p.Local}, cell {p.Cell:X8}"; break; }
                    }
                    deepest = MathF.Max(deepest, low);
                    if (low > 0.1f && sank++ < 12) GD.Print($"  sank: from {start} heading {d * 45}, {lowAt}");
                    if (into is null && nearest > 1)
                    {
                        held++;
                        string by = InTheWay(start, heading);
                        blockers[by] = blockers.GetValueOrDefault(by) + 1;
                        if (by == "a room" && shown++ < 3) GD.Print($"  held: from {start} heading {d * 45}, {nearest:0.0} m short, by {by}, at {_motion.Position!.Value.Local} cell {_motion.Position!.Value.Cell:X8}, rooms {(_collision.Mover.OverRooms ? "off" : "on")}, missing ground {(open.Near(_motion.Position!.Value.Local, 1.5f) ? "near" : "not near")}{(open.AtWayIn(_motion.Position!.Value.Local, 0.48f, 1.83f) ? ", at a way in" : "")}");
                    }
                    if (into is null) continue;
                    if (fellIn++ < 4) GD.Print($"  in a room: from {start} heading {d * 45}: {into}");
                }
            GD.Print($"holes {_x:X2}{_y:X2} {(now ? "now" : "before")} {how}: {spots.Sum(s => s.Area):0.0} m2, {walks} tries, {fellIn} fell in, {held} held up ({string.Join(", ", blockers.Select(b => $"{b.Key} {b.Value}"))}), {sank} sank (deepest {deepest:0.00})");
        }
        _collision.GroundOverRooms = true;
        _collision.Mover.EdgeSlide = true;
    }

    /// <summary>
    /// "--barrier-check": walks, runs and jumps at every house of the landblock from sixteen sides, with the
    /// house open and refusing. Prints how many got in each time (refused must be 0), and how many of those
    /// that got in could walk out again once refused (must be all that can when it is open).
    /// </summary>
    private void CheckBarriers()
    {
        var cells = _terrain.RestrictedCells(_x, _y);
        bool Inside() => cells.ContainsKey(_motion.Position!.Value.Cell);
        var goals = _main.Cells!.Library.ReadCells(_x, _y).Where(c => cells.ContainsKey(c.Id) && c.Portals.Any(p => p.LeadsOutside)).Select(c => c.Frame.Origin)
            .Concat(cells.Keys.Where(c => (c & 0xFFFF) <= 64).Select(c => new SysVector3(((c & 0xFFFF) - 1) / 8 * 24 + 12, ((c & 0xFFFF) - 1) % 8 * 24 + 12, 0))).ToList();
        GD.Print($"barrier {_x:X2}{_y:X2}: {cells.Values.Distinct().Count()} houses, {cells.Keys.Count(c => (c & 0xFFFF) <= 64)} outdoor and {cells.Keys.Count(c => (c & 0xFFFF) > 64)} indoor cells, {goals.Count} goals");
        var starts = new List<Position>();
        if (!_terrain.IsDungeon(_x, _y))
            foreach (var goal in goals.Take(14))
                for (int d = 0; d < 16; d++)
                {
                    float heading = d * MathF.Tau / 16, sx = goal.X - 20 * MathF.Sin(heading), sy = goal.Y - 20 * MathF.Cos(heading);
                    if (sx < 1 || sy < 1 || sx > 191 || sy > 191 || _terrain.HeightAt(_x * 192f + sx, _y * 192f + sy) is not { } z) continue;
                    var start = new Position(OutdoorCells.CellId(_x, _y, sx, sy), new SysVector3(sx, sy, z + 0.02f), OutdoorCells.RotationFor(heading));
                    if (!cells.ContainsKey(start.Cell)) starts.Add(start);
                }
        // An apartment's guarded room, from the rooms around it.
        else
        {
            var locator = new AcClient.Core.Dat.Physics.CellLocator(_main.Cells!.Library);
            foreach (var room in _main.Cells.Library.ReadCells(_x, _y).Where(c => cells.ContainsKey(c.Id)).Take(12))
            {
                var held = new List<SysVector3>();
                for (float dx = -8; dx <= 8; dx += 0.5f)
                    for (float dy = -8; dy <= 8; dy += 0.5f)
                        if (room.Frame.Origin + new SysVector3(dx, dy, 0.05f) is var at && locator.Contains(room.Id, at + SysVector3.UnitZ * 0.25f)) held.Add(at);
                if (held.Count == 0) continue;
                var middle = held.Aggregate((p, q) => p + q) / held.Count;
                for (int d = 0; d < 16; d++)
                    for (float away = 1; away < 9; away += 0.5f)
                    {
                        float heading = d * MathF.Tau / 16;
                        var at = middle - new SysVector3(MathF.Sin(heading), MathF.Cos(heading), 0) * away;
                        uint cell = locator.Find(_x, _y, at);
                        if (cell == 0) break;
                        if (cells.ContainsKey(cell) || held.Any(h => (h - at).Length() < 1)) continue;
                        starts.Add(new Position(cell, at, OutdoorCells.RotationFor(heading)));
                        break;
                    }
            }
        }
        bool refuse = false;
        _collision.HouseRefuses = _ => refuse;
        foreach (string how in new[] { "walk", "run", "jump" })
        {
            int tries = 0, open = 0, closed = 0, stopped = 0, outOpen = 0, outClosed = 0, jolted = 0;
            _motion.RunRate = how == "walk" ? 1.5f : 4f;
            foreach (var start in starts)
                {
                    bool Go(Position from, bool refused, int back)
                    {
                        refuse = refused;
                        _motion.Reset(from);
                        bool hit = false;
                        for (int i = 0; i < 160; i++)
                        {
                            var before = _motion.Position!.Value.Global;
                            Step(new MovementInput { Forward = back, Walk = how == "walk", Jump = how == "jump" && i % 40 is > 10 and < 25 });
                            hit |= _collision.StoppedByHouse != 0;
                            if ((_motion.Position!.Value.Global - before).Length() > 1.5f) jolted++;
                            if (back > 0 && Inside()) return true;
                            if (back < 0 && !Inside()) return true;
                        }
                        if (hit && back > 0) stopped++;
                        return false;
                    }
                    tries++;
                    bool gotIn = Go(start, false, 1);
                    var at = _motion.Position!.Value;
                    if (Go(start, true, 1)) { if (closed++ < 4) GD.Print($"  got into a closed house: from {start} at {_motion.Position!.Value}"); }
                    if (!gotIn) continue;
                    open++;
                    if (Go(at, false, -1)) outOpen++;
                    if (Go(at, true, -1)) outClosed++;
                }
            GD.Print($"barrier {_x:X2}{_y:X2} {how}: {tries} tries; {open} got in open, {closed} closed ({stopped} stopped at the barrier); {outOpen} out open, {outClosed} out closed; {jolted} jolts");
        }
    }

    private void Step(MovementInput input)
    {
        _collision.Begin(_motion);
        _motion.Update(input, 1 / 30f);
        _collision.End(_motion, 1 / 30f);
        if (!_collision.Active) GD.PrintErr("no collision");
    }

    /// <summary>
    /// Walks into each of the landblock's rooms by every way in, straight and from 40° to either side, and out
    /// again, with the ground over rooms solid and not. Prints the ways where that makes a difference.
    /// </summary>
    private void CheckWaysIn()
    {
        if (_terrain.OpenGroundIn(_x, _y) is null) return;
        var locator = new AcClient.Core.Dat.Physics.CellLocator(_main.Cells!.Library);
        var ways = new AcClient.Core.Dat.Scenery.GroundHoles(_main.Cells.Library, _x, _y).WaysIn;
        int tries = 0, lost = 0, won = 0, stuck = 0;
        var went = new int[2];
        var back = new int[2];
        foreach (var way in ways)
        {
            var middle = way.Aggregate((a, b) => a + b) / way.Length;
            float foot = way.Min(v => v.Z);
            // Level headings toward it from both sides: which is the outside shows in where a start is in no room.
            var n = SysVector3.Cross(way[1] - way[0], way[2] - way[0]);
            float level = new System.Numerics.Vector2(n.X, n.Y).Length() < 0.2f * n.Length() ? 0 : MathF.Atan2(n.X, n.Y);
            foreach (float side in new[] { 0, MathF.PI })
                foreach (float slant in new[] { -0.7f, 0, 0.7f })
                {
                    float heading = level + side + slant, sx = middle.X - 3 * MathF.Sin(heading), sy = middle.Y - 3 * MathF.Cos(heading);
                    if (sx < 0 || sy < 0 || sx > 192 || sy > 192 || _terrain.HeightAt(_x * 192f + sx, _y * 192f + sy) is not { } z || MathF.Abs(z - foot) > 2.5f) continue;
                    var start = new SysVector3(sx, sy, z + 0.02f);
                    if (locator.Find(_x, _y, start) != 0) continue;
                    var inside = new bool[2];
                    var outside = new bool[2];
                    var ends = new Position[2];
                    for (int now = 0; now < 2; now++)
                    {
                        _collision.GroundOverRooms = now == 1;
                        _motion.Reset(new Position(OutdoorCells.CellId(_x, _y, sx, sy), start, OutdoorCells.RotationFor(heading)));
                        for (int i = 0; i < 60; i++) { Step(new MovementInput { Forward = 1 }); inside[now] |= _motion.Position!.Value.IsIndoors; }
                        ends[now] = _motion.Position!.Value;
                        if (!inside[now]) continue;
                        went[now]++;
                        _motion.Reset(ends[now] with { Rotation = OutdoorCells.RotationFor(heading + MathF.PI) });
                        for (int i = 0; i < 110; i++) Step(new MovementInput { Forward = 1 });
                        outside[now] = !_motion.Position!.Value.IsIndoors;
                        if (outside[now]) back[now]++;
                    }
                    tries++;
                    if (inside[0] && !inside[1]) { lost++; GD.Print($"  no longer gets in: from {start} heading {Mathf.RadToDeg(heading):0} by {middle}, foot {foot:0.00}; now ends at {ends[1].Local}, before {ends[0].Local} cell {ends[0].Cell:X8}"); }
                    if (!inside[0] && inside[1]) { won++; GD.Print($"  gets in only now: from {start} heading {Mathf.RadToDeg(heading):0} by {middle}"); }
                    if (inside[0] && inside[1] && outside[0] && !outside[1]) { stuck++; GD.Print($"  no longer gets out: from {ends[1].Local} heading {Mathf.RadToDeg(heading) + 180:0}, ends {_motion.Position!.Value.Local} cell {_motion.Position!.Value.Cell:X8}"); }
                }
        }
        _collision.GroundOverRooms = true;
        GD.Print($"ways in {_x:X2}{_y:X2}: {ways.Count} ways, {tries} tries, in {went[0]} before {went[1]} now, out again {back[0]} before {back[1]} now; {lost} lost, {won} won, {stuck} no longer out");
    }

    private List<(SysVector3 A, SysVector3 B, SysVector3 C)>? _seen;

    /// <summary>Whether a drawn face of the landblock's buildings and objects stands that near along a level heading.</summary>
    private bool SeenWithin(SysVector3 from, float heading, float far)
    {
        if (_seen is null)
        {
            _seen = new();
            void Add(AcClient.Core.Dat.Models.ModelMesh mesh, System.Numerics.Matrix4x4 at)
            {
                foreach (var part in mesh.Submeshes)
                    for (int i = 0; i + 2 < part.Indices.Count; i += 3)
                        _seen!.Add((SysVector3.Transform(part.Positions[part.Indices[i]], at), SysVector3.Transform(part.Positions[part.Indices[i + 1]], at), SysVector3.Transform(part.Positions[part.Indices[i + 2]], at)));
            }
            var models = _main.Models!.Library;
            if (_main.Dats!.GetLandblockInfo(_x, _y) is { } info)
                foreach (var placed in info.Buildings.Concat(info.Objects))
                {
                    var at = AcClient.Core.Dat.Scenery.GroundHoles.Placed(placed.Origin, placed.Orientation);
                    if (placed.ModelId >> 24 == 0x02) foreach (var (part, own) in models.GetSetupParts(placed.ModelId)) Add(part, own * at);
                    else if (models.GetGfxObj(placed.ModelId) is { } model) Add(model, at);
                }
        }
        var along = new SysVector3(MathF.Sin(heading), MathF.Cos(heading), 0);
        foreach (var (a, b, c) in _seen)
        {
            var (ab, ac) = (b - a, c - a);
            var p = SysVector3.Cross(along, ac);
            float det = SysVector3.Dot(ab, p);
            if (MathF.Abs(det) < 1e-7f) continue;
            var t = from - a;
            float u = SysVector3.Dot(t, p) / det;
            var q = SysVector3.Cross(t, ab);
            float v = SysVector3.Dot(along, q) / det, d = SysVector3.Dot(ac, q) / det;
            if (u >= 0 && v >= 0 && u + v <= 1 && d >= 0 && d <= far) return true;
        }
        return false;
    }

    /// <summary>What stands within 5 m along a heading, knee to chest high: a room's unseen shell, or something else.</summary>
    private string InTheWay(SysVector3 start, float heading)
    {
        var space = GetWorld3D().DirectSpaceState;
        (float Far, string Name) first = (9, "nothing seen");
        foreach (float up in new[] { 0.3f, 0.7f, 1.1f, 1.5f })
        {
            var from = AcSpace.ToGodot(new SysVector3(_x * 192f + start.X, _y * 192f + start.Y, start.Z + up));
            var to = from + new Vector3(MathF.Sin(heading), 0, -MathF.Cos(heading)) * 5;
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to, _collision.Mover.Body.CollisionMask));
            if (hit.Count == 0 || hit["collider"].AsGodotObject() is not CollisionObject3D body) continue;
            float far = from.DistanceTo(hit["position"].AsVector3());
            string name = (body.ShapeOwnerGetOwner(body.ShapeFindOwner(hit["shape"].AsInt32())) as Node)?.Name.ToString() ?? "?";
            name = name.StartsWith("Cell ") ? "a room" : name.StartsWith("Ground") ? "ground" : "an object";
            // From 3 m further back: a start may lie inside a building's own walls, where nobody walks outdoors.
            var back = new SysVector3(-MathF.Sin(heading), -MathF.Cos(heading), 0) * 3;
            if (name == "a room" && SeenWithin(start + back + new SysVector3(0, 0, up), heading, 3 + far + 0.4f)) name = "a wall you see";
            if (far < first.Far) first = (far, name);
        }
        return first.Name;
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
        bool holes = OS.GetCmdlineUserArgs().Contains("--hole-check");
        if (holes || OS.GetCmdlineUserArgs().Contains("--barrier-check"))
        {
            // Only once the ground and rooms are solid here and in the blocks around.
            if (_terrain.PendingNearby > 0) return;
            _terrain.EnsureCollisionAround(_x, _y, neighbourBudget: 8);
            if (!_terrain.HasCollision(_x, _y, 10)) return;
            if (holes) { CheckHoles(); CheckWaysIn(); }
            else CheckBarriers();
            // Thousands of physics results: let go of now, not while the engine shuts down (it crashes then).
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GetTree().Quit();
            return;
        }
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
