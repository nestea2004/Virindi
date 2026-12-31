using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Housing;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Housing;

/// <summary>Who a private house lets in, and where its barrier stops a step.</summary>
public class HouseBarrierTests
{
    private const uint House = 0x7A9B4015, Owner = 0x50000001, Guest = 0x50000002, Stranger = 0x50000003, Monarch = 0x50000009;

    private static PacketWriter List(PacketWriter w, bool open, uint monarch, params uint[] guests)
    {
        w.Write(0x10000002u).Write(open ? 1u : 0u).Write(monarch).Write((ushort)guests.Length).Write((ushort)768);
        foreach (uint g in guests) w.Write(g).Write(1u);
        return w;
    }

    [Fact]
    public void The_update_follows_a_one_byte_sequence_number()
    {
        var w = List(new PacketWriter().Write((byte)7).Write(House), false, Monarch, Guest);
        var r = new PacketReader(w.ToArray());
        var (house, who) = HouseRestrictions.ReadUpdate(ref r)!.Value;
        Assert.Equal(House, house);
        Assert.False(who.Open);
        Assert.Equal(Monarch, who.MonarchId);
        Assert.Equal([Guest], who.Guests.Keys);
        var broken = new PacketReader(new byte[25]);
        Assert.Null(HouseRestrictions.ReadUpdate(ref broken));
    }

    [Theory]
    [InlineData(Owner, 0u, true)]
    [InlineData(Guest, 0u, true)]
    [InlineData(Stranger, 0u, false)]
    [InlineData(Stranger, Monarch, true)]
    public void A_private_house_lets_in_its_owner_guests_and_allegiance(uint player, uint monarch, bool allowed)
    {
        var who = new HouseRestrictions(false, Monarch, new Dictionary<uint, uint> { [Guest] = 0 });
        Assert.Equal(allowed, who.Allows(Owner, player, monarch));
        Assert.True(who.Allows(0, player, monarch)); // nobody's
        Assert.True((who with { Open = true }).Allows(Owner, player, monarch));
        Assert.False((who with { MonarchId = 0 }).Allows(Owner, Stranger, 0));
    }

    [Fact]
    public void The_barrier_stops_a_step_in_and_lets_you_slide_along_it_and_leave()
    {
        static bool Barred(Vector3 p) => p.X > 10; // the house is east of x = 10
        var at = new Vector3(9.5f, 0, 0);
        Assert.Null(HouseBarrier.Stop(at, at + new Vector3(0, 0.1f, 0), Barred));
        Assert.Equal(at + new Vector3(0, 0.1f, 0), HouseBarrier.Stop(at, at + new Vector3(0.15f, 0.1f, 0), Barred));
        Assert.Equal(at, HouseBarrier.Stop(at, at + new Vector3(0.15f, 0, 0), Barred));
        Assert.Equal(at with { Z = -1 }, HouseBarrier.Stop(at, at + new Vector3(0.2f, 0, -1), Barred)); // a jump into it falls down
        var inside = new Vector3(12, 0, 0);
        Assert.Null(HouseBarrier.Stop(inside, inside + new Vector3(1, 1, 0), Barred));
        Assert.Null(HouseBarrier.Stop(inside, at, Barred));
    }

    [Fact]
    public void The_dats_say_which_cells_a_house_guards()
    {
        string file = Path.Combine(TestDats.Folder, "client_cell_1.dat");
        if (!File.Exists(file)) return;
        using var cell = new DatDatabase(file);
        // An apartment: its rooms name the house.
        Assert.Equal(0x7020001Au, EnvCell.Parse(cell.Read(0x02000100)!).RestrictionObj);
        // Somewhere in Dereth there are grounds, whose outdoor cells do.
        int grounds = 0;
        for (int x = 0; x < 255 && grounds == 0; x++)
            for (int y = 0; y < 255; y++)
                if (cell.Read(LandblockInfo.FileId(x, y)) is { } data)
                    foreach (var (id, house) in LandblockInfo.Parse(data).Restrictions)
                    {
                        if (id == 0) continue;
                        grounds++;
                        Assert.Equal((uint)(x << 8 | y), id >> 16);
                        Assert.InRange(id & 0xFFFF, 1u, 64u);
                        Assert.Equal(0x7u, house >> 28);
                    }
        Assert.True(grounds > 0);
    }
}
