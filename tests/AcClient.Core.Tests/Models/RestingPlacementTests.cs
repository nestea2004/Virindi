using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.Tests.Models;

public class RestingPlacementTests
{
    [Fact]
    public void A_towers_portal_chamber_lies_outside_its_walls()
    {
        using var dats = new DatCollection(TestDats.Folder);
        var models = new ModelLibrary(dats.Portal);
        var yaraq = dats.GetLandblockInfo(0x7D, 0x64)!;
        var chamber = new AcClient.Core.Dat.Cells.CellLibrary(dats).GetCells(0x7D, 0x64).Single(c => (c.Cell.Id & 0xFFFF) == 0x150).Cell;
        var portal = chamber.Frame.Origin + new System.Numerics.Vector3(0.2f, 14.7f, 1); // where the Mannikin Foundry portal stands
        Assert.False(AcClient.Core.World.Map.BuildingWalls.Hold(yaraq, models, portal));
        var house = yaraq.Buildings[0].Origin + new System.Numerics.Vector3(0, 0, 1);
        Assert.True(AcClient.Core.World.Map.BuildingWalls.Hold(yaraq, models, house));
    }

    [Fact]
    public void A_mines_timber_frame_stands_on_the_floor()
    {
        using var dats = new DatCollection(TestDats.Folder);
        var points = new ModelLibrary(dats.Portal).GetSetupParts(0x020001E7)
            .SelectMany(p => p.mesh.Submeshes.SelectMany(s => s.Positions).Select(v => Vector3.Transform(v, p.transform))).ToList();
        Assert.InRange(points.Min(p => p.Z), -0.05f, 0.05f); // its Default placement sinks it 1.5 m
        Assert.InRange(points.Max(p => p.Z), 2.9f, 3.1f);    // the beam under a 3 m ceiling
    }

    [Fact]
    public void A_towns_rooms_are_seen_through_its_doors_and_a_dungeons_are_not()
    {
        using var dats = new DatCollection(TestDats.Folder);
        var holtburg = dats.GetLandblockInfo(0xA9, 0xB4)!;
        Assert.NotEmpty(holtburg.SeenFromOutside);
        Assert.All(holtburg.SeenFromOutside, c => Assert.InRange((uint)c, 0x100u, 0x100u + holtburg.NumCells - 1));
        Assert.Empty(dats.GetLandblockInfo(0x01, 0x9E)!.SeenFromOutside);
    }
}
