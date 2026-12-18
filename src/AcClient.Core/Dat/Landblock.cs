using System.Buffers.Binary;

namespace AcClient.Core.Dat;

/// <summary>
/// The terrain of one 192x192 landblock (cell.dat id 0xXXYYFFFF): a 9x9 grid of vertices,
/// each with a terrain word (road bits, surface type, scenery) and a height-table index.
/// Vertices are stored x-major: index = x * 9 + y.
/// </summary>
public sealed class Landblock
{
    public const int VerticesPerSide = 9;
    public const float Size = 192f;
    public const float CellSize = Size / (VerticesPerSide - 1);

    private Landblock(uint id, bool hasObjects, ushort[] terrain, byte[] heights)
    {
        Id = id;
        HasObjects = hasObjects;
        Terrain = terrain;
        Heights = heights;
    }

    public uint Id { get; }
    public int X => (int)(Id >> 24);
    public int Y => (int)((Id >> 16) & 0xFF);
    public bool HasObjects { get; }
    public ushort[] Terrain { get; }
    public byte[] Heights { get; }

    public static uint FileId(int x, int y) => ((uint)x << 24) | ((uint)y << 16) | 0xFFFF;

    public TerrainType TypeAt(int x, int y) => (TerrainType)((Terrain[x * VerticesPerSide + y] >> 2) & 0x1F);
    public bool IsRoadAt(int x, int y) => (Terrain[x * VerticesPerSide + y] & 0x3) != 0;
    public byte HeightIndexAt(int x, int y) => Heights[x * VerticesPerSide + y];

    public static Landblock Parse(byte[] data)
    {
        uint id = BinaryPrimitives.ReadUInt32LittleEndian(data);
        bool hasObjects = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != 0;
        var terrain = new ushort[81];
        for (int i = 0; i < 81; i++)
            terrain[i] = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8 + i * 2));
        var heights = data.AsSpan(8 + 162, 81).ToArray();
        return new Landblock(id, hasObjects, terrain, heights);
    }
}

public enum TerrainType
{
    BarrenRock, Grassland, Ice, LushGrass, MarshSparseSwamp, MudRichDirt, ObsidianPlain, PackedDirt,
    PatchyDirt, PatchyGrassland, SandYellow, SandGrey, SandRockStrewn, SedimentaryRock, SemiBarrenRock, Snow,
    WaterRunning, WaterStandingFresh, WaterShallowSea, WaterShallowStillSea, WaterDeepSea,
    Reserved21, Reserved22, Reserved23, Reserved24, Reserved25, Reserved26, Reserved27, Reserved28, Reserved29, Reserved30, Reserved31,
}
