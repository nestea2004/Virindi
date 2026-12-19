using System.Numerics;
using AcClient.Core.Net;
using AcClient.Core.World.Housing;
using AcClient.Core.World.Map;
using Xunit;

namespace AcClient.Core.Tests.World.Housing;

public class HouseListingsTests
{
    private static uint CellAt(Vector2 g) =>
        (uint)(g.X / 192) << 24 | (uint)(g.Y / 192) << 16 | ((uint)(g.X % 192 / 24) * 8 + (uint)(g.Y % 192 / 24) + 1);

    private static Vector2 TownAt(string name) => Towns.All.First(t => t.Name == name).Global;

    [Fact]
    public void The_answer_lists_cells_and_a_total_per_type()
    {
        var w = new PacketWriter().Write((uint)HouseType.Villa).Write(2).Write(0xA9B40001u).Write(0xA9B40013u).Write(5);
        var r = new PacketReader(w.ToArray());
        var s = new HouseState();
        Assert.True(s.Apply(HouseState.AvailableEvent, ref r));
        Assert.Equal(new uint[] { 0xA9B40001, 0xA9B40013 }, s.ForSale[HouseType.Villa].Cells);
        Assert.Equal(5, s.ForSale[HouseType.Villa].Total);
        Assert.False(s.ForSale.ContainsKey(HouseType.Cottage));
    }

    [Fact]
    public void Asking_names_the_type()
    {
        var body = HouseMessages.ListForSale(7, HouseType.Mansion).Payload.ToArray();
        Assert.Equal(0x0270u, BitConverter.ToUInt32(body, body.Length - 8));
        Assert.Equal(3u, BitConverter.ToUInt32(body, body.Length - 4));
    }

    [Fact]
    public void Cells_are_placed_on_the_world_grid()
    {
        Assert.Equal(new Vector2(0xA9 * 192 + 12, 0xB4 * 192 + 12), HousePlace.GlobalOf(0xA9B40001));
        Assert.Equal(new Vector2(0xA9 * 192 + 60, 0xB4 * 192 + 60), HousePlace.GlobalOf(0xA9B40013)); // 3rd east, 3rd north
        Assert.Equal(new Vector2(0xA9 * 192 + 96, 0xB4 * 192 + 96), HousePlace.GlobalOf(0xA9B40101)); // indoors, unknown
        Assert.Equal(new Vector2(0xA9 * 192 + 30, 0xB4 * 192 + 40), HousePlace.GlobalOf(0xA9B40101, _ => new Vector2(30, 40)));
    }

    [Fact]
    public void Houses_are_found_by_town_and_sorted_by_distance()
    {
        Vector2 rithwic = TownAt("Rithwic"), yaraq = TownAt("Yaraq");
        var list = new HouseListings(HouseType.Cottage,
            [CellAt(rithwic + new Vector2(480, 480)), CellAt(yaraq), CellAt(rithwic + new Vector2(0, 240))], 3);
        var near = HousePlace.Find(list, from: yaraq + new Vector2(0, -240));
        Assert.Equal("Yaraq", near[0].Town.Name);
        Assert.Equal("At Yaraq", near[0].NearTown);
        Assert.EndsWith(" N", near[0].WayFrom(yaraq + new Vector2(0, -240)));

        var found = HousePlace.Find(list, " rith ");
        Assert.Equal(2, found.Count);
        Assert.EndsWith(" N of Rithwic", found[0].NearTown);
        Assert.EndsWith(" NE of Rithwic", found[1].NearTown);
        Assert.Empty(HousePlace.Find(list, "nowhere"));
    }
}
