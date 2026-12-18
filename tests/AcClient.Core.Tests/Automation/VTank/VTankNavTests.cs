using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;

namespace AcClient.Core.Tests.Automation.VTank;

/// <summary>
/// Where the tests find real VirindiTank files: the folder in <c>VIRINDI_VTANK_FOLDER</c>, else a
/// usual Decal plugin folder. Tests on real files pass without checking anything when it isn't there.
/// </summary>
public static class VTankFiles
{
    public static readonly string? Folder = Find();

    private static string? Find()
    {
        if (Environment.GetEnvironmentVariable("VIRINDI_VTANK_FOLDER") is { Length: > 0 } set) return Directory.Exists(set) ? set : null;
        string[] usual = [@"C:\Turbine\Plugins-Dev\VirindiTank", @"C:\Games\VirindiPlugins\VirindiTank", @"C:\Program Files (x86)\VirindiPlugins\VirindiTank"];
        return usual.FirstOrDefault(Directory.Exists);
    }

    public static IEnumerable<string> All(string pattern) =>
        Folder is null ? [] : Directory.EnumerateFiles(Folder, pattern, SearchOption.AllDirectories);
}

public class VTankNavTests
{
    private const string Sample = "uTank2 NAV 1.2\r\n1\r\n3\r\n0\r\n56.78\r\n33.63\r\n0.175\r\n0\r\n" +
        "6\r\n56.78\r\n33.64\r\n0.175\r\n0\r\nPortal to Arwic\r\n14\r\nTrue\r\n-101.58\r\n-96.51\r\n0\r\n" +
        "9\r\n56.79\r\n33.65\r\n0.175\r\n0\r\n270\r\nFalse\r\n1.00003\r\n";

    [Fact]
    public void Reads_points_portals_and_jumps()
    {
        var nav = VTankNav.Parse(Sample);

        Assert.Equal(VTankNavType.Circular, nav.Type);
        Assert.Equal(3, nav.Points.Count);
        Assert.Equal(VTankPointType.Portal, nav.Points[1].Type);
        Assert.Equal("Portal to Arwic", nav.Points[1].Name);
        Assert.Equal(14, nav.Points[1].ObjectClass);
        Assert.Equal(-96.51, nav.Points[1].Target!.Value.NorthSouth, 3);
        Assert.Equal(270, nav.Points[2].Heading);
        Assert.False(nav.Points[2].Shift);
    }

    [Fact]
    public void Map_coordinates_become_the_same_place()
    {
        var nav = VTankNav.Parse(Sample);
        var coords = AcClient.Core.World.Map.MapCoordinates.FromGlobal(nav.Points[0].Position.Global);

        Assert.Equal(33.63f, coords.NorthSouth, 2);
        Assert.Equal(56.78f, coords.EastWest, 2);
        Assert.Equal(0.175f * 240f, nav.Points[0].Position.Local.Z, 2);
    }

    [Fact]
    public void Becomes_a_LifeTank_route()
    {
        var route = VTankNav.Parse(Sample).ToNavRoute("Arwic", out var type);

        Assert.Equal(NavType.Loop, type);
        Assert.Equal(3, route.Count);
        Assert.Equal(NavWaypointKind.Portal, route.Waypoints[1].Kind);
        Assert.Equal("Portal to Arwic", route.Waypoints[1].Target);
    }

    [Fact]
    public void Follow_routes_name_who_to_follow()
    {
        var nav = VTankNav.Parse("uTank2 NAV 1.2\n3\nSome Player\n1342177281\n");
        Assert.Equal(VTankNavType.Follow, nav.Type);
        Assert.Equal("Some Player", nav.FollowName);
    }

    [Fact]
    public void Every_real_route_reads_to_its_end()
    {
        foreach (var file in VTankFiles.All("*.nav"))
        {
            var nav = VTankNav.Parse(File.ReadAllBytes(file));
            Assert.True(nav.Type is >= VTankNavType.Circular and <= VTankNavType.Once, file);
        }
    }
}
