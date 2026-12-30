using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Tests.Automation.Nav;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Automation.VTank;

/// <summary>VirindiTank routes walked by LifeTank's navigation: the waypoint kinds, route types and loading.</summary>
public class VTankRouteTests
{
    // One of each waypoint kind VirindiTank writes.
    private const string EveryKind = "uTank2 NAV 1.2\r\n4\r\n9\r\n" +
        "0\r\n1\r\n2\r\n0\r\n0\r\n" +
        "1\r\n1\r\n2\r\n0\r\n0\r\n2147483111\r\n" +
        "2\r\n1\r\n2\r\n0\r\n0\r\n2645\r\n" +
        "3\r\n1\r\n2\r\n0\r\n0\r\n2500\r\n" +
        "4\r\n1\r\n2\r\n0\r\n0\r\n/ub use Monroe\r\n" +
        "5\r\n1\r\n2\r\n0\r\n0\r\n2147483222\r\nArchmage\r\n" +
        "7\r\n1\r\n2\r\n0\r\n0\r\nWarden\r\n37\r\nFalse\r\n0\r\n0\r\n0\r\n" +
        "8\r\n1\r\n2\r\n0\r\n0\r\n" +
        "9\r\n1\r\n2\r\n0\r\n0\r\n270\r\nTrue\r\n500\r\n";

    [Fact]
    public void Every_VTank_waypoint_keeps_its_kind()
    {
        var route = VTankNav.Parse(EveryKind).ToNavRoute("All", out var type);

        Assert.Equal(NavType.Normal, type);
        Assert.True(route.StartAtFirst);
        Assert.Equal(
            [NavWaypointKind.Point, NavWaypointKind.PortalById, NavWaypointKind.Recall, NavWaypointKind.Pause, NavWaypointKind.Chat,
             NavWaypointKind.OpenVendor, NavWaypointKind.NpcTalk, NavWaypointKind.Checkpoint, NavWaypointKind.Jump],
            route.Waypoints.Select(w => w.Kind));
        var w = route.Waypoints;
        Assert.Equal(2147483111u, w[1].ObjectId);
        Assert.Equal(2645u, w[2].SpellId);
        Assert.Equal(2.5, w[3].Pause);
        Assert.Equal("/ub use Monroe", w[4].Text);
        Assert.Equal(("Archmage", 2147483222u), (w[5].Target, w[5].ObjectId));
        Assert.Equal(("Warden", 37), (w[6].Target, w[6].ObjectClass));
        Assert.Equal((270.0, true, 500.0), (w[8].Heading, w[8].Shift, w[8].HoldMs));
    }

    [Fact]
    public void New_kinds_save_and_read_back_and_old_routes_still_read()
    {
        var route = VTankNav.Parse(EveryKind).ToNavRoute("All", out _);
        var back = NavRoute.FromJson(route.ToJson())!;
        Assert.Equal(route.Waypoints.Select(w => (w.Kind, w.Text, w.Target, w.ObjectId, w.ObjectClass, w.Heading, w.Shift, w.HoldMs, w.Pause)),
            back.Waypoints.Select(w => (w.Kind, w.Text, w.Target, w.ObjectId, w.ObjectClass, w.Heading, w.Shift, w.HoldMs, w.Pause)));
        Assert.True(back.StartAtFirst);

        // A route saved before these kinds existed.
        var old = NavRoute.FromJson("""{"Name":"Old","Waypoints":[{"Name":"P","Cell":2847146009,"X":1,"Y":2,"Z":3,"Kind":"Portal","Target":"Town","SpellId":0,"Pause":0}]}""")!;
        Assert.Equal(NavWaypointKind.Portal, old.Waypoints[0].Kind);
        Assert.Equal("", old.Waypoints[0].Text);
        Assert.False(old.StartAtFirst);
    }

    [Fact]
    public void Linear_goes_back_and_forth_and_circular_loops()
    {
        Assert.Equal(NavType.Reverse, Kind(2));
        Assert.Equal(NavType.Loop, Kind(1));
        Assert.Equal(NavType.Normal, Kind(4));

        static NavType Kind(int type)
        {
            VTankNav.Parse($"uTank2 NAV 1.2\n{type}\n1\n0\n1\n2\n0\n0\n").ToNavRoute("x", out var t);
            return t;
        }
    }

    private static NavSim Walk(NavType type, params NavWaypoint[] points)
    {
        var sim = new NavSim();
        sim.Nav.SetRoute(new NavRoute { Name = "Test", Waypoints = points.ToList() });
        sim.Nav.Settings.NavType = type;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        return sim;
    }

    private static NavWaypoint Wp(float x, float y, NavWaypointKind kind = NavWaypointKind.Point, Action<NavWaypoint>? set = null)
    {
        var wp = NavWaypoint.At(NavSim.At(0xA9, 0xB4, x, y), kind.ToString());
        wp.Kind = kind;
        set?.Invoke(wp);
        return wp;
    }

    [Fact]
    public void Chat_waypoints_send_their_line_and_go_on()
    {
        var sim = Walk(NavType.Normal, Wp(10, 10), Wp(20, 10, NavWaypointKind.Chat, w => w.Text = "/tell Someone hi"), Wp(30, 10));
        sim.Run(5, () => sim.Nav.CurrentIndex == 2);
        Assert.Contains("Chat /tell Someone hi", sim.Host.Sent);
        Assert.Equal(2, sim.Nav.CurrentIndex);
    }

    [Fact]
    public void Chat_and_pause_steps_after_a_portal_are_done_where_the_character_comes_out()
    {
        // As VTank records them: the steps after the portal still have the place in front of it.
        var sim = new NavSim();
        var far = NavSim.At(0x59, 0x52, 30, 60);
        sim.Host.Add(new AcClient.Core.World.WorldObject(0x70000001) { Name = "Inner Sanctum", Type = AcClient.Core.World.ItemType.Portal, Position = NavSim.At(0xA9, 0xB4, 20, 10) });
        var inside = NavWaypoint.At(NavSim.At(0x59, 0x52, 30, 75), "inside");
        sim.Nav.SetRoute(new NavRoute
        {
            StartAtFirst = true,
            Waypoints =
            [
                Wp(20, 10, NavWaypointKind.Portal, w => w.Target = "Inner Sanctum"),
                Wp(20, 10, NavWaypointKind.Pause, w => w.Pause = 1),
                Wp(20, 10, NavWaypointKind.Chat, w => w.Text = "/say here"),
                inside,
            ],
        });
        sim.Nav.Settings.NavType = NavType.Normal;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        sim.Run(8, () => sim.Host.Sent.Any(s => s.Contains("Use")));
        Assert.False(sim.Nav.RouteDone);
        sim.Host.PlacePlayer(far);
        sim.Run(20, () => sim.Nav.RouteDone);
        Assert.Contains("Chat /say here", sim.Host.Sent);

        // At its end the route is VTank's "nav empty": switching nav on doesn't walk it again, starting it does.
        Assert.True(sim.Nav.RouteDone);
        Assert.Equal(4, sim.Nav.Route.Count);
        sim.Nav.SetEnableNav(true);
        Assert.False(sim.Nav.WantsControl(sim.Engine.Context));
        sim.Nav.StartWalking();
        Assert.False(sim.Nav.RouteDone);
        Assert.True(sim.Nav.WantsControl(sim.Engine.Context));
    }

    [Fact]
    public void UtilityBelt_use_lines_are_done_here()
    {
        var sim = new NavSim();
        sim.Host.Add(new WorldObject(0x7000_0005) { Name = "Monroe", Type = ItemType.Creature, Position = NavSim.At(0xA9, 0xB4, 22, 10) });
        sim.Nav.SetRoute(new NavRoute { Waypoints = [Wp(10, 10), Wp(20, 10, NavWaypointKind.Chat, w => w.Text = "/ub use Monroe"), Wp(30, 10)] });
        sim.Nav.Settings.NavType = NavType.Normal;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        sim.Run(5, () => sim.Nav.CurrentIndex == 2);
        Assert.Contains("Use 70000005", sim.Host.Sent);
        Assert.DoesNotContain(sim.Host.Sent, s => s.StartsWith("Chat"));
    }

    [Fact]
    public void Pause_waypoints_stand_still()
    {
        var sim = Walk(NavType.Normal, Wp(10, 10), Wp(20, 10, NavWaypointKind.Pause, w => w.Pause = 3), Wp(30, 10));
        sim.Run(5, () => sim.Nav.CurrentIndex == 2);
        Assert.Equal(2, sim.Nav.CurrentIndex);
        var at = sim.Player;
        sim.Run(2);
        Assert.True(NavGeometry.Distance2D(at, sim.Player) < 0.5f); // still waiting
        sim.Run(2);
        Assert.True(NavGeometry.Distance2D(at, sim.Player) > 1f);   // walking again
    }

    [Fact]
    public void Jump_waypoints_face_their_heading_then_jump()
    {
        var sim = Walk(NavType.Normal, Wp(10, 10), Wp(20, 10, NavWaypointKind.Jump, w => { w.Heading = 180; w.HoldMs = 500; }), Wp(30, 10));
        sim.Run(5, () => sim.Host.Sent.Contains("Jump"));
        Assert.Contains("Jump", sim.Host.Sent);
        Assert.Equal(0.5f, sim.Host.LastJumpPower!.Value, 2);
        Assert.Equal(MathF.PI, sim.Host.FakeSteering.Heading!.Value, 2);
        Assert.True(sim.Host.FakeSteering.Running); // a running jump: shift not held
        sim.Run(3, () => sim.Nav.CurrentIndex == 2);
        Assert.Equal(2, sim.Nav.CurrentIndex);
    }

    [Fact]
    public void Npc_waypoints_use_the_npc_and_wait_for_the_use_to_finish()
    {
        var sim = new NavSim();
        sim.Host.Add(new WorldObject(0x7000_0009) { Name = "Warden", Type = ItemType.Creature, Position = NavSim.At(0xA9, 0xB4, 23, 11) });
        sim.Host.Add(new WorldObject(0x5000_0009) { Name = "Warden", Type = ItemType.Creature, Position = NavSim.At(0xA9, 0xB4, 21, 10) }); // a player of that name
        sim.Nav.SetRoute(new NavRoute { Waypoints = [Wp(10, 10), Wp(20, 10, NavWaypointKind.NpcTalk, w => { w.Target = "Warden"; w.ObjectClass = 37; }), Wp(30, 10)] });
        sim.Nav.Settings.NavType = NavType.Normal;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        sim.Run(5, () => sim.Host.Sent.Contains("Use 70000009"));
        Assert.Contains("Use 70000009", sim.Host.Sent);
        sim.Run(3);
        Assert.Equal(1, sim.Nav.CurrentIndex); // waiting for the use
        sim.Host.RaiseUseDone();
        sim.Run(1);
        Assert.Equal(1, sim.Nav.CurrentIndex); // letting the NPC talk
        sim.Run(2);
        Assert.Equal(2, sim.Nav.CurrentIndex);
    }

    [Fact]
    public void Missing_npcs_are_looked_for_again_then_skipped()
    {
        var sim = Walk(NavType.Normal, Wp(10, 10), Wp(20, 10, NavWaypointKind.NpcTalk, w => w.Target = "Nobody"), Wp(30, 10));
        sim.Run(5, () => sim.Nav.CurrentIndex == 1);
        sim.Run(3, () => sim.Nav.CurrentIndex == 2);
        sim.Run(2);
        Assert.Equal(1, sim.Nav.CurrentIndex);
        sim.Run(6, () => sim.Nav.CurrentIndex == 2);
        Assert.Equal(2, sim.Nav.CurrentIndex);
    }

    [Fact]
    public void Once_routes_start_at_the_first_waypoint_and_say_when_they_end()
    {
        var sim = new NavSim();
        bool ended = false;
        sim.Nav.RouteEnded += () => ended = true;
        var route = new NavRoute { StartAtFirst = true, Waypoints = [Wp(40, 10), Wp(12, 10)] };
        sim.Nav.SetRoute(route);
        sim.Nav.Settings.NavType = NavType.Normal;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        sim.Step();
        Assert.Equal(0, sim.Nav.CurrentIndex); // not the nearer second one
        sim.Run(20, () => ended);
        Assert.True(ended);
        Assert.False(sim.Nav.Settings.EnableNav);
    }

    [Fact]
    public void Follow_routes_follow_their_character()
    {
        var sim = new NavSim();
        sim.Nav.Import(VTankNav.Parse("uTank2 NAV 1.2\n3\nSome Player\n1342177281\n"), "Follow", enable: true);
        Assert.Equal("Some Player", sim.Nav.Settings.FollowName);
        Assert.True(sim.Nav.Settings.EnableFollow);
        Assert.False(sim.Nav.Settings.EnableNav);
    }

    [Fact]
    public void Lt_nav_load_reads_a_route_from_the_folder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "virindi-vtank-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "My Route.nav"), EveryKind);
            var sim = new NavSim();
            sim.Nav.Settings.VTankFolder = folder;
            var replies = new List<string>();
            Assert.True(sim.Nav.TryCommand(sim.Engine.Context, "nav", ["load", "my", "route"], replies.Add));
            Assert.Equal(9, sim.Nav.Route.Count);
            Assert.True(sim.Nav.Settings.EnableNav);
            Assert.Contains("9 waypoints", replies[^1]);

            Assert.True(sim.Nav.TryCommand(sim.Engine.Context, "nav", ["load", "nothing"], replies.Add));
            Assert.StartsWith("No route", replies[^1]);
            // "/vt nav load" in a chat line (metas, routes) does the same.
            Assert.True(VTankChatCommands.TryRun(sim.Engine.Context, "/vt nav load My Route", replies.Add));
            Assert.Contains("9 waypoints", replies[^1]);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Vt_jump_lines_read()
    {
        Assert.True(VTankChatCommands.TryParseJump("/vt jump 180 true 50", out var j));
        Assert.Equal(new VTankChatCommands.JumpCommand(180, true, 50), j);
        Assert.True(VTankChatCommands.TryParseJump("/vt jumps 90", out j));
        Assert.True(j.Shift);
        Assert.False(VTankChatCommands.TryParseJump("/vt opt set enablecombat true", out _));
    }

    [Fact]
    public void Every_real_route_imports()
    {
        foreach (var file in VTankFiles.All("*.nav"))
        {
            var nav = VTankNav.Parse(File.ReadAllBytes(file));
            var route = nav.ToNavRoute(Path.GetFileNameWithoutExtension(file), out _);
            Assert.Equal(nav.Points.Count, route.Count);
            Assert.NotNull(NavRoute.FromJson(route.ToJson()));
            for (int i = 0; i < route.Count; i++)
                Assert.True(route.Waypoints[i].Kind != NavWaypointKind.Point || nav.Points[i].Type == VTankPointType.Point, file);
        }
    }
}
