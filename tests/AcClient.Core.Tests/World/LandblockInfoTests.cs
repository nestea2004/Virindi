using AcClient.Core.Dat;

namespace AcClient.Core.Tests.World;

public class LandblockInfoTests
{
    private static readonly string AcFolder = TestDats.Folder;

    [Fact]
    public void Holtburg_has_buildings_and_objects_that_resolve_to_models()
    {
        if (!File.Exists(Path.Combine(AcFolder, "client_cell_1.dat"))) return;
        using var dats = new DatCollection(AcFolder);

        int buildings = 0, objects = 0, missing = 0;
        foreach (var (x, y) in new[] { (0xA9, 0xB4), (0xA9, 0xB3), (0xAA, 0xB4), (0xA8, 0xB4) })
        {
            var info = dats.GetLandblockInfo(x, y);
            if (info is null) continue;
            buildings += info.Buildings.Count;
            objects += info.Objects.Count;
            foreach (var placed in info.Buildings.Concat(info.Objects))
            {
                Assert.InRange(placed.Origin.X, -1f, 193f);
                Assert.InRange(placed.Origin.Y, -1f, 193f);
                Assert.InRange(placed.Orientation.Length(), 0.98f, 1.02f);
                Assert.True((placed.ModelId >> 24) is 0x01 or 0x02, $"unexpected model id 0x{placed.ModelId:X8}");
                if (!dats.Portal.Contains(placed.ModelId)) missing++;
            }
        }
        Assert.True(buildings > 0, "Holtburg should have buildings");
        Assert.Equal(0, missing);
        Console.WriteLine($"Holtburg area: {buildings} buildings, {objects} objects");
    }
}
