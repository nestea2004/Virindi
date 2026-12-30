using System.Numerics;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Physics;
using AcClient.Core.World;
using AcClient.Core.World.Map;

namespace AcClient.Core.Automation.Nav;

/// <summary>What a straight walk between two waypoints meets.</summary>
public enum PlotLeg
{
    Clear,
    /// <summary>Down a hole or off a ledge, or into a pit on the way: there may be no walking back.</summary>
    Drop,
    /// <summary>A wall, something standing there, or a climb nobody can walk.</summary>
    Blocked,
    /// <summary>The next waypoint is reached another way (a portal or recall before it), or can't be told.</summary>
    Unknown,
}

/// <summary>The way to a new waypoint, itself the last place, and what to say of it.</summary>
public sealed record PlotWay(List<Position> Places, string Note);

/// <summary>
/// A route being drawn on a dungeon's floor plan, away from the dungeon: places picked on its floors
/// become waypoints, ways round corners and pits are filled in, and each leg is checked against the
/// walls, floors and objects (<see cref="FloorWalk"/>). Nothing here moves the character.
/// </summary>
public sealed class RoutePlotter
{
    private const int MaxUndo = 200;
    private const float FloorSlack = 1.5f; // metres a loaded waypoint may stand off a floor and still be on it
    private readonly FloorWalk _walk;
    private readonly Dictionary<(Vector3, Vector3), PlotLeg> _walked = new();
    private readonly List<(List<NavWaypoint> Waypoints, int Selected)> _undo = new();
    private readonly List<PlotLeg> _legs = new();
    private NavType _type;

    public RoutePlotter(FloorPlan plan, FloorWalk walk) => (Plan, _walk) = (plan, walk);

    /// <summary>Reads a landblock's rooms: slow for a big dungeon, so for a background thread.</summary>
    public static RoutePlotter Load(CellLibrary cells, CollisionLibrary objects, uint landblock)
    {
        int x = (int)(landblock >> 8 & 0xFF), y = (int)(landblock & 0xFF);
        return new RoutePlotter(FloorPlan.Load(cells, x, y), FloorWalk.Load(cells, objects, x, y));
    }

    /// <summary>The walkable tops of objects in the rooms, stairs above all: the plan has only the rooms' own floors.</summary>
    public IReadOnlyList<PlanFloor> Things => _walk.Things;

    /// <summary>
    /// The dungeon a route runs through, or null when it is outdoors. A .nav file has no room numbers, only
    /// coordinates, and rooms lie up to some landblocks away from their own: the ones around are tried.
    /// Reads several landblocks: for a background thread.
    /// </summary>
    public static RoutePlotter? FindDungeon(CellLibrary cells, CollisionLibrary objects, NavRoute route)
    {
        if (route.Waypoints.Where(w => (w.Cell & 0xFFFF) >= 0x100).GroupBy(w => w.Cell >> 16).MaxBy(g => g.Count()) is { } rooms) return Load(cells, objects, rooms.Key);
        if (route.Waypoints.FirstOrDefault(w => w.Kind == NavWaypointKind.Point) is not { } first) return null;
        const int reach = 3;
        int x = (int)(first.Cell >> 24), y = (int)(first.Cell >> 16 & 0xFF);
        var around = from dx in Enumerable.Range(-reach, 2 * reach + 1) from dy in Enumerable.Range(-reach, 2 * reach + 1)
                     where x + dx is >= 0 and <= 0xFE && y + dy is >= 0 and <= 0xFE orderby Math.Abs(dx) + Math.Abs(dy) select (X: x + dx, Y: y + dy);
        foreach (var (bx, by) in around)
        {
            // The rooms' plan alone first: it is quick, and nearly every landblock around is not the one.
            var origin = new Vector3(bx * 192f, by * 192f, 0);
            var some = route.Waypoints.Where(w => w.Kind == NavWaypointKind.Point).Take(20).Select(w => w.Position.Global - origin).ToList();
            var floors = FloorPlan.Load(cells, bx, by).Floors;
            if (floors.Count == 0 || some.Count(p => floors.Any(f => f.HeightAt(new Vector2(p.X, p.Y)) is { } h && MathF.Abs(h - p.Z) <= FloorSlack)) * 3 < some.Count) continue;
            if (Load(cells, objects, (uint)(bx << 8 | by)) is var plotter && plotter.Holds(route)) return plotter;
        }
        return null;
    }

    public FloorPlan Plan { get; }
    public uint Landblock => (uint)(Plan.BlockX << 8 | Plan.BlockY);
    public NavRoute Route { get; private set; } = new() { Name = "" };
    /// <summary>The waypoint picked, or -1. New ones go in after it; with none picked, at the end.</summary>
    public int Selected { get; private set; } = -1;
    public NavWaypoint? Current => Selected >= 0 ? Route.Waypoints[Selected] : null;
    /// <summary>Fill in the turns between a new waypoint and the one before.</summary>
    public bool FollowRooms { get; set; } = true;
    public bool CanUndo => _undo.Count > 0;
    /// <summary>Changed since it was opened or saved.</summary>
    public bool Dirty { get; private set; }
    /// <summary>Another number after every change to the route or to which waypoint is picked.</summary>
    public int Version { get; private set; }
    /// <summary>What the last change came to, for the status line.</summary>
    public string Note { get; private set; } = "";

    /// <summary>Loop also has a leg from the last waypoint back to the first.</summary>
    public NavType Type { get => _type; set { if (_type == value) return; _type = value; Dirty = true; Check(); } }

    /// <summary>One per waypoint: the walk to the next (the last one's back to the first, in a loop; else Unknown).</summary>
    public IReadOnlyList<PlotLeg> Legs => _legs;

    // ------------------------------------------------------------------ changing the route

    /// <summary>Opens a route: its waypoints that stand in this dungeon get their room, the rest are kept as they are.</summary>
    public void Open(NavRoute route, NavType type)
    {
        Route = route.Clone();
        foreach (var w in Route.Waypoints)
            if (Settle(w.Position) is { } p) Put(w, p);
        _undo.Clear();
        Selected = -1;
        _type = type;
        Dirty = false;
        Check();
        int here = Route.Waypoints.Count(IsHere);
        Note = here == Route.Count ? $"{Route.Count} waypoints" : $"{here} of {Route.Count} waypoints are in this dungeon; the others are kept";
    }

    public void Saved() => Dirty = false;

    public void Select(int index)
    {
        Selected = index >= 0 && index < Route.Count ? index : -1;
        Version++;
    }

    /// <summary>Adds a waypoint after the picked one (or at the end) and picks it. Returns how many were added, turns included.</summary>
    public int Add(Position at) => Add(FindWay(at));

    /// <summary>
    /// The way from the picked waypoint (or the last) to a new one. Up to a second in a big dungeon, so it can be
    /// asked for on a background thread; use it only while <see cref="Version"/> is still the same.
    /// </summary>
    public PlotWay FindWay(Position at)
    {
        at = _walk.MakeRoom(at);
        int before = Selected >= 0 ? Selected : Route.Count - 1;
        List<Position> way = [at];
        string note = "";
        if (FollowRooms && before >= 0 && Leads(Route.Waypoints[before]) && IsHere(Route.Waypoints[before]))
        {
            var from = Route.Waypoints[before].Position;
            if (_walk.Walk(from.Local, at.Local) != WalkResult.Clear)
            {
                if (_walk.Path(from.Local, at.Local, at.Cell) is { Count: > 0 } turns)
                {
                    way = turns.Select(t => t with { Cell = Landblock << 16 | t.Cell & 0xFFFF }).ToList();
                    if (way.Count > 1) note = $"{way.Count - 1} turn{(way.Count == 2 ? "" : "s")} filled in";
                }
                else note = "No way there on foot from the waypoint before: a portal or a jump may lead there";
            }
        }
        return new PlotWay(way, note);
    }

    /// <summary>Puts in a waypoint found by <see cref="FindWay"/>, turns and all.</summary>
    public int Add(PlotWay found)
    {
        Remember();
        var way = found.Places;
        int before = Selected >= 0 ? Selected : Route.Count - 1, put = before + 1;
        Note = found.Note;
        for (int i = 0; i < way.Count; i++) Route.Waypoints.Insert(put + i, NavWaypoint.At(way[i], ""));
        Selected = put + way.Count - 1;
        Changed();
        for (int i = Math.Max(0, before); i < Selected; i++)
            if (_legs[i] == PlotLeg.Blocked && Note.Length == 0) Note = "The red leg can't be walked: try placing points nearer together";
        return way.Count;
    }

    /// <summary>Call once as a drag begins, so undo takes back the whole drag.</summary>
    public void BeginMove() => Remember();

    public void Move(int index, Position at)
    {
        if (index < 0 || index >= Route.Count) return;
        Put(Route.Waypoints[index], at);
        Changed();
    }

    public void Remove(int index)
    {
        if (index < 0 || index >= Route.Count) return;
        Remember();
        Route.Waypoints.RemoveAt(index);
        Selected = Route.Count == 0 ? -1 : Math.Max(0, index - 1);
        Note = "";
        Changed();
    }

    public void Clear()
    {
        if (Route.Count == 0) return;
        Remember();
        Route.Clear();
        Selected = -1;
        Note = "";
        Changed();
    }

    public void Reverse()
    {
        Remember();
        Route.Reverse();
        Selected = -1;
        Changed();
    }

    /// <summary>Changes the picked waypoint: what is done there, and with what.</summary>
    public void Edit(Action<NavWaypoint> change)
    {
        if (Current is not { } w) return;
        Remember();
        change(w);
        Changed();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        (Route.Waypoints, Selected) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Note = "";
        Changed();
    }

    private void Remember()
    {
        _undo.Add((Route.Waypoints.Select(w => w.Clone()).ToList(), Selected));
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
    }

    private void Changed()
    {
        Dirty = true;
        // Plain points are named by their place in the route; the others by what they do.
        for (int i = 0; i < Route.Count; i++)
        {
            var w = Route.Waypoints[i];
            if (w.Name.Length == 0 || w.Name.StartsWith("WP") && int.TryParse(w.Name.AsSpan(2), out _)) w.Name = $"WP{i}";
        }
        Check();
    }

    // ------------------------------------------------------------------ places

    public bool IsHere(NavWaypoint w) => w.Cell >> 16 == Landblock && (w.Cell & 0xFFFF) >= 0x100;

    private static void Put(NavWaypoint w, Position p) => (w.Cell, w.X, w.Y, w.Z) = (p.Cell, p.Local.X, p.Local.Y, p.Local.Z);

    /// <summary>The floor under a spot on the plan (metres from the landblock's corner), the one nearest <paramref name="height"/> of several.</summary>
    public Position? Pick(Vector2 at, float height) =>
        _walk.FloorAt(at, height) is { } floor ? new Position(floor.Cell, new Vector3(at, floor.Z), Quaternion.Identity) : null;

    /// <summary>
    /// A place known only by its coordinates (a .nav file's) as a place in this dungeon: rooms lie well outside
    /// their landblock's own square, so the coordinates alone name a neighbour. Null when no floor is there.
    /// </summary>
    public Position? Settle(Position p)
    {
        if (p.Cell >> 16 == Landblock && (p.Cell & 0xFFFF) >= 0x100) return p;
        var at = p.Global - new Vector3(Plan.BlockX * 192f, Plan.BlockY * 192f, 0);
        return Pick(new Vector2(at.X, at.Y), at.Z) is { } found && MathF.Abs(found.Local.Z - at.Z) <= FloorSlack
            ? found with { Local = at } : null;
    }

    /// <summary>Whether a route is this dungeon's: at least half its waypoints stand on its floors.</summary>
    public bool Holds(NavRoute route) => route.Count > 0 && route.Waypoints.Count(w => Settle(w.Position) is not null) * 2 >= route.Count;

    // ------------------------------------------------------------------ legs

    /// <summary>From a portal or recall the character is elsewhere: there is no walk to the next waypoint.</summary>
    private static bool Leads(NavWaypoint w) => w.Kind is not (NavWaypointKind.Portal or NavWaypointKind.PortalById or NavWaypointKind.Recall);

    private void Check()
    {
        Version++;
        _legs.Clear();
        for (int i = 0; i < Route.Count; i++)
        {
            int next = i + 1 < Route.Count ? i + 1 : Type == NavType.Loop && Route.Count > 2 ? 0 : -1;
            _legs.Add(next < 0 || !Leads(Route.Waypoints[i]) || !IsHere(Route.Waypoints[i]) || !IsHere(Route.Waypoints[next]) ? PlotLeg.Unknown
                : Route.Waypoints[i].Kind == NavWaypointKind.Jump ? PlotLeg.Unknown
                : Walk(Route.Waypoints[i].Position, Route.Waypoints[next].Position));
        }
    }

    private PlotLeg Walk(Position a, Position b)
    {
        if (_walked.TryGetValue((a.Local, b.Local), out var known)) return known;
        if (_walked.Count > 5000) _walked.Clear();
        return _walked[(a.Local, b.Local)] = _walk.Walk(a.Local, b.Local) switch
        {
            WalkResult.Clear => PlotLeg.Clear, WalkResult.Falls => PlotLeg.Drop, _ => PlotLeg.Blocked,
        };
    }
}
