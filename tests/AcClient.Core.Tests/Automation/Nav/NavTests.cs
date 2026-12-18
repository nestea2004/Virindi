using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using AcClient.Core.World;
using Xunit;

namespace AcClient.Core.Tests.Automation.Nav;

/// <summary>A pretend world for navigation: the engine ticks every 0.1 s and the player runs where the steering points.</summary>
internal sealed class NavSim
{
    public static readonly DateTime T0 = new(2026, 1, 1);
    public readonly FakeBotHost Host = new();
    public readonly BotEngine Engine;
    public readonly NavModule Nav;
    public readonly StickNavModule Stick;
    public readonly FollowNavModule Follow;
    public DateTime Now = T0;
    /// <summary>Metres a second the player runs (0 = stuck against a wall).</summary>
    public float Speed = 6f;

    public NavSim(params BotModule[] extra)
    {
        Engine = new BotEngine(Host, [new NavModule(), new StickNavModule(), new FollowNavModule(), .. extra]);
        Nav = Engine.Module<NavModule>();
        Stick = Engine.Module<StickNavModule>();
        Follow = Engine.Module<FollowNavModule>();
        Host.PlacePlayer(At(0xA9, 0xB4, 10, 10));
    }

    public Position Player => Host.NavPosition!.Value;

    public static Position At(int lbx, int lby, float x, float y) =>
        NavGeometry.Offset(new Position(((uint)lbx << 24) | ((uint)lby << 16) | 1, Vector3.Zero, Quaternion.Identity), new Vector2(x, y));

    public void Step()
    {
        Engine.Tick(Now);
        if (Host.FakeSteering.Running && Host.FakeSteering.Heading is { } h && Speed > 0)
            Host.PlacePlayer(NavGeometry.Move(Player, h, Speed * 0.1f));
        Now = Now.AddSeconds(0.1);
    }

    public void Run(double seconds, Func<bool>? until = null)
    {
        for (int i = 0; i < seconds * 10; i++)
        {
            Step();
            if (until?.Invoke() == true) return;
        }
    }

    public void Route(NavType type, params Position[] points)
    {
        var route = new NavRoute { Name = "Test" };
        foreach (var p in points) route.Add(p);
        Nav.SetRoute(route);
        Nav.Settings.NavType = type;
        Nav.SetEnableNav(true);
    }

    /// <summary>The waypoint indices in the order they became current, while running for <paramref name="seconds"/>.</summary>
    public List<int> Visits(double seconds)
    {
        var seen = new List<int>();
        for (int i = 0; i < seconds * 10; i++)
        {
            Step();
            if (Nav.CurrentIndex >= 0 && (seen.Count == 0 || seen[^1] != Nav.CurrentIndex)) seen.Add(Nav.CurrentIndex);
        }
        return seen;
    }
}

public class NavGeometryTests
{
    [Fact]
    public void Headings_and_distances_cross_landblock_edges()
    {
        var west = NavSim.At(0xA9, 0xB4, 190, 10);
        var east = NavSim.At(0xAA, 0xB4, 2, 10);
        Assert.Equal(0xAAu, east.Cell >> 24);
        Assert.Equal(4f, NavGeometry.Distance2D(west, east), 3);
        Assert.Equal(MathF.PI / 2, NavGeometry.HeadingTo(west, east), 3);
        Assert.Equal(3 * MathF.PI / 2, NavGeometry.HeadingTo(east, west), 3);

        var south = NavSim.At(0xA9, 0xB4, 10, 190);
        var north = new Position(0xA9B50001, new Vector3(10, 2, 0), Quaternion.Identity);
        Assert.Equal(4f, NavGeometry.Distance2D(south, north), 3);
        Assert.Equal(0f, NavGeometry.HeadingTo(south, north), 3);
        Assert.Equal(MathF.PI, NavGeometry.HeadingTo(north, south), 3);

        // Diagonally across a corner: south-west.
        var corner = new Position(0xA9B40001, new Vector3(1, 1, 0), Quaternion.Identity);
        var sw = new Position(0xA8B30040, new Vector3(190, 190, 0), Quaternion.Identity);
        Assert.Equal(225f, NavGeometry.Degrees(NavGeometry.HeadingTo(corner, sw)), 1);
        Assert.Equal(MathF.Sqrt(18), NavGeometry.Distance2D(corner, sw), 3);
    }

    [Fact]
    public void Indoor_cells_use_their_landblock_frame()
    {
        var a = new Position(0x01D90105, new Vector3(50, 60, -12), Quaternion.Identity);
        var b = new Position(0x01D90131, new Vector3(50, 70, -12), Quaternion.Identity);
        Assert.Equal(10f, NavGeometry.Distance2D(a, b), 3);
        Assert.Equal(0f, NavGeometry.HeadingTo(a, b), 3);
        // Moving indoors keeps the cell (collision decides cells there).
        Assert.Equal(a.Cell, NavGeometry.Move(a, 0, 300).Cell);
    }

    [Fact]
    public void Moving_rebases_onto_the_next_landblock_and_cell()
    {
        var p = NavGeometry.Move(NavSim.At(0xA9, 0xB4, 185, 100), MathF.PI / 2, 10);
        Assert.Equal(0xAAB4u, p.Cell >> 16);
        Assert.Equal(3f, p.Local.X, 3);
        Assert.Equal((uint)(0 * 8 + 100 / 24 + 1), p.Cell & 0xFFFF);
        Assert.Equal(MathF.PI, MathF.Abs(NavGeometry.Wrap(3 * MathF.PI)), 3);
        Assert.Equal(0.5f, NavGeometry.Wrap(0.5f + 4 * MathF.PI), 3);
        Assert.Equal(-MathF.PI / 2, NavGeometry.TurnBetween(0.1f, 0.1f - MathF.PI / 2), 3);
    }

    [Fact]
    public void Coordinates_read_as_loc_does()
    {
        // 0x7F7F is the landblock at the middle of the map: about 0.0N 0.0E around (84, 84).
        var middle = new Position(0x7F7F0001, new Vector3(84, 84, 0), Quaternion.Identity);
        Assert.StartsWith("0.", NavGeometry.Coords(middle));
    }
}

public class NavRouteTests
{
    [Fact]
    public void Routes_round_trip_as_json_and_in_the_profile()
    {
        var route = new NavRoute { Name = "Hills" };
        route.Add(NavSim.At(0xA9, 0xB4, 10, 10));
        var portal = route.Add(new Position(0x01D90105, new Vector3(1, 2, 3), Quaternion.Identity), "Into the hole");
        portal.Kind = NavWaypointKind.Portal;
        portal.Target = "Portal to Hole";
        portal.Pause = 2;

        var back = NavRoute.FromJson(route.ToJson())!;
        Assert.Equal("Hills", back.Name);
        Assert.Equal(2, back.Count);
        Assert.Equal("WP0", back.Waypoints[0].Name);
        Assert.Equal(0x01D90105u, back.Waypoints[1].Cell);
        Assert.Equal(NavWaypointKind.Portal, back.Waypoints[1].Kind);
        Assert.Equal("Portal to Hole", back.Waypoints[1].Target);
        Assert.Equal(new Vector3(1, 2, 3), back.Waypoints[1].Position.Local);
        Assert.Null(NavRoute.FromJson("not json"));
        Assert.Equal("a b", NavRoute.FileName(" a/b?"[..2] + " b"));

        var sim = new NavSim();
        sim.Nav.SetRoute(route);
        sim.Nav.Settings.NavType = NavType.Reverse;
        var again = new BotEngine(new FakeBotHost(), [new NavModule()], BotProfile.FromJson(sim.Engine.Save().ToJson()));
        var nav = again.Module<NavModule>();
        Assert.Equal(NavType.Reverse, nav.Settings.NavType);
        Assert.Equal(2, nav.Route.Count);
        Assert.Equal("Portal to Hole", nav.Route.Waypoints[1].Target);
    }

    [Fact]
    public void Nearest_waypoint_counts_across_landblocks()
    {
        var route = new NavRoute();
        route.Add(NavSim.At(0xA9, 0xB4, 100, 100));
        route.Add(NavSim.At(0xAA, 0xB4, 5, 10));
        Assert.Equal(1, route.Nearest(NavSim.At(0xA9, 0xB4, 185, 10)));
        Assert.Equal(-1, new NavRoute().Nearest(NavSim.At(0xA9, 0xB4, 0, 0)));
    }
}

public class NavModuleTests
{
    [Fact]
    public void Steers_toward_the_waypoint_across_a_landblock_edge_and_arrives()
    {
        var sim = new NavSim();
        sim.Host.PlacePlayer(NavSim.At(0xA9, 0xB4, 180, 50));
        sim.Route(NavType.Normal, NavSim.At(0xAA, 0xB4, 10, 50));
        sim.Engine.Start();
        sim.Step();
        Assert.Equal(MacroState.Nav, sim.Engine.State);
        Assert.Equal(MathF.PI / 2, sim.Host.FakeSteering.Heading!.Value, 2);
        Assert.True(sim.Host.FakeSteering.Running);

        sim.Run(10, () => !sim.Nav.Settings.EnableNav);
        Assert.False(sim.Nav.Settings.EnableNav); // a Normal route turns navigation off at its end
        Assert.False(sim.Host.FakeSteering.IsSteering);
        Assert.True(NavGeometry.Distance2D(sim.Player, NavSim.At(0xAA, 0xB4, 10, 50)) <= 2.5f);
        Assert.Contains(sim.Engine.LogLines, l => l.Text.StartsWith("End of route"));
    }

    [Fact]
    public void Loop_starts_over_at_the_first_waypoint()
    {
        var sim = new NavSim();
        sim.Host.PlacePlayer(NavSim.At(0xA9, 0xB4, 10, 2));
        sim.Route(NavType.Loop, NavSim.At(0xA9, 0xB4, 10, 10), NavSim.At(0xA9, 0xB4, 30, 10), NavSim.At(0xA9, 0xB4, 30, 30));
        sim.Engine.Start();
        var visits = sim.Visits(40);
        Assert.Equal([0, 1, 2, 0, 1, 2, 0], visits.Take(7));
    }

    [Fact]
    public void Reverse_walks_back_and_forth()
    {
        var sim = new NavSim();
        sim.Host.PlacePlayer(NavSim.At(0xA9, 0xB4, 10, 2));
        sim.Route(NavType.Reverse, NavSim.At(0xA9, 0xB4, 10, 10), NavSim.At(0xA9, 0xB4, 30, 10), NavSim.At(0xA9, 0xB4, 50, 10));
        sim.Engine.Start();
        var visits = sim.Visits(40);
        Assert.Equal([0, 1, 2, 1, 0, 1, 2], visits.Take(7));
        Assert.True(sim.Nav.Settings.EnableNav);
    }

    [Fact]
    public void Resumes_at_the_nearest_waypoint()
    {
        var sim = new NavSim();
        sim.Host.PlacePlayer(NavSim.At(0xA9, 0xB4, 52, 12));
        sim.Route(NavType.Loop, NavSim.At(0xA9, 0xB4, 10, 10), NavSim.At(0xA9, 0xB4, 30, 10), NavSim.At(0xA9, 0xB4, 50, 10));
        sim.Engine.Start();
        sim.Step();
        Assert.True(sim.Nav.CurrentIndex is 2 or 0); // reached 2 at once and went on to 0
    }

    [Fact]
    public void Waypoint_delay_stands_still_then_goes_on()
    {
        var sim = new NavSim();
        sim.Route(NavType.Loop, NavSim.At(0xA9, 0xB4, 10, 10), NavSim.At(0xA9, 0xB4, 30, 10));
        sim.Nav.Settings.WaypointDelay = 2;
        sim.Engine.Start();
        sim.Step();                       // on WP0 already: pause
        Assert.Equal(MacroState.Idle, sim.Engine.State);
        Assert.False(sim.Host.FakeSteering.IsSteering);
        sim.Run(1.5);
        Assert.Equal(MacroState.Idle, sim.Engine.State);
        sim.Run(1);
        Assert.Equal(MacroState.Nav, sim.Engine.State);
        Assert.Equal(1, sim.Nav.CurrentIndex);
    }

    [Fact]
    public void Stuck_tries_a_jump_then_sidesteps_then_turns_then_skips_the_waypoint()
    {
        var sim = new NavSim { Speed = 0 };
        sim.Route(NavType.Loop, NavSim.At(0xA9, 0xB4, 10, 60), NavSim.At(0xA9, 0xB4, 60, 60));
        sim.Engine.Start();
        sim.Step();
        int first = sim.Nav.CurrentIndex;
        sim.Run(3.2);
        Assert.Contains("Jump", sim.Host.Sent);
        Assert.DoesNotContain("Strafe -1", sim.Host.Sent);
        sim.Run(4.5);
        Assert.Contains("Strafe -1", sim.Host.Sent);
        sim.Run(4.2);
        Assert.Contains("Strafe 0", sim.Host.Sent); // the sidestep ended
        Assert.Contains("Strafe 1", sim.Host.Sent);

        // A turn aside: heading 90° off the waypoint's.
        float toWp = NavGeometry.HeadingTo(sim.Player, sim.Nav.Current!.Position);
        bool turned = false;
        for (int i = 0; i < 60 && !turned; i++)
        {
            sim.Step();
            turned = MathF.Abs(MathF.Abs(NavGeometry.TurnBetween(toWp, sim.Host.FakeSteering.Heading ?? toWp)) - MathF.PI / 2) < 0.01f;
        }
        Assert.True(turned);

        sim.Run(15, () => sim.Nav.CurrentIndex != first);
        Assert.NotEqual(first, sim.Nav.CurrentIndex);
        Assert.Contains(sim.Engine.LogLines, l => l.Text.StartsWith("Stuck"));
    }

    [Fact]
    public void Progress_is_not_stuck_and_the_player_steering_is_not_stuck()
    {
        var sim = new NavSim();
        sim.Route(NavType.Loop, NavSim.At(0xA9, 0xB4, 10, 150), NavSim.At(0xA9, 0xB4, 10, 10));
        sim.Engine.Start();
        sim.Run(10);
        Assert.DoesNotContain("Jump", sim.Host.Sent);

        sim.Speed = 0;
        sim.Host.NavPlayerControlling = true;
        sim.Run(10);
        Assert.DoesNotContain("Jump", sim.Host.Sent);
    }

    [Fact]
    public void Portal_waypoints_use_the_portal_and_wait_for_the_teleport()
    {
        var sim = new NavSim();
        sim.Host.Add(new WorldObject(0x7000_0001) { Name = "Portal to Town", Type = ItemType.Portal, Position = NavSim.At(0xA9, 0xB4, 32, 10) });
        var route = new NavRoute();
        route.Add(NavSim.At(0xA9, 0xB4, 10, 10));
        var portal = route.Add(NavSim.At(0xA9, 0xB4, 30, 10), "Portal");
        portal.Kind = NavWaypointKind.Portal;
        portal.Target = "portal to town";
        route.Add(NavSim.At(0x20, 0x20, 100, 100), "Town");
        sim.Nav.SetRoute(route);
        sim.Nav.Settings.NavType = NavType.Normal;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        sim.Run(8, () => sim.Host.Sent.Contains("Use 70000001"));
        Assert.Contains("Use 70000001", sim.Host.Sent);
        Assert.False(sim.Host.FakeSteering.IsSteering);
        sim.Run(1);
        Assert.Equal(1, sim.Nav.CurrentIndex); // waiting

        sim.Host.NavTeleporting = true;
        sim.Run(1);
        sim.Host.PlacePlayer(NavSim.At(0x20, 0x20, 90, 100));
        sim.Host.NavTeleporting = false;
        sim.Step();
        Assert.Equal(2, sim.Nav.CurrentIndex);
        sim.Step();
        Assert.Equal(MathF.PI / 2, sim.Host.FakeSteering.Heading!.Value, 2);
    }

    [Fact]
    public void Recall_waypoints_cast_and_give_up_after_three_tries()
    {
        var sim = new NavSim();
        var route = new NavRoute();
        var recall = route.Add(NavSim.At(0xA9, 0xB4, 10, 10), "Home");
        recall.Kind = NavWaypointKind.Recall;
        recall.SpellId = 1635;
        route.Add(NavSim.At(0xA9, 0xB4, 40, 10));
        sim.Nav.SetRoute(route);
        sim.Nav.Settings.NavType = NavType.Normal;
        sim.Nav.SetEnableNav(true);
        sim.Engine.Start();
        sim.Step();
        Assert.Contains("Cast 1635", sim.Host.Sent);
        sim.Run(80);
        Assert.Equal(3, sim.Host.Sent.Count(s => s == "Cast 1635"));
        Assert.Contains(sim.Engine.LogLines, l => l.Text.Contains("no teleport"));
    }

    [Fact]
    public void Records_a_waypoint_every_interval_with_the_macro_stopped()
    {
        var sim = new NavSim();
        sim.Nav.Settings.RecordDistance = 10;
        sim.Nav.StartRecording(sim.Host);
        Assert.Single(sim.Nav.Route.Waypoints);
        for (int i = 0; i < 26; i++)
        {
            sim.Host.PlacePlayer(NavGeometry.Move(sim.Player, MathF.PI / 2, 1));
            sim.Step();
        }
        sim.Nav.StopRecording();
        sim.Host.PlacePlayer(NavGeometry.Move(sim.Player, MathF.PI / 2, 30));
        sim.Step();
        Assert.Equal(3, sim.Nav.Route.Count);
        Assert.Equal(["WP0", "WP1", "WP2"], sim.Nav.Route.Waypoints.Select(w => w.Name));

        Assert.NotNull(sim.Nav.AddCurrentPosition(sim.Host, "End"));
        Assert.Equal("End", sim.Nav.Route.Waypoints[^1].Name);
        sim.Nav.RemoveAt(0);
        Assert.Equal("WP1", sim.Nav.Route.Waypoints[0].Name);
    }
}

public class StickAndFollowTests
{
    [Fact]
    public void Sticky_returns_to_the_anchor_and_turns_off_when_far()
    {
        var sim = new NavSim();
        sim.Engine.Start();
        Assert.True(sim.Stick.SetSticky(sim.Engine.Context));
        Assert.True(sim.Nav.Settings.EnableSticky);
        var anchor = sim.Player;

        sim.Step();
        Assert.Equal(MacroState.Idle, sim.Engine.State); // on the anchor

        sim.Host.PlacePlayer(NavGeometry.Move(anchor, 0, 8)); // 8 m north
        sim.Step();
        Assert.Equal(MacroState.StickNav, sim.Engine.State);
        Assert.Equal(MathF.PI, sim.Host.FakeSteering.Heading!.Value, 2);
        sim.Run(3, () => sim.Engine.State == MacroState.Idle);
        Assert.Equal(MacroState.Idle, sim.Engine.State);
        Assert.True(NavGeometry.Distance2D(sim.Player, anchor) <= 1.5f);
        Assert.False(sim.Stick.OutOfRange(sim.Engine.Context, 5));

        sim.Host.PlacePlayer(NavGeometry.Move(anchor, 0, 25));
        sim.Step();
        Assert.False(sim.Nav.Settings.EnableSticky);
        Assert.Null(sim.Stick.Anchor);
    }

    [Fact]
    public void Sticky_gives_up_after_the_run_time_and_waits()
    {
        var sim = new NavSim();
        sim.Engine.Start();
        sim.Stick.SetSticky(sim.Engine.Context);
        var anchor = sim.Player;
        sim.Speed = 0;
        sim.Host.PlacePlayer(NavGeometry.Move(anchor, 0, 8));
        sim.Run(5.5);
        Assert.Equal(MacroState.Idle, sim.Engine.State);
        Assert.Contains(sim.Engine.LogLines, l => l.Text.StartsWith("Couldn't get back"));
        sim.Run(10);
        Assert.Equal(MacroState.Idle, sim.Engine.State);
        sim.Run(6);
        Assert.Equal(MacroState.StickNav, sim.Engine.State);
    }

    [Fact]
    public void Follow_catches_up_and_stops_close()
    {
        var sim = new NavSim();
        var buddy = sim.Host.Add(new WorldObject(0x5000_0002) { Name = "Buddy", Type = ItemType.Creature, Position = NavGeometry.Move(sim.Player, MathF.PI / 2, 12) });
        sim.Engine.Start();
        sim.Follow.SetFollow(sim.Engine.Context, "buddy");
        Assert.True(sim.Nav.Settings.EnableFollow);
        sim.Step();
        Assert.Equal(MacroState.FollowNav, sim.Engine.State);
        Assert.Equal(MathF.PI / 2, sim.Host.FakeSteering.Heading!.Value, 2);
        sim.Run(4, () => sim.Engine.State == MacroState.Idle);
        float d = NavGeometry.Distance2D(sim.Player, buddy.Position!.Value);
        Assert.InRange(d, 2f, 3.01f);

        // Within the follow range: stay put.
        buddy.Position = NavGeometry.Move(buddy.Position!.Value, 0, 1.5f);
        sim.Run(1);
        Assert.Equal(MacroState.Idle, sim.Engine.State);

        // Gone far: follow again; too far: lost.
        buddy.Position = NavGeometry.Move(buddy.Position!.Value, 0, 10);
        sim.Step();
        Assert.Equal(MacroState.FollowNav, sim.Engine.State);
        buddy.Position = NavGeometry.Move(buddy.Position!.Value, 0, 200);
        sim.Run(1);
        Assert.Equal(MacroState.Idle, sim.Engine.State);
        Assert.Contains(sim.Engine.LogLines, l => l.Text.StartsWith("Can't see"));
    }

    private sealed class Combat : BotModule
    {
        public bool Wants;
        public override MacroState State => MacroState.Combat;
        public override int Priority => 40;
        public override bool WantsControl(BotContext ctx) => Wants;
        public override BotStatus Tick(BotContext ctx) => Wants ? BotStatus.Running : BotStatus.Done;
    }

    [Fact]
    public void Follow_gives_way_to_combat_unless_told_to_follow_in_combat()
    {
        var combat = new Combat { Wants = true };
        var sim = new NavSim(combat);
        sim.Host.Add(new WorldObject(0x5000_0002) { Name = "Buddy", Type = ItemType.Creature, Position = NavGeometry.Move(sim.Player, 0, 20) });
        sim.Engine.Start();
        sim.Follow.SetFollow(sim.Engine.Context, "Buddy");
        sim.Step();
        Assert.Equal(MacroState.Combat, sim.Engine.State);

        sim.Nav.Settings.NoCombatFollow = true;
        sim.Step();
        Assert.Equal(MacroState.FollowNav, sim.Engine.State);
        sim.Nav.Settings.NoCombatFollow = false;
        sim.Step();
        Assert.NotEqual(MacroState.FollowNav, sim.Engine.State);
    }

    [Fact]
    public void Nav_sticky_and_follow_turn_each_other_off()
    {
        var sim = new NavSim();
        sim.Nav.SetEnableNav(true);
        sim.Stick.SetSticky(sim.Engine.Context);
        Assert.False(sim.Nav.Settings.EnableNav);
        sim.Follow.SetFollow(sim.Engine.Context, "Buddy");
        Assert.False(sim.Nav.Settings.EnableSticky);
        sim.Nav.SetEnableNav(true);
        Assert.False(sim.Nav.Settings.EnableFollow);
    }
}
