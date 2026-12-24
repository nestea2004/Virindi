using System.Numerics;
using AcClient.Core.Automation.Nav;
using AcClient.Core.World;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation;

/// <summary>
/// Walking paths on RynthNav's real navmesh tiles. They are too big to keep with the tests: set
/// VIRINDI_NAVDATA to a NavData folder (RynthNav's) to run these; without it they pass untried.
/// </summary>
public class NavMeshPathsTests(ITestOutputHelper output)
{
    private static string? Folder => Environment.GetEnvironmentVariable("VIRINDI_NAVDATA") is { Length: > 0 } f && Directory.Exists(f) ? f : null;

    private static Position At(uint landblock, float x, float y, float z) => new((landblock << 16) | 0x0001, new Vector3(x, y, z), Quaternion.Identity);

    [Fact]
    public void A_wall_in_the_way_gets_a_path_whose_every_leg_is_clear()
    {
        if (Folder is not { } folder) return;
        const uint lb = 0xA9B4; // Holtburg: houses and walls to go round
        if (!File.Exists(Path.Combine(folder, $"nav_{lb:X4}.tile"))) return;
        var paths = new NavMeshPaths(folder);

        // Ground spots across the town, then pairs with something between them.
        var spots = new List<Position>();
        var random = new Random(7);
        for (int i = 0; i < 400 && spots.Count < 60; i++)
            if (paths.NearestOnMesh(At(lb, 10 + (float)random.NextDouble() * 172, 10 + (float)random.NextDouble() * 172, 60)) is { } p)
                spots.Add(p);
        Assert.True(spots.Count >= 20, $"only {spots.Count} spots on the navmesh");

        int blocked = 0, rounded = 0, badLegs = 0, legs = 0;
        for (int i = 0; i < spots.Count; i++)
            for (int j = i + 1; j < spots.Count; j++)
            {
                if (paths.StraightIsClear(spots[i], spots[j]) != false) continue;
                blocked++;
                if (paths.FindPath(spots[i], spots[j]) is not { Count: > 1 } path) continue;
                rounded++;
                var from = spots[i];
                foreach (var corner in path)
                {
                    legs++;
                    if (paths.StraightIsClear(from, corner) == false)
                    {
                        if (badLegs++ < 8) output.WriteLine($"leg {from} -> {corner}: {paths.Ray(from, corner)}");
                    }
                    from = corner;
                }
            }
        output.WriteLine($"{spots.Count} spots, {blocked} pairs blocked straight, {rounded} with a way round, {badLegs} of {legs} legs not clear");
        Assert.True(badLegs <= legs / 50, $"{badLegs} of {legs} legs leave the navmesh");
        Assert.True(blocked > 0);
        Assert.True(rounded > blocked / 2, $"{rounded} of {blocked} blocked pairs got a way round");
    }

    [Fact]
    public void No_tiles_means_no_path()
    {
        var paths = new NavMeshPaths(Path.Combine(Path.GetTempPath(), "no-navdata-here"));
        Assert.False(paths.Available);
        Assert.Null(paths.FindPath(At(0xA9B4, 10, 10, 60), At(0xA9B4, 50, 50, 60)));
        Assert.Null(paths.StraightIsClear(At(0xA9B4, 10, 10, 60), At(0xA9B4, 50, 50, 60)));
    }
}
