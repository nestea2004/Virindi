using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Physics;
using AcClient.Core.Dat.Scenery;
using AcClient.Core.Tests.Cells;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Physics;

public class CollisionTests(CellDatFixture dat, ITestOutputHelper output) : IClassFixture<CellDatFixture>
{
    private const int HoltburgX = 0xA9, HoltburgY = 0xB4;

    [Fact]
    public void Gfxobj_physics_polygons_parse()
    {
        if (dat.Dats is not { } dats) return;
        var ids = dats.Portal.Entries().Select(e => e.Id).Where(id => id >> 24 == 0x01).OrderBy(id => id).ToList();
        int step = Math.Max(1, ids.Count / 3000);
        int parsed = 0, failed = 0, withPhysics = 0, badPhysics = 0, physicsPolys = 0;
        for (int i = 0; i < ids.Count; i += step)
        {
            GfxObj gfx;
            try { gfx = GfxObj.Parse(dats.Portal.Read(ids[i])!); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { failed++; continue; }
            parsed++;
            if (gfx.TrailingBytes != 0) failed++;
            if ((gfx.Flags & GfxObjFlags.HasPhysics) == 0) continue;
            withPhysics++;
            physicsPolys += gfx.PhysicsPolygonCount;
            if (gfx.PhysicsPolygons.Values.Any(p => p.VertexIds.Any(v => !gfx.Vertices.ContainsKey((ushort)v)))) badPhysics++;
        }
        output.WriteLine($"{parsed} of {ids.Count} GfxObjs sampled, {failed} failed/trailing, {withPhysics} with physics ({physicsPolys} polygons), {badPhysics} with bad vertex ids");
        Assert.Equal(0, failed);
        Assert.Equal(0, badPhysics);
        Assert.True(withPhysics > 100);
    }

    [Theory]
    [InlineData(HoltburgX, HoltburgY)]
    [InlineData(CellReadingTests.DungeonX, CellReadingTests.DungeonY)]
    public void Every_cell_struct_has_physics_and_a_cell_bsp(int x, int y)
    {
        if (dat.Library is not { } lib) return;
        var cells = lib.GetCells(x, y);
        int withPhysics = 0, triangles = 0;
        foreach (var (cell, _) in cells)
        {
            var structure = lib.GetStructure(cell);
            Assert.NotNull(structure);
            Assert.NotNull(structure!.CellBsp);
            var mesh = CollisionBuilder.FromCellStruct(structure);
            if (mesh is not null) { withPhysics++; triangles += mesh.TriangleCount; }
        }
        output.WriteLine($"{x:X2}{y:X2}: {cells.Count} cells, {withPhysics} with physics polygons, {triangles} collision triangles");
        Assert.Equal(cells.Count, withPhysics);
    }

    [Fact]
    public void Human_setup_has_player_spheres()
    {
        if (dat.Dats is not { } dats) return;
        var setup = Setup.Parse(dats.Portal.Read(0x02000001)!);
        output.WriteLine($"flags {setup.Flags}, height {setup.Height}, radius {setup.Radius}, step up {setup.StepUpHeight}, step down {setup.StepDownHeight}");
        foreach (var s in setup.Spheres) output.WriteLine($"  sphere {s.Origin} r {s.Radius}");
        foreach (var c in setup.CylSpheres) output.WriteLine($"  cylsphere {c.Origin} r {c.Radius} h {c.Height}");
        Assert.True(setup.PlacementsComplete);
        Assert.NotEmpty(setup.Spheres);
        Assert.InRange(setup.Height, 1.2f, 2.5f);
    }

    [Fact]
    public void Holtburg_statics_and_scenery_have_collision()
    {
        if (dat.Dats is not { } dats) return;
        var lib = new CollisionLibrary(dats.Portal);
        var info = dats.GetLandblockInfo(HoltburgX, HoltburgY)!;
        int meshes = 0, triangles = 0, empty = 0;
        foreach (var placed in info.Buildings.Concat(info.Objects))
        {
            var c = lib.Get(placed.ModelId);
            if (c.Mesh is { } m) { meshes++; triangles += m.TriangleCount; }
            if (c.IsEmpty) empty++;
        }
        output.WriteLine($"A9B4: {info.Buildings.Count} buildings + {info.Objects.Count} objects: {meshes} meshes ({triangles} triangles), {empty} without collision");
        Assert.All(info.Buildings, b => Assert.NotNull(lib.Get(b.ModelId).Mesh));

        // Holtburg itself is town (no scenery): count the next landblock north.
        var scenery = new SceneryGenerator(dats).Generate(HoltburgX, HoltburgY + 1);
        int cyl = scenery.Count(s => lib.Get(s.ModelId).Cylinders.Count > 0);
        int sph = scenery.Count(s => lib.Get(s.ModelId).Spheres.Count > 0);
        int mesh = scenery.Count(s => lib.Get(s.ModelId).Mesh is not null);
        output.WriteLine($"scenery: {scenery.Count} objects, {scenery.Select(s => s.ModelId).Distinct().Count()} models, {cyl} cylinders, {sph} spheres, {mesh} meshes, {scenery.Count - cyl - sph - mesh} none");
        foreach (var (id, reason) in lib.Failures.Take(5)) output.WriteLine($"  0x{id:X8}: {reason}");
        Assert.Empty(lib.Failures);
        Assert.True(cyl > 0);
    }

    [Theory]
    [InlineData(HoltburgX, HoltburgY)]
    [InlineData(CellReadingTests.DungeonX, CellReadingTests.DungeonY)]
    public void Point_in_cell_finds_the_cell_at_its_floor_centre(int x, int y)
    {
        if (dat.Library is not { } lib) return;
        var locator = new CellLocator(lib);
        int tested = 0, found = 0, contains = 0;
        foreach (var (cell, _) in lib.GetCells(x, y))
        {
            if (FloorCentre(lib.GetStructure(cell)!) is not { } centre) continue;
            var q = Quaternion.Normalize(cell.Frame.Orientation);
            var local = Vector3.Transform(centre, q) + cell.Frame.Origin;
            tested++;
            if (locator.Contains(cell.Id, local + new Vector3(0, 0, CellLocator.ProbeHeight))) contains++;
            // From outdoors (entry cells) or from a neighbouring cell.
            uint from = cell.Portals.Any(p => p.LeadsOutside)
                ? (cell.Id & 0xFFFF0000) | 1
                : (cell.Id & 0xFFFF0000) | cell.Portals.FirstOrDefault().OtherCellId;
            uint got = locator.Locate(from, local);
            if (got == cell.Id) found++;
            else output.WriteLine($"  0x{cell.Id:X8} from 0x{from:X8}: got 0x{got:X8}");
        }
        output.WriteLine($"{x:X2}{y:X2}: {found}/{tested} located, {contains}/{tested} contain their floor centre");
        Assert.True(found >= tested * 0.95, $"{found}/{tested}");
    }

    [Fact]
    public void Leaving_a_building_returns_outdoors()
    {
        if (dat.Library is not { } lib) return;
        var locator = new CellLocator(lib);
        var entry = lib.GetCells(HoltburgX, HoltburgY).First(c => c.Cell.Portals.Any(p => p.LeadsOutside)).Cell;
        var outside = entry.Frame.Origin + new Vector3(0, 0, 50); // well above the roof
        Assert.Equal(0u, locator.Locate(entry.Id, outside));
    }

    /// <summary>The centre of a cell's floor: the mean of its upward-facing physics polygon vertices, in cell space.</summary>
    private static Vector3? FloorCentre(CellStruct s)
    {
        var mesh = CollisionBuilder.FromCellStruct(s);
        if (mesh is null) return null;
        var sum = Vector3.Zero;
        float area = 0;
        float lowest = float.MaxValue;
        for (int i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var (a, b, c) = (mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2]);
            var n = Vector3.Cross(b - a, c - a);
            float len = n.Length();
            if (len < 1e-6f || n.Z / len < 0.66f) continue;
            lowest = Math.Min(lowest, Math.Min(a.Z, Math.Min(b.Z, c.Z)));
        }
        for (int i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var (a, b, c) = (mesh.Vertices[i], mesh.Vertices[i + 1], mesh.Vertices[i + 2]);
            var n = Vector3.Cross(b - a, c - a);
            float len = n.Length();
            if (len < 1e-6f || n.Z / len < 0.66f || a.Z > lowest + 0.3f) continue;
            sum += (a + b + c) / 3 * len;
            area += len;
        }
        return area > 0 ? sum / area : null;
    }
}
