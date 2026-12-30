using System.Numerics;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Physics;
using AcClient.Core.World;
using AcClient.Core.World.Map;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation.Nav;

/// <summary>Routes drawn on a dungeon's plan, and .nav files written from them.</summary>
public class RoutePlotterTests(ITestOutputHelper output)
{
    private static bool HasDats => File.Exists(TestDats.File("client_cell_1.dat"));

    private static List<Position> Spots(RoutePlotter p) =>
        p.Plan.Floors.GroupBy(f => f.Cell).Select(g => g.MaxBy(f => Vector3.Cross(f.B - f.A, f.C - f.A).Length()))
            .Select(f => p.Pick(new Vector2(f.Middle.X, f.Middle.Y), f.Middle.Z)).OfType<Position>().ToList();

    [Theory]
    [InlineData(0x0002)]
    [InlineData(0x0007)]
    [InlineData(0x01F5)]
    public void A_far_room_is_reached_by_turns_that_can_be_walked(int block)
    {
        if (!HasDats) return;
        using var dats = new DatCollection(TestDats.Folder);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var plotter = RoutePlotter.Load(new CellLibrary(dats), new CollisionLibrary(dats.Portal), (uint)block);
        long loaded = clock.ElapsedMilliseconds;
        var spots = Spots(plotter);
        Assert.NotEmpty(spots);
        Assert.All(spots, s => Assert.Equal((uint)block, s.Cell >> 16));

        var random = new Random(5);
        int legs = 0, bad = 0, turns = 0, none = 0, drops = 0;
        for (int i = 0; i < 20; i++)
        {
            plotter.Clear();
            plotter.Add(spots[random.Next(spots.Count)]);
            turns += plotter.Add(spots[random.Next(spots.Count)]) - 1;
            if (plotter.Note.StartsWith("No way")) { none++; continue; }
            legs += plotter.Route.Count - 1;
            bad += plotter.Legs.Take(plotter.Route.Count - 1).Count(l => l == PlotLeg.Blocked);
            drops += plotter.Legs.Take(plotter.Route.Count - 1).Count(l => l == PlotLeg.Drop);
        }
        output.WriteLine($"{block:X4}: loaded in {loaded} ms, {plotter.Plan.Floors.Count} floor pieces, {spots.Count} rooms; {turns} turns, {bad} of {legs} legs blocked, {drops} drops, {none} pairs without a way; all in {clock.ElapsedMilliseconds} ms");
        Assert.True(turns > 0);
        Assert.True(bad == 0, $"{bad} of {legs} legs are blocked");
    }

    /// <summary>A floor 20 by 6 with a pit across it, a wall with a gap, a crate and two steps up.</summary>
    [Fact]
    public void A_walk_goes_round_pits_and_walls_up_steps_and_falls_only_when_it_must()
    {
        var walk = new FloorWalk();
        void Flat(float x0, float y0, float x1, float y1, float z, bool thing = false) =>
            walk.Add([new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y0, z), new(x1, y1, z), new(x0, y1, z)], 0x00020100, thing);
        void Wall(float x, float y0, float y1, float z0, float z1) =>
            walk.Add([new(x, y0, z0), new(x, y1, z0), new(x, y1, z1), new(x, y0, z0), new(x, y1, z1), new(x, y0, z1)], 0x00020100);
        Flat(0, 0, 5, 6, 0);
        Flat(5, 4, 8, 6, 0); // the way past the pit
        Flat(5, 0, 8, 4, -5);
        Wall(5, 0, 4, -5, 0);
        Wall(8, 0, 4, -5, 0);
        Flat(8, 0, 20, 6, 0);
        Wall(12, 1.5f, 6, 0, 3); // a gap of a metre and a half at the south
        Flat(16, 0, 17, 6, 0.5f, thing: true);
        Flat(17, 0, 20, 6, 1);
        Vector3 west = new(2, 2, 0), past = new(10, 2, 0), east = new(19, 5, 1), pit = new(6.5f, 2, -5);
        Assert.Equal(WalkResult.Blocked, walk.Walk(west, past));
        Assert.Equal(WalkResult.Falls, walk.Walk(west, pit));
        Assert.Equal(WalkResult.Blocked, walk.Walk(pit, west));
        Assert.Null(walk.Path(pit, west, 0x00020100));
        var way = walk.Path(west, east, 0x00020100)!;
        Assert.Equal(east, way[^1].Local);
        Assert.Contains(way, p => p.Local.Y > 4 && p.Local.X < 9);
        Assert.Contains(way, p => p.Local.Y < 1.5f && p.Local.X is > 10 and < 14);
        var at = west;
        foreach (var p in way) { Assert.Equal(WalkResult.Clear, walk.Walk(at, p.Local)); at = p.Local; }
        var down = walk.Path(west, pit, 0x00020100)!;
        Assert.InRange(down.Count, 1, 3);
        Assert.Equal(pit, down[^1].Local);
    }

    [Fact]
    public void Points_go_in_after_the_picked_one_and_everything_can_be_undone()
    {
        if (!HasDats) return;
        using var dats = new DatCollection(TestDats.Folder);
        var plotter = RoutePlotter.Load(new CellLibrary(dats), new CollisionLibrary(dats.Portal), 0x0002);
        plotter.FollowRooms = false;
        var s = Spots(plotter);
        plotter.Add(s[0]);
        plotter.Add(s[1]);
        plotter.Select(0);
        plotter.Add(s[2]);
        Assert.Equal([s[0].Local, s[2].Local, s[1].Local], plotter.Route.Waypoints.Select(w => w.Position.Local));
        Assert.Equal(["WP0", "WP1", "WP2"], plotter.Route.Waypoints.Select(w => w.Name));
        Assert.Equal(1, plotter.Selected);
        Assert.Equal(PlotLeg.Unknown, plotter.Legs[2]);
        plotter.Type = NavType.Loop;
        Assert.NotEqual(PlotLeg.Unknown, plotter.Legs[2]);

        plotter.Edit(w => { w.Kind = NavWaypointKind.Portal; w.Target = "Surface"; });
        Assert.Equal(PlotLeg.Unknown, plotter.Legs[1]); // the portal takes it elsewhere
        plotter.BeginMove();
        plotter.Move(1, s[3]);
        plotter.Move(1, s[4]);
        plotter.Undo(); // the whole drag
        Assert.Equal(s[2].Local, plotter.Route.Waypoints[1].Position.Local);
        plotter.Undo();
        Assert.Equal(NavWaypointKind.Point, plotter.Route.Waypoints[1].Kind);
        plotter.Remove(0);
        Assert.Equal(2, plotter.Route.Count);
        for (int i = 0; i < 10; i++) plotter.Undo();
        Assert.Equal(0, plotter.Route.Count);
        Assert.False(plotter.CanUndo);
    }

    [Fact]
    public void A_nav_file_written_and_read_again_is_the_same_route_in_the_same_rooms()
    {
        if (!HasDats) return;
        using var dats = new DatCollection(TestDats.Folder);
        var plotter = RoutePlotter.Load(new CellLibrary(dats), new CollisionLibrary(dats.Portal), 0x0002);
        foreach (var s in Spots(plotter).Take(12)) plotter.Add(s);
        var file = VTankNav.Parse(VTankNav.FromRoute(plotter.Route, NavType.Loop).Write());
        Assert.Equal(VTankNavType.Circular, file.Type);
        var read = file.ToNavRoute("x", out var type);
        Assert.True(plotter.Holds(read));
        var again = RoutePlotter.Load(new CellLibrary(dats), new CollisionLibrary(dats.Portal), 0x0002);
        again.Open(read, type);
        Assert.False(again.Dirty);
        Assert.All(again.Route.Waypoints, w => Assert.True(again.IsHere(w)));
        foreach (var (a, b) in plotter.Route.Waypoints.Zip(again.Route.Waypoints)) Assert.InRange(Vector3.Distance(a.Position.Local, b.Position.Local), 0, 0.02f);
        // Another dungeon's plan doesn't take it for its own.
        Assert.False(RoutePlotter.Load(new CellLibrary(dats), new CollisionLibrary(dats.Portal), 0x01F5).Holds(read));
    }

    [Fact]
    public void Every_kind_of_waypoint_survives_the_file()
    {
        NavWaypoint At(NavWaypointKind kind) => new() { Cell = 0x00020101, X = 30, Y = -40, Z = -6, Kind = kind };
        NavWaypoint With(NavWaypointKind kind, Action<NavWaypoint> set) { var w = At(kind); set(w); return w; }
        var route = new NavRoute { Waypoints =
        [
            At(NavWaypointKind.Point), At(NavWaypointKind.Checkpoint),
            With(NavWaypointKind.Portal, w => w.Target = "Surface"),
            With(NavWaypointKind.NpcTalk, w => { w.Target = "Someone"; w.VTankTarget = [-101.5, -96.25, 0.5]; }),
            With(NavWaypointKind.PortalById, w => w.ObjectId = 0x80001234), With(NavWaypointKind.OpenVendor, w => { w.ObjectId = 0x70002001; w.Target = "Shop"; }),
            With(NavWaypointKind.Recall, w => w.SpellId = 2645), With(NavWaypointKind.Chat, w => w.Text = "/say hi\nthere"),
            With(NavWaypointKind.Jump, w => { w.Heading = 270; w.Shift = true; w.HoldMs = 850; }), With(NavWaypointKind.Pause, w => w.Pause = 2.5),
            With(NavWaypointKind.Point, w => w.Pause = 3), // becomes a point and a pause
        ] };
        string text = VTankNav.FromRoute(route, NavType.Normal).Write();
        Assert.StartsWith("uTank2 NAV 1.2\r\n4\r\n12\r\n0\r\n", text);
        var read = VTankNav.Parse(text).ToNavRoute("x", out var type).Waypoints;
        Assert.Equal(NavType.Normal, type);
        Assert.Equal(route.Waypoints.Select(w => w.Kind).Append(NavWaypointKind.Pause), read.Select(w => w.Kind));
        Assert.Equal("Surface", read[2].Target);
        Assert.Equal(14, read[2].ObjectClass);
        Assert.Equal(30 / 240.0 - 101.95, read[2].VTankTarget![0], 6); // beside the waypoint itself
        Assert.Equal([-101.5, -96.25, 0.5], read[3].VTankTarget!);
        Assert.Equal(0x80001234u, read[4].ObjectId);
        Assert.Equal("Shop", read[5].Target);
        Assert.Equal(2645u, read[6].SpellId);
        Assert.Equal("/say hi there", read[7].Text);
        Assert.Equal((270, true, 850), (read[8].Heading, read[8].Shift, read[8].HoldMs));
        Assert.Equal(2.5, read[9].Pause);
        Assert.Equal(3, read[11].Pause);
    }

    /// <summary>The player's own files, when there are any: written back they come out line for line, but for how a number is spelt.</summary>
    [Fact]
    public void Real_nav_files_write_back_the_same()
    {
        const string folder = @"C:\Turbine\Plugins-Dev\VirindiTank";
        if (!Directory.Exists(folder)) return;
        int same = 0, other = 0;
        foreach (string path in Directory.EnumerateFiles(folder, "*.nav", SearchOption.AllDirectories))
        {
            string text = VTankText.Decode(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            VTankNav nav;
            try { nav = VTankNav.Parse(text); } catch (FormatException) { continue; }
            string[] a = text.TrimEnd('\n').Split('\n'), b = nav.Write().Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            bool equal = a.Length == b.Length && a.Zip(b).All(p => p.First == p.Second
                || double.TryParse(p.First, System.Globalization.CultureInfo.InvariantCulture, out double x) && double.TryParse(p.Second, System.Globalization.CultureInfo.InvariantCulture, out double y) && Math.Abs(x - y) < 1e-9);
            if (equal) same++; else other++;
        }
        output.WriteLine($"{same} the same, {other} not");
        Assert.Equal(0, other);
    }

    [Fact]
    public void Rooms_things_stand_in_come_from_the_place_list()
    {
        const string json = """
            {"locations":[
              {"name":"Surface","type":"Portal","cell":"000202C8","dest":{"cell":"26E5001D"}},
              {"name":"Hole","type":"Portal","cell":"A9B40011","ns":1,"ew":2,"dest":{"cell":"00020110"}},
              {"name":"Hole","type":"Portal","cell":"A9B40012","ns":1,"ew":3,"dest":{"cell":"00020110"}},
              {"name":"Keeper","type":"NPC","cell":"00020111"},
              {"name":"Elsewhere","type":"NPC","cell":"00030111"}]}
            """;
        Assert.Equal([new(PlaceKind.Portal, "Surface", 0x000202C8) { Exit = new PortalExit(new MapCoordinates(81.7f, -71.2f)) }, new(PlaceKind.Dungeon, "Entrance", 0x00020110), new RoomMark(PlaceKind.Npc, "Keeper", 0x00020111)], MapPlaces.Rooms(json, 2));
    }
}
