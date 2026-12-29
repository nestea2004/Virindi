using AcClient.Core.Automation.Nav;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Xunit;

namespace AcClient.Core.Tests.Automation.Nav;

public class NavDoorTests
{
    [Fact]
    public void Far_stop_disables_a_distant_route_without_steering()
    {
        var sim = Walking();
        sim.Nav.Settings.NavFarStopRange = 12;
        sim.Run(0.5);
        Assert.False(sim.Nav.Settings.EnableNav);
        Assert.False(sim.Host.FakeSteering.Running);
    }

    [Fact]
    public void Following_the_trail_approaches_the_corner_before_turning()
    {
        var sim = new NavSim { Speed = 0 };
        var buddy = sim.Host.Add(new WorldObject(2) { Name = "Buddy", Type = ItemType.Creature,
            Position = NavGeometry.Move(sim.Player, MathF.PI / 2, 8) });
        sim.Nav.Settings.FollowAroundCorners = true;
        sim.Follow.SetFollow(sim.Engine.Context, "Buddy");
        sim.Engine.Start();
        sim.Step();
        buddy.Position = NavGeometry.Move(buddy.Position!.Value, 0, 8);
        sim.Run(0.5);
        Assert.Equal(MathF.PI / 2, sim.Host.FakeSteering.Heading!.Value, 2);
        sim.Nav.Settings.FollowAroundCorners = false;
        sim.Run(0.5);
        Assert.Equal(MathF.PI / 4, sim.Host.FakeSteering.Heading!.Value, 2);
    }

    private static NavSim Walking()
    {
        var sim = new NavSim { Speed = 0 };
        sim.Route(NavType.Normal, NavSim.At(0xA9, 0xB4, 30, 10));
        sim.Engine.Start();
        return sim;
    }

    private static WorldObject Door(NavSim sim, uint guid, float x, float y = 10) =>
        sim.Host.Add(new WorldObject(guid)
        {
            Name = "Door", DescriptionFlags = ObjectDescriptionFlags.Door,
            Position = NavSim.At(0xA9, 0xB4, x, y),
        });

    [Fact]
    public void OptIn_OpensOnlyNearestDoorAhead_AndWaitsForMotion()
    {
        var sim = Walking();
        Door(sim, 1, 11.8f);
        var nearest = Door(sim, 2, 11);
        Door(sim, 3, 9.5f);
        Door(sim, 4, 10.1f, 10.7f);
        sim.Run(0.3);
        Assert.DoesNotContain(sim.Host.Sent, s => s.StartsWith("Use "));
        sim.Nav.Settings.OpenDoors = true;
        sim.Run(1.8);
        Assert.Equal("Use 2", Assert.Single(sim.Host.Sent, s => s.StartsWith("Use ")));
        nearest.PhysicsState = PhysicsState.Ethereal;
        sim.Run(0.5);
        Assert.Contains("Use 1", sim.Host.Sent);
    }

    [Fact]
    public void ExcludesLockedOpenUnusableAndOutOfRangeDoors()
    {
        var sim = Walking();
        sim.Nav.Settings.OpenDoors = true;
        sim.Nav.Settings.DoorOpenRange = 1.5;
        Door(sim, 1, 11).IsLocked = true;
        Door(sim, 2, 11).PhysicsState = PhysicsState.Ethereal;
        Door(sim, 3, 11).Usable = Usable.No;
        Door(sim, 4, 11.8f);
        Door(sim, 5, 11).DescriptionFlags = 0;
        sim.Run(0.5);
        Assert.DoesNotContain(sim.Host.Sent, s => s.StartsWith("Use "));
        sim.Nav.Settings.DoorOpenRange = 2;
        sim.Run(0.5);
        Assert.Contains("Use 4", sim.Host.Sent);
    }

    [Theory]
    [InlineData(NavWaypointKind.NpcTalk)]
    [InlineData(NavWaypointKind.PortalById)]
    [InlineData(NavWaypointKind.Chat)]
    public void DoesNotPreemptExplicitUse(NavWaypointKind kind)
    {
        var sim = Walking();
        sim.Nav.Settings.OpenDoors = true;
        Door(sim, 1, 11);
        var wp = sim.Nav.Route.Waypoints[0];
        wp.Kind = kind;
        wp.Target = "Door";
        wp.ObjectId = 1;
        wp.Text = "/ub use Door";
        sim.Run(0.5);
        Assert.DoesNotContain(sim.Host.Sent, s => s.StartsWith("Use "));
    }

    [Fact]
    public void SuspendsDoorUseDuringManualControlOrTeleport()
    {
        var sim = Walking();
        sim.Nav.Settings.OpenDoors = true;
        Door(sim, 1, 11);
        sim.Host.NavPlayerControlling = true;
        sim.Run(0.5);
        sim.Host.NavPlayerControlling = false;
        sim.Host.NavTeleporting = true;
        sim.Run(0.5);
        Assert.DoesNotContain(sim.Host.Sent, s => s.StartsWith("Use "));
    }
}
