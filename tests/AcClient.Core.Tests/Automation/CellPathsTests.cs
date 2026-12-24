using System.Numerics;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation;

/// <summary>Paths through real dungeons, from the dat's rooms and doorways (pass untried without the dats).</summary>
public class CellPathsTests(ITestOutputHelper output)
{
    /// <summary>A spot on the floor of each room: the middle of its lowest flat collision polygon, if that's inside the room.</summary>
    private static List<Position> FloorSpots(CellPaths.Graph g)
    {
        var spots = new List<Position>();
        foreach (var (id, room) in g.Cells)
        {
            Vector3? best = null;
            foreach (var poly in room.Shape.PhysicsPolygons.Values)
            {
                var verts = poly.VertexIds.Select(v => room.ToBlock(room.Shape.Vertices[(ushort)v].Position)).ToList();
                if (verts.Count < 3) continue;
                var n = Vector3.Cross(verts[1] - verts[0], verts[2] - verts[0]);
                if (n.LengthSquared() < 1e-6f || MathF.Abs(Vector3.Normalize(n).Z) < 0.9f) continue;
                var c = verts.Aggregate(Vector3.Zero, (s, v) => s + v) / verts.Count;
                if (best is null || c.Z < best.Value.Z) best = c;
            }
            if (best is { } feet && room.Contains(feet + new Vector3(0, 0, 0.25f)))
                spots.Add(new Position(id, feet, Quaternion.Identity));
        }
        return spots;
    }

    /// <summary>Which rooms the doorways join up (component number per cell).</summary>
    private static Dictionary<uint, int> Parts(CellPaths.Graph g)
    {
        var part = new Dictionary<uint, int>();
        int next = 0;
        foreach (uint seed in g.Cells.Keys)
        {
            if (part.ContainsKey(seed)) continue;
            var stack = new Stack<uint>([seed]);
            part[seed] = next;
            while (stack.TryPop(out uint c))
                foreach (var o in g.Cells[c].Openings)
                    if (part.TryAdd(o.Other(c), next)) stack.Push(o.Other(c));
            next++;
        }
        return part;
    }

    [Theory]
    [InlineData(0x00, 0x02)]
    [InlineData(0x00, 0x07)]
    [InlineData(0x01, 0xF5)]
    public void Rooms_joined_by_doorways_get_a_path_of_clear_legs(int x, int y)
    {
        if (!File.Exists(TestDats.File("client_cell_1.dat"))) return;
        using var dats = new DatCollection(TestDats.Folder);
        var library = new CellLibrary(dats);
        var paths = new CellPaths(library);
        var g = CellPaths.Graph.Build(library, x, y);
        var spots = FloorSpots(g);
        var parts = Parts(g);
        Assert.NotEmpty(spots);

        var random = new Random(3);
        var picked = spots.OrderBy(_ => random.Next()).Take(30).ToList();
        int pairs = 0, found = 0, legs = 0, clearLegs = 0, blocked = 0, turns = 0;
        foreach (var a in picked)
            foreach (var b in picked)
            {
                if (a == b || parts[a.Cell] != parts[b.Cell]) continue;
                pairs++;
                if (paths.StraightIsClear(a, b) == false) blocked++;
                var path = paths.FindPath(a, b);
                if (path is null) continue;
                found++;
                turns += path.Count - 1;
                Assert.Equal(b.Local, path[^1].Local);
                var prev = a;
                foreach (var p in path)
                {
                    legs++;
                    if (LegClear(g, prev.Local, p.Local)) clearLegs++;
                    prev = p;
                }
            }
        output.WriteLine($"{x:X2}{y:X2}: {g.Cells.Count} rooms, {g.Openings.Count} doorways, {spots.Count} floor spots; "
            + $"{found}/{pairs} paths ({blocked} not straight), {turns} turns, {clearLegs}/{legs} legs clear");
        Assert.True(pairs > 0);
        Assert.True(found >= pairs * 0.95, $"only {found} of {pairs} joined pairs got a path");
        Assert.True(blocked > 0, "some pairs should need turns");
        Assert.True(clearLegs >= legs * 0.85, $"only {clearLegs} of {legs} legs are clear");
    }

    /// <summary>A leg judged from just inside each end, so a point in a doorway isn't put in the wrong room.</summary>
    private static bool LegClear(CellPaths.Graph g, Vector3 from, Vector3 to)
    {
        var up = new Vector3(0, 0, CellPaths.RayHeight);
        float length = Vector3.Distance(from, to);
        if (length < 0.7f) return true;
        var dir = (to - from) / length;
        var a = from + dir * 0.3f;
        var b = to - dir * 0.3f;
        return g.Locate(0, a) is { } ca && g.Locate(0, b) is { } cb && g.Clear(a + up, b + up, ca, cb);
    }

    [Fact]
    public void Outdoors_or_another_landblock_is_not_covered()
    {
        var paths = new CellPaths(new CellLibrary(_ => null, _ => null));
        var outside = new Position(0x00020001, new Vector3(10, 10, 0), Quaternion.Identity);
        var inside = new Position(0x00020100, new Vector3(10, 10, 0), Quaternion.Identity);
        Assert.False(paths.Covers(outside, inside));
        Assert.False(paths.Covers(inside, inside with { Cell = 0x00030100 }));
        Assert.Null(paths.FindPath(inside, inside));
        Assert.Null(paths.StraightIsClear(inside, inside));
    }
}
