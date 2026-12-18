using AcClient.Core.Net;

namespace AcClient.Core.Dat;

/// <summary>
/// The world definition (portal.dat 0x13000000). Only the parts needed so far are read:
/// the world name and the land definitions, which map terrain height indices to heights.
/// </summary>
public sealed class Region
{
    public const uint FileId = 0x13000000;

    public string Name { get; private init; } = "";
    public int BlocksX { get; private init; }
    public int BlocksY { get; private init; }
    public float SquareLength { get; private init; }
    public float[] LandHeights { get; private init; } = Array.Empty<float>();

    public float HeightOf(byte index) => LandHeights[index];

    public static Region Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        r.ReadUInt32(); // region number
        r.ReadUInt32(); // version
        int nameLength = r.ReadUInt16();
        string name = System.Text.Encoding.ASCII.GetString(r.ReadBytes(nameLength));
        r.Align();

        int blocksX = r.ReadInt32();
        int blocksY = r.ReadInt32();
        float square = r.ReadSingle();
        r.ReadInt32();  // landblock length in cells
        r.ReadInt32();  // vertices per cell
        r.ReadSingle(); // max object height
        r.ReadSingle(); // sky height
        r.ReadSingle(); // road width
        var heights = new float[256];
        for (int i = 0; i < 256; i++) heights[i] = r.ReadSingle();

        return new Region { Name = name, BlocksX = blocksX, BlocksY = blocksY, SquareLength = square, LandHeights = heights };
    }
}
