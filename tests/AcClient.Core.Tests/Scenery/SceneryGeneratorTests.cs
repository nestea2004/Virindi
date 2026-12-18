using AcClient.Core.Dat;
using AcClient.Core.Dat.Scenery;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Scenery;

/// <summary>Opens the retail dats (read-only) once for the scenery tests, if they exist.</summary>
public sealed class SceneryDatFixture : IDisposable
{
    public static readonly string Folder = TestDats.Folder;

    public SceneryDatFixture()
    {
        if (!File.Exists(Path.Combine(Folder, "client_cell_1.dat"))) return;
        Dats = new DatCollection(Folder);
        Generator = new SceneryGenerator(Dats);
    }

    public DatCollection? Dats { get; }
    public SceneryGenerator? Generator { get; }

    public void Dispose() => Dats?.Dispose();
}

public class SceneryGeneratorTests : IClassFixture<SceneryDatFixture>
{
    private static readonly (int X, int Y)[] Holtburg = [(0xA9, 0xB4), (0xA9, 0xB3), (0xAA, 0xB4), (0xA8, 0xB4)];

    /// <summary>The densest-wooded landblock in a 17x17 survey north of Holtburg.</summary>
    private static readonly (int X, int Y) Forest = (0xAB, 0xBA);

    private readonly SceneryDatFixture _dats;
    private readonly ITestOutputHelper _out;

    public SceneryGeneratorTests(SceneryDatFixture dats, ITestOutputHelper output)
    {
        _dats = dats;
        _out = output;
    }

    private bool Skip()
    {
        if (_dats.Generator is not null) return false;
        _out.WriteLine($"Skipped: no retail dats in {SceneryDatFixture.Folder}.");
        return true;
    }

    [Fact]
    public void Region_scene_tables_parse()
    {
        if (Skip()) return;
        var region = _dats.Generator!.Tables;
        _out.WriteLine($"{region.SceneTypes.Count} scene types, {region.TerrainSceneTypes.Count} terrain types");
        Assert.True(region.SceneTypes.Count > 30);
        Assert.True(region.TerrainSceneTypes.Count >= 21);
        Assert.All(region.TerrainSceneTypes, slots => Assert.All(slots, s => Assert.InRange(s, 0u, (uint)region.SceneTypes.Count - 1)));
        Assert.All(region.SceneTypes, scenes => Assert.All(scenes, id => Assert.Equal(0x12u, id >> 24)));
    }

    [Fact]
    public void Holtburg_and_forest_scenery_is_plausible()
    {
        if (Skip()) return;
        var dats = _dats.Dats!;
        int total = 0;
        foreach (var (x, y) in Holtburg.Append(Forest))
        {
            var objects = _dats.Generator!.Generate(x, y);
            var block = dats.GetLandblock(x, y)!;
            int setups = objects.Count(o => (o.ModelId >> 24) == 2);
            _out.WriteLine($"{x:X2}{y:X2}: {objects.Count} objects ({setups} setups, {objects.Select(o => o.ModelId).Distinct().Count()} distinct models)");
            // Town centres get no random scenery (their trees are static objects), so only bound it here.
            Assert.InRange(objects.Count, 0, 2000);
            total += objects.Count;

            foreach (var o in objects)
            {
                Assert.True((o.ModelId >> 24) is 0x01 or 0x02, $"unexpected model id 0x{o.ModelId:X8}");
                Assert.True(dats.Portal.Contains(o.ModelId), $"0x{o.ModelId:X8} missing from the portal dat");
                Assert.InRange(o.Origin.X, 0f, 191.999f);
                Assert.InRange(o.Origin.Y, 0f, 191.999f);
                Assert.Equal(_dats.Generator.GroundHeight(x, y, o.Origin.X, o.Origin.Y), o.Origin.Z, 3);
                Assert.InRange(o.Orientation.Length(), 0.99f, 1.01f);
                Assert.InRange(o.Scale, 0.05f, 20f);
                int cx = (int)(o.Origin.X / 24), cy = (int)(o.Origin.Y / 24);
                Assert.False(block.IsRoadAt(cx, cy) && block.IsRoadAt(cx + 1, cy) && block.IsRoadAt(cx, cy + 1) && block.IsRoadAt(cx + 1, cy + 1),
                    "scenery inside an all-road cell");
            }
        }
        Assert.True(total > 300, $"only {total} scenery objects around Holtburg");
        Assert.True(_dats.Generator!.Generate(Forest.X, Forest.Y).Count > 150);
    }

    [Fact]
    public void Scenery_setups_have_collision_bounds()
    {
        if (Skip()) return;
        var ids = _dats.Generator!.Generate(Forest.X, Forest.Y).Select(o => o.ModelId).Where(id => id >> 24 == 2).Distinct().ToList();
        int withBounds = 0;
        foreach (uint id in ids)
        {
            var b = ModelBounds.Load(_dats.Dats!.Portal, id);
            _out.WriteLine($"{id:X8}: bsp {b.HasPhysicsBsp}, sort r {b.SortRadius:F2}, {b.Cylinders.Length} cyl, {b.SphereCount} spheres");
            if (b != ModelBounds.None) withBounds++;
        }
        Assert.True(withBounds > ids.Count / 2, $"{withBounds} of {ids.Count} setups decoded");
    }

    [Fact]
    public void Generation_is_deterministic()
    {
        if (Skip()) return;
        var first = _dats.Generator!.Generate(Holtburg[0].X, Holtburg[0].Y);
        using var other = new DatCollection(SceneryDatFixture.Folder);
        var second = new SceneryGenerator(other).Generate(Holtburg[0].X, Holtburg[0].Y);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Ground_height_matches_vertices_and_is_continuous()
    {
        if (Skip()) return;
        var dats = _dats.Dats!;
        var (x, y) = Holtburg[0];
        var block = dats.GetLandblock(x, y)!;
        for (int vx = 0; vx < 9; vx++)
        for (int vy = 0; vy < 9; vy++)
            Assert.Equal(dats.Region.HeightOf(block.HeightIndexAt(vx, vy)), _dats.Generator!.GroundHeight(x, y, vx * 24f, vy * 24f), 3);

        // Each cell is two planes: the midpoint of the cut diagonal is the mean of its ends.
        for (int cx = 0; cx < 8; cx++)
        for (int cy = 0; cy < 8; cy++)
        {
            float H(int ix, int iy) => dats.Region.HeightOf(block.HeightIndexAt(ix, iy));
            float mid = _dats.Generator!.GroundHeight(x, y, cx * 24f + 12f, cy * 24f + 12f);
            float expected = TerrainGeometry.IsSWtoNECut(x, y, cx, cy)
                ? (H(cx, cy) + H(cx + 1, cy + 1)) / 2
                : (H(cx + 1, cy) + H(cx, cy + 1)) / 2;
            Assert.Equal(expected, mid, 3);
        }
    }

    [Fact]
    public void Split_rule_uses_both_diagonals()
    {
        int cut = 0;
        for (int i = 0; i < 64; i++) if (TerrainGeometry.IsSWtoNECut(0xA9, 0xB4, i / 8, i % 8)) cut++;
        Assert.InRange(cut, 10, 54);
    }

    [Fact]
    public void Writes_plots()
    {
        if (Skip()) return;
        foreach (var (name, x, y, n) in new[] { ("holtburg_3x3", 0xA8, 0xB3, 3), ("holtburg_A9B4", 0xA9, 0xB4, 1), ("forest", Forest.X, Forest.Y, 1) })
        {
            string? path = ScenePlot.Write(name, _dats.Dats!, _dats.Generator!, x, y, n);
            _out.WriteLine(path ?? "no scratch folder");
        }
    }

    [Fact]
    public void Survey_scenery_around_holtburg()
    {
        if (Skip()) return;
        var counts = new List<(int X, int Y, int Count)>();
        for (int x = 0xA0; x <= 0xB0; x++)
        for (int y = 0xAC; y <= 0xBC; y++)
            counts.Add((x, y, _dats.Generator!.Generate(x, y).Count));
        foreach (var c in counts.OrderByDescending(c => c.Count).Take(8)) _out.WriteLine($"{c.X:X2}{c.Y:X2}: {c.Count}");
        _out.WriteLine($"mean {counts.Average(c => c.Count):F1}, max {counts.Max(c => c.Count)}");
    }
}
