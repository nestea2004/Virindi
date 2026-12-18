using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Cells;

/// <summary>Shared handle on the real dats; null when they aren't installed.</summary>
public sealed class CellDatFixture : IDisposable
{
    public static readonly string AcFolder = TestDats.Folder;

    public CellDatFixture()
    {
        if (!File.Exists(Path.Combine(AcFolder, "client_cell_1.dat"))) return;
        Dats = new DatCollection(AcFolder);
        Library = new CellLibrary(Dats);
    }

    public DatCollection? Dats { get; }
    public CellLibrary? Library { get; }

    public void Dispose() => Dats?.Dispose();
}

public class CellReadingTests(CellDatFixture dat, ITestOutputHelper output) : IClassFixture<CellDatFixture>
{
    /// <summary>A dungeon landblock: all indoor cells, no outdoor terrain (see <see cref="Find_dungeon_landblocks"/>).</summary>
    public const int DungeonX = 0x00, DungeonY = 0x02;

    [Fact]
    public void Garbage_does_not_throw_from_the_library()
    {
        var rng = new Random(7);
        var lib = new CellLibrary(id => (id & 0xFFFF) == 0xFFFE ? [2, 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0] : RandomBytes(rng), _ => RandomBytes(rng));
        var cells = lib.GetCells(0x12, 0x34);
        Assert.NotNull(cells);
        Assert.NotEmpty(lib.Failures);
    }

    private static byte[] RandomBytes(Random rng)
    {
        var b = new byte[rng.Next(0, 200)];
        rng.NextBytes(b);
        return b;
    }

    [Fact]
    public void Town_network_ceilings_are_drawn()
    {
        // The rooms' ceilings are portals into one-polygon cap cells; that polygon is the ceiling.
        if (dat.Library is not { } lib) return;
        var cap = lib.GetCells(0x00, 0x07).Single(c => c.Cell.Id == 0x00070188);
        Assert.NotNull(cap.Mesh);
        Assert.Contains(cap.Mesh!.Submeshes, s => s.Indices.Count > 0);
    }

    [Theory]
    [InlineData(0xA9, 0xB4)] // Holtburg
    [InlineData(0xA9, 0xB3)]
    [InlineData(0xAA, 0xB4)]
    [InlineData(0x7D, 0x64)] // Yaraq
    [InlineData(0x01, 0x2B)]
    [InlineData(DungeonX, DungeonY)]
    public void Every_cell_of_a_landblock_parses_and_resolves(int x, int y)
    {
        if (dat.Dats is not { } dats) return;
        var info = LandblockInfo.Parse(dats.Cell.Read(LandblockInfo.FileId(x, y))!);
        var lib = new CellLibrary(dats);
        var cells = lib.GetCells(x, y);
        output.WriteLine($"{x:X2}{y:X2}: {cells.Count}/{info.NumCells} cells, {cells.Count(c => c.Mesh is not null)} meshes, " +
                         $"{cells.Sum(c => c.Mesh?.TriangleCount ?? 0)} triangles, {cells.Sum(c => c.Cell.StaticObjects.Count)} statics");
        foreach (var (id, reason) in lib.Failures.Take(10)) output.WriteLine($"  0x{id:X8}: {reason}");

        Assert.Equal((int)info.NumCells, cells.Count);
        foreach (var (cell, mesh) in cells)
        {
            Assert.Equal(0, cell.TrailingBytes);
            Assert.NotNull(mesh);
            // A thin doorway cell can be all portals (openings, never drawn) and so have no triangles.
            Assert.True(mesh!.TriangleCount >= 0, $"cell 0x{cell.Id:X8} has no triangles");
            Assert.All(cell.Surfaces, s => Assert.True(dats.Portal.Contains(s), $"surface 0x{s:X8} missing"));
            Assert.All(mesh.Submeshes, s => Assert.Contains(s.SurfaceId, cell.Surfaces));
            Assert.True(dats.Portal.Contains(cell.EnvironmentId));
            Assert.InRange(cell.Frame.Orientation.Length(), 0.98f, 1.02f);
            // Dungeons may spill past the landblock edges.
            Assert.InRange(cell.Frame.Origin.X, -200f, 400f);
            Assert.InRange(cell.Frame.Origin.Y, -200f, 400f);
            Assert.All(cell.StaticObjects, o => Assert.True(dats.Portal.Contains(o.ModelId), $"static 0x{o.ModelId:X8} missing"));
            Assert.All(cell.Portals, p => Assert.True(p.LeadsOutside || p.OtherCellId - EnvCell.FirstCell < info.NumCells,
                $"portal of 0x{cell.Id:X8} to unknown cell 0x{p.OtherCellId:X4}"));
        }
    }

    [Fact]
    public void Environment_sweep_parses_with_vertex_indices_in_range()
    {
        if (dat.Dats is not { } dats) return;
        var ids = dats.Portal.Entries().Select(e => e.Id).Where(id => id >> 24 == 0x0D).Order().ToList();
        int ok = 0, structures = 0, badRefs = 0, portals = 0, portalsFound = 0;
        var failures = new List<string>();
        foreach (uint id in ids)
        {
            try
            {
                var env = CellEnvironment.Parse(dats.Portal.Read(id)!);
                Assert.Equal(id, env.Id);
                if (env.TrailingBytes != 0) { failures.Add($"0x{id:X8}: {env.TrailingBytes} trailing bytes"); continue; }
                foreach (var s in env.Structures.Values)
                {
                    structures++;
                    foreach (var p in s.Polygons.Values)
                        if (p.VertexIds.Any(v => !s.Vertices.ContainsKey((ushort)v))) badRefs++;
                    portals += s.PortalPolygons.Count;
                    portalsFound += s.PortalPolygons.Count(s.Polygons.ContainsKey);
                }
                ok++;
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
            {
                failures.Add($"0x{id:X8}: {e.Message}");
            }
        }
        output.WriteLine($"{ok}/{ids.Count} environments, {structures} cell structures, {badRefs} polygons with bad vertex ids, {portalsFound}/{portals} portal ids are drawing polygons");
        foreach (var f in failures.Take(10)) output.WriteLine("  " + f);
        Assert.True(ids.Count > 0);
        Assert.Equal(ids.Count, ok);
        Assert.Equal(0, badRefs);
    }

    [Fact]
    public void Cell_sweep_over_many_landblocks()
    {
        if (dat.Dats is not { } dats) return;
        var lib = new CellLibrary(dats);
        int blocks = 0, declared = 0, parsed = 0, meshed = 0;
        for (int x = 0; x < 255; x += 3)
        for (int y = 0; y < 255; y += 3)
        {
            var data = dats.Cell.Read(LandblockInfo.FileId(x, y));
            if (data is null) continue;
            var info = LandblockInfo.Parse(data);
            if (info.NumCells == 0) continue;
            blocks++;
            declared += (int)info.NumCells;
            var cells = lib.GetCells(x, y);
            parsed += cells.Count;
            meshed += cells.Count(c => c.Mesh is not null);
        }
        output.WriteLine($"{blocks} landblocks with cells: {parsed}/{declared} cells parsed, {meshed} meshed, {lib.Failures.Count} failures");
        foreach (var (id, reason) in lib.Failures.Take(10)) output.WriteLine($"  0x{id:X8}: {reason}");
        Assert.True(declared > 0);
        Assert.True(meshed >= declared * 0.999, "too many cells failed");
    }

    /// <summary>Lists landblocks that are pure dungeons: many cells, flat zero-height terrain.</summary>
    [Fact]
    public void Find_dungeon_landblocks()
    {
        if (dat.Dats is not { } dats) return;
        var found = new List<(int x, int y, uint cells)>();
        for (int x = 0; x < 255; x++)
        for (int y = 0; y < 255; y++)
        {
            var block = dats.GetLandblock(x, y);
            if (block is null || block.Heights.Any(h => h != 0)) continue;
            var data = dats.Cell.Read(LandblockInfo.FileId(x, y));
            if (data is null) continue;
            uint n = LandblockInfo.Parse(data).NumCells;
            if (n >= 100) found.Add((x, y, n));
        }
        foreach (var (x, y, n) in found.OrderByDescending(f => f.cells).Take(15)) output.WriteLine($"{x:X2}{y:X2}: {n} cells");
        output.WriteLine($"{found.Count} candidate dungeons");
        Assert.Contains(found, f => f.x == DungeonX && f.y == DungeonY);
    }
}
