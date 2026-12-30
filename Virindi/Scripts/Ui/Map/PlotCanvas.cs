using AcClient.Core.Automation.Nav;
using AcClient.Core.World.Map;
using Godot;
using System.Threading.Tasks;
using Virindi.Ui.Options;
using AcPosition = AcClient.Core.World.Position;
using SysVector2 = System.Numerics.Vector2;

namespace Virindi.Ui.Map;

/// <summary>
/// A dungeon's floor plan with a route drawn on it, north up. Click a floor to add a waypoint there;
/// drag one to move it; right-click one to take it out; drag the ground to look elsewhere; the wheel
/// zooms about the pointer; shift-click a portal to see where it leads. The floor being looked at is bright, those above and below faint.
/// </summary>
public partial class PlotCanvas : Control
{
    private static readonly Color Ground = new("#0B0A09"), Floor = new("#2F2A22"), Thing = new("#6E5E44"), Wall = new("#E6CB82"), OtherWall = new("#8F7D55"),
        Good = new("#6FD36F"), Down = new("#F0A93C"), Bad = new("#FF5A4A"), Unsure = new("#9AA0A8");
    private const float SameFloor = 1.5f, WallPixels = 2f, Dot = 8f, Smallest = 1.2f, Largest = 40f;

    private RoutePlotter? _plot;
    private readonly List<(PlanLevel Level, ArrayMesh Floor, ArrayMesh? Walls)> _meshes = new();
    private float _meshScale;
    private ArrayMesh? _things; // stairs and what else can be stood on, near the height looked at
    private float _thingsAt = float.NaN;
    private (Task<PlotWay> Way, RoutePlotter Plot, int Version)? _finding;
    private Vector2 _centre, _pressedAt;
    private float _scale = 4; // pixels to a metre
    private float _height;
    private int _held = -1, _hover = -1;
    private bool _pressed, _moved;
    private readonly List<(RoomMark Mark, Vector2 At, float Height)> _marks = new();

    public PlotCanvas()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        Resized += QueueRedraw;
    }

    /// <summary>The route or the picked waypoint changed.</summary>
    public event Action? Edited;
    /// <summary>What the pointer is over, for the status line.</summary>
    public event Action<string>? Told;
    /// <summary>A portal whose end is known was shift-clicked.</summary>
    public event Action<RoomMark>? Followed;
    /// <summary>Another floor is looked at.</summary>
    public event Action? FloorChanged;

    /// <summary>The heights the dungeon's level floors lie at, lowest first.</summary>
    public List<float> Floors { get; } = new();
    public AcPosition? Player;

    /// <summary>The height looked at: that floor is bright, and what a click lands on where floors overlap.</summary>
    public float FloorHeight
    {
        get => _height;
        set { if (_height == value) return; _height = value; QueueRedraw(); FloorChanged?.Invoke(); }
    }

    public int FloorIndex => Floors.Count == 0 ? -1 : Floors.IndexOf(Floors.MinBy(f => MathF.Abs(f - _height)));

    public void StepFloor(int by)
    {
        if (Floors.Count > 0) FloorHeight = Floors[Math.Clamp(FloorIndex + by, 0, Floors.Count - 1)];
    }

    public void Show(RoutePlotter plot, IReadOnlyList<RoomMark> marks)
    {
        _plot = plot;
        (_held, _hover, _pressed) = (-1, -1, false);
        _meshes.Clear();
        (_things, _thingsAt) = (null, float.NaN);
        Floors.Clear();
        foreach (float low in plot.Plan.Levels.Where(l => l.High - l.Low < 1.6f).Select(l => l.Low).Order())
            if (Floors.Count == 0 || low - Floors[^1] > 2f) Floors.Add(low);
        _marks.Clear();
        foreach (var room in marks.GroupBy(m => m.Cell))
        {
            var floor = plot.Plan.Floors.Where(f => f.Cell == room.Key).ToList();
            if (floor.Count == 0) continue;
            var middle = new SysVector2(floor.Average(f => f.Middle.X), floor.Average(f => f.Middle.Y));
            int row = 0;
            foreach (var m in room) _marks.Add((m, new Vector2(middle.X, middle.Y) + new Vector2(0, -2.5f * row++), floor.Average(f => f.Middle.Z)));
        }
        // Start at the entrance, else where most of the floor is.
        _height = _marks.FirstOrDefault(m => m.Mark.Kind == PlaceKind.Dungeon) is { Mark: not null } entrance ? entrance.Height
            : plot.Plan.Floors.GroupBy(f => MathF.Round(f.Middle.Z)).MaxBy(g => g.Count())?.Key ?? 0;
        Fit();
        FloorChanged?.Invoke();
    }

    /// <summary>All of the dungeon in view.</summary>
    public void Fit()
    {
        if (_plot is not { Plan.Floors.Count: > 0 } plot || Size.X < 20) return;
        var points = plot.Plan.Levels.SelectMany(l => l.Floor).ToList();
        float x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = points.Min(p => p.Y), y1 = points.Max(p => p.Y);
        _centre = new Vector2((x0 + x1) / 2, (y0 + y1) / 2);
        _scale = Math.Clamp(MathF.Min(Size.X / (x1 - x0 + 12), Size.Y / (y1 - y0 + 12)), Smallest, 12);
        QueueRedraw();
    }

    public void Zoom(float by) => ZoomAt(by, Size / 2);

    private void ZoomAt(float by, Vector2 at)
    {
        var under = Metres(at);
        _scale = Math.Clamp(_scale * by, Smallest, Largest);
        _centre += under - Metres(at);
        QueueRedraw();
    }

    /// <summary>Brings a place in view, and its floor.</summary>
    public void LookAt(AcPosition p)
    {
        _centre = new Vector2(p.Local.X, p.Local.Y);
        FloorHeight = p.Local.Z;
        QueueRedraw();
    }

    private Vector2 Metres(Vector2 at) => _centre + new Vector2(at.X - Size.X / 2, Size.Y / 2 - at.Y) / _scale;
    private Vector2 Screen(float x, float y) => Size / 2 + new Vector2(x - _centre.X, _centre.Y - y) * _scale;
    public Vector2 Screen(NavWaypoint w) => Screen(w.X, w.Y);
    public Vector2 Screen(AcPosition p) => Screen(p.Local.X, p.Local.Y);

    // ------------------------------------------------------------------ the mouse

    private int WaypointAt(Vector2 at)
    {
        if (_plot is not { } plot) return -1;
        int best = -1;
        float nearest = Dot + 4;
        for (int i = 0; i < plot.Route.Count; i++)
        {
            var w = plot.Route.Waypoints[i];
            if (!plot.IsHere(w)) continue;
            // One on the floor looked at goes before one hidden behind it.
            float d = Screen(w).DistanceTo(at) + (MathF.Abs(w.Z - _height) > SameFloor ? 4 : 0);
            if (d < nearest) (nearest, best) = (d, i);
        }
        return best;
    }

    /// <summary>The portal drawn at a point, by its dot or its name, if the list says where it leads.</summary>
    private RoomMark? PortalAt(Vector2 at)
    {
        foreach (var (mark, spot, _) in _marks)
        {
            if (mark.Exit is null) continue;
            var dot = Screen(spot.X, spot.Y);
            float wide = Palette.Serif.GetStringSize(mark.Name, HorizontalAlignment.Left, -1, 13).X;
            if (new Rect2(dot + new Vector2(-8, -9), new Vector2(18 + wide, 18)).HasPoint(at)) return mark;
        }
        return null;
    }

    /// <summary>For previews: portals whose end is known, and where they are drawn.</summary>
    public IEnumerable<(RoomMark Mark, Vector2 At)> Portals => _marks.Where(m => m.Mark.Exit is not null).Select(m => (m.Mark, Screen(m.At.X, m.At.Y)));

    public override void _GuiInput(InputEvent e)
    {
        if (_plot is not { } plot) return;
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                ZoomAt(wheel.ButtonIndex == MouseButton.WheelUp ? 1.2f : 1 / 1.2f, wheel.Position);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, ShiftPressed: true } shift when PortalAt(shift.Position) is { } portal:
                _pressed = false; // letting go is not a click on the floor
                Followed?.Invoke(portal);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } left:
                (_pressed, _moved, _pressedAt, _held) = (true, false, left.Position, WaypointAt(left.Position));
                if (_held >= 0) { plot.Select(_held); Edited?.Invoke(); }
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } up:
                if (_pressed && !_moved && _held < 0) Click(up.Position);
                (_pressed, _held) = (false, -1);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right:
                if (WaypointAt(right.Position) is >= 0 and var gone) { plot.Remove(gone); Edited?.Invoke(); }
                else { plot.Select(-1); Edited?.Invoke(); }
                break;
            case InputEventMouseMotion motion:
                Move(motion);
                break;
        }
        QueueRedraw();
        AcceptEvent();
    }

    private AcPosition? FloorAt(Vector2 at) => Metres(at) is var m ? _plot?.Pick(new SysVector2(m.X, m.Y), _height) : null;

    private void Click(Vector2 at)
    {
        if (FloorAt(at) is not { } place) { Told?.Invoke("There is no floor there."); return; }
        if (_finding is not null) return;
        // A long way through a big dungeon takes a moment to find: not while the game waits.
        var plot = _plot!;
        _finding = (Task.Run(() => plot.FindWay(place)), plot, plot.Version);
        Told?.Invoke("Finding the way...");
    }

    /// <summary>The way to the place last clicked is still being worked out.</summary>
    public bool Finding => _finding is not null;

    public override void _Process(double delta)
    {
        if (_finding is not { Way.IsCompleted: true } done) return;
        _finding = null;
        if (done.Way.Exception is { } e) GD.PushWarning($"Route plotter: {e.GetBaseException().Message}");
        // Something else was changed meanwhile: the click no longer means what it did.
        if (!done.Way.IsCompletedSuccessfully || done.Plot != _plot || done.Version != _plot.Version) { Told?.Invoke(""); return; }
        _plot.Add(done.Way.Result);
        if (_plot.Current is { } added) FloorHeight = added.Z; // the route goes on from there: down a ramp the plan follows
        Edited?.Invoke();
        QueueRedraw();
    }

    private void Move(InputEventMouseMotion motion)
    {
        if (_pressed && !_moved && motion.Position.DistanceTo(_pressedAt) > 4)
        {
            _moved = true;
            if (_held >= 0) _plot!.BeginMove();
        }
        if (_pressed && _moved)
        {
            if (_held < 0) _centre -= new Vector2(motion.Relative.X, -motion.Relative.Y) / _scale;
            else if (FloorAt(motion.Position) is { } place) { _plot!.Move(_held, place); Edited?.Invoke(); }
            return;
        }
        _hover = WaypointAt(motion.Position);
        MouseDefaultCursorShape = _hover >= 0 ? CursorShape.PointingHand : CursorShape.Arrow;
        if (_hover >= 0) Told?.Invoke($"{Name(_plot!.Route.Waypoints[_hover], _hover)}. Drag to move it, right-click to take it out.");
        else if (PortalAt(motion.Position) is { } portal) Told?.Invoke($"{portal.Name}. Shift-click to see where it leads.");
        else if (FloorAt(motion.Position) is { } p) Told?.Invoke($"{NavGeometry.Coords(p).Replace(" (in)", "")}   height {p.Local.Z:0.#} m   room {p.Cell & 0xFFFF:X4}");
        else Told?.Invoke("");
    }

    private static string Name(NavWaypoint w, int i) => $"{i + 1}: {(w.KindText.Length > 0 ? w.KindText : "walk here")}";

    // ------------------------------------------------------------------ drawing

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Ground);
        if (_plot is not { } plot) return;
        if (_meshes.Count == 0 || _meshScale != _scale) Build(plot.Plan);
        var place = new Transform2D(new Vector2(_scale, 0), new Vector2(0, -_scale), Screen(0, 0));
        float Off(PlanLevel l) => MathF.Abs(l.HeightOff(_height));
        foreach (var (level, _, walls) in _meshes.Where(m => Off(m.Level) > SameFloor).OrderByDescending(m => Off(m.Level)))
            if (walls is not null) DrawMesh(walls, null, place, OtherWall with { A = Off(level) <= 9 ? 0.4f : 0.16f });
        foreach (var (level, floor, walls) in _meshes.Where(m => Off(m.Level) <= SameFloor))
        {
            DrawMesh(floor, null, place, Floor);
            if (walls is not null) DrawMesh(walls, null, place, Wall);
        }
        if (Things(plot) is { } things) DrawMesh(things, null, place, Thing);
        foreach (var m in _marks) DrawMark(m.Mark, Screen(m.At.X, m.At.Y), MathF.Abs(m.Height - _height) <= SameFloor + 1);
        DrawRoute(plot);
        if (Player is { } you && you.Cell >> 16 == plot.Landblock) DrawPlayer(Screen(you), you.Heading);
    }

    private void DrawMark(RoomMark mark, Vector2 at, bool here)
    {
        var colour = mark.Kind switch { PlaceKind.Dungeon => Colors.White, PlaceKind.Portal => new Color("#C58BFF"), _ => new Color("#F2D35A") };
        colour.A = here ? 1 : 0.4f;
        DrawCircle(at, 4.5f, new Color(0, 0, 0, colour.A));
        DrawCircle(at, 3.2f, colour);
        if (!here && _scale < 6) return;
        var text = at + new Vector2(8, 4);
        DrawStringOutline(Palette.Serif, text, mark.Name, HorizontalAlignment.Left, -1, 13, 4, new Color(0, 0, 0, colour.A));
        DrawString(Palette.Serif, text, mark.Name, HorizontalAlignment.Left, -1, 13, colour);
    }

    private void DrawRoute(RoutePlotter plot)
    {
        var route = plot.Route.Waypoints;
        for (int i = 0; i < route.Count; i++)
        {
            int next = i + 1 < route.Count ? i + 1 : plot.Type == NavType.Loop && route.Count > 2 ? 0 : -1;
            if (next < 0 || !plot.IsHere(route[i]) || !plot.IsHere(route[next])) continue;
            Vector2 a = Screen(route[i]), b = Screen(route[next]);
            var leg = plot.Legs[i];
            bool here = MathF.Abs(route[i].Z - _height) <= SameFloor || MathF.Abs(route[next].Z - _height) <= SameFloor;
            var colour = (leg switch { PlotLeg.Clear => Good, PlotLeg.Drop => Down, PlotLeg.Blocked => Bad, _ => Unsure }) with { A = here ? 1 : 0.35f };
            if (leg is PlotLeg.Clear or PlotLeg.Drop) DrawLine(a, b, colour, 3, antialiased: true);
            else DrawDashedLine(a, b, colour, 3, 8, antialiased: true);
            // Not by colour alone: an arrow shows the way walked, a cross a leg that can't be.
            var middle = (a + b) / 2;
            if (leg == PlotLeg.Blocked)
            {
                foreach (var d in new[] { new Vector2(6, 6), new Vector2(6, -6) }) DrawLine(middle - d, middle + d, colour, 3, antialiased: true);
            }
            else if (a.DistanceTo(b) > 34)
            {
                var along = (b - a).Normalized();
                var side = new Vector2(-along.Y, along.X);
                DrawColoredPolygon([middle + along * 7, middle - along * 5 + side * 5, middle - along * 5 - side * 5], colour);
            }
        }
        // Zoomed far out, turns are small dots; numbers need room.
        float r = _scale < 3 ? 4.5f : Dot;
        for (int i = 0; i < route.Count; i++)
        {
            if (!plot.IsHere(route[i])) continue;
            var at = Screen(route[i]);
            bool here = MathF.Abs(route[i].Z - _height) <= SameFloor, picked = i == plot.Selected;
            float shown = here || picked ? 1 : 0.4f;
            var fill = (route[i].Kind is NavWaypointKind.Point ? new Color("#1C5E2A") : new Color("#2B4C8C")) with { A = shown };
            DrawCircle(at, r + 2, new Color(0, 0, 0, shown));
            DrawCircle(at, r, fill);
            DrawArc(at, picked ? r + 3 : r, 0, Mathf.Tau, 24, (picked || i == _hover ? Colors.White : Good) with { A = shown }, picked ? 2.5f : 1.5f, antialiased: true);
            if (r < Dot && !picked) continue;
            string n = $"{i + 1}";
            int size = n.Length > 2 ? 9 : 11;
            float wide = Palette.SerifBold.GetStringSize(n, HorizontalAlignment.Left, -1, size).X;
            DrawString(Palette.SerifBold, at + new Vector2(-wide / 2, size * 0.36f), n, HorizontalAlignment.Left, -1, size, Colors.White with { A = shown });
            if (route[i].KindText is { Length: > 0 } does && (here || picked))
            {
                DrawStringOutline(Palette.Serif, at + new Vector2(r + 6, -6), does, HorizontalAlignment.Left, -1, 13, 4, Colors.Black);
                DrawString(Palette.Serif, at + new Vector2(r + 6, -6), does, HorizontalAlignment.Left, -1, 13, new Color("#A9C8FF"));
            }
        }
    }

    private void DrawPlayer(Vector2 at, float heading)
    {
        var way = new Vector2(MathF.Sin(heading), -MathF.Cos(heading));
        var side = new Vector2(-way.Y, way.X);
        Vector2[] arrow = [at + way * 12, at - way * 7 + side * 7, at - way * 3, at - way * 7 - side * 7];
        DrawColoredPolygon(arrow, Colors.White);
        DrawPolyline([.. arrow, arrow[0]], Colors.Black, 1.5f, antialiased: true);
    }

    /// <summary>The tops of stairs, tables and crates from just under the floor looked at to a storey above it.</summary>
    private ArrayMesh? Things(RoutePlotter plot)
    {
        if (_thingsAt == _height) return _things;
        _thingsAt = _height;
        var near = plot.Things.Where(t => t.Middle.Z > _height - 1 && t.Middle.Z < _height + 3).SelectMany(t => new[] { t.A, t.B, t.C }).Select(p => new Vector2(p.X, p.Y)).ToArray();
        return _things = near.Length == 0 ? null : Triangles(near);
    }

    private void Build(FloorPlan plan)
    {
        var floors = _meshes.Select(m => m.Floor).ToList();
        _meshes.Clear();
        float half = WallPixels / 2 / _scale;
        for (int n = 0; n < plan.Levels.Count; n++)
        {
            var level = plan.Levels[n];
            var walls = new List<Vector2>(level.Walls.Count * 3);
            for (int i = 0; i + 1 < level.Walls.Count; i += 2)
            {
                Vector2 a = new(level.Walls[i].X, level.Walls[i].Y), b = new(level.Walls[i + 1].X, level.Walls[i + 1].Y);
                var along = (b - a).Normalized() * half;
                var side = new Vector2(-along.Y, along.X);
                (a, b) = (a - along, b + along);
                walls.AddRange([a + side, b + side, b - side, a + side, b - side, a - side]);
            }
            _meshes.Add((level, n < floors.Count ? floors[n] : Triangles(level.Floor.Select(p => new Vector2(p.X, p.Y)).ToArray()), walls.Count == 0 ? null : Triangles([.. walls])));
        }
        _meshScale = _scale;
    }

    private static ArrayMesh Triangles(Vector2[] points)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
