using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.Tests.Models;

/// <summary>The lights torches and lamps carry in their Setups, from the real dats.</summary>
public class SetupLightTests
{
    [Fact]
    public void A_dungeons_lamps_have_sensible_lights()
    {
        string path = TestDats.File("client_portal.dat");
        if (!File.Exists(path)) return;
        using var dats = new DatCollection(Path.GetDirectoryName(path)!);
        var models = new ModelLibrary(dats.Portal);
        var rooms = new CellLibrary(dats).ReadCells(0x01, 0x59);
        Assert.NotEmpty(rooms);
        Assert.All(rooms, r => Assert.False(r.SeenOutside)); // a dungeon: no daylight
        var lights = rooms.SelectMany(r => r.StaticObjects).Where(o => o.ModelId >> 24 == 0x02)
            .SelectMany(o => models.GetSetup(o.ModelId)?.Lights ?? []).ToList();
        Assert.Equal(113, lights.Count);
        Assert.All(lights, l =>
        {
            Assert.InRange(l.Falloff, 0.5f, 20f);
            Assert.True(l.Intensity > 0);
            Assert.InRange(Math.Max(l.Colour.X, Math.Max(l.Colour.Y, l.Colour.Z)), 0.2f, 1f);
            Assert.InRange(l.Origin.Length(), 0f, 10f);
        });
    }
}
