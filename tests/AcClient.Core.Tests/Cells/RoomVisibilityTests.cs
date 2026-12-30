using AcClient.Core.Dat.Cells;

namespace AcClient.Core.Tests.Cells;

public class RoomVisibilityTests
{
    private static EnvCell Room(ushort id, ushort door, params ushort[] visible)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        uint full = 0x12340000u | id;
        writer.Write(full);
        writer.Write(0u);
        writer.Write(full);
        writer.Write((byte)0); // surfaces
        writer.Write((byte)1); // portals
        writer.Write((ushort)visible.Length);
        writer.Write(new byte[4 + 28]); // environment, structure and frame
        writer.Write(0u); // portal flags and polygon
        writer.Write(door);
        writer.Write((ushort)0);
        foreach (ushort cell in visible) writer.Write(cell);
        return EnvCell.Parse(stream.ToArray());
    }

    [Fact]
    public void Doorway_keeps_both_rooms_their_neighbours_and_distant_sight_lines()
    {
        var shown = new HashSet<ushort>();
        Assert.True(Room(0x100, 0x101, 0x110, 0x111).TryAddVisibleRooms(shown));
        Assert.True(Room(0x101, 0x102, 0x111, 0x112).TryAddVisibleRooms(shown));
        Assert.True(shown.SetEquals([0x100, 0x101, 0x102, 0x110, 0x111, 0x112]));
    }

    [Fact]
    public void Missing_lists_and_outdoor_connections_disable_culling()
    {
        Assert.False(Room(0x100, 0x101).TryAddVisibleRooms([]));
        Assert.False(Room(0x100, 0xffff, 0x101).TryAddVisibleRooms([]));
    }
}
