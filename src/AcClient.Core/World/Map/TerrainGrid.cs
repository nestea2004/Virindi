using AcClient.Core.Dat;

namespace AcClient.Core.World.Map;

/// <summary>
/// The terrain vertices of a rectangle of landblocks laid out as one grid (8 cells, 9 vertices
/// per landblock side, neighbouring blocks sharing their edge vertices): height in metres,
/// terrain type and road flag per vertex. Row 0 is the southern edge, column 0 the western.
/// </summary>
public sealed class TerrainGrid
{
    public const int CellsPerBlock = Landblock.VerticesPerSide - 1;

    private TerrainGrid(int x0, int y0, int wide, int high)
    {
        BlockX0 = x0;
        BlockY0 = y0;
        BlocksWide = wide;
        BlocksHigh = high;
        VerticesX = wide * CellsPerBlock + 1;
        VerticesY = high * CellsPerBlock + 1;
        Heights = new float[VerticesX * VerticesY];
        Types = new byte[VerticesX * VerticesY];
        Roads = new bool[VerticesX * VerticesY];
        Array.Fill(Types, (byte)TerrainType.WaterDeepSea);
    }

    public int BlockX0 { get; }
    public int BlockY0 { get; }
    public int BlocksWide { get; }
    public int BlocksHigh { get; }
    public int VerticesX { get; }
    public int VerticesY { get; }
    public float[] Heights { get; }
    public byte[] Types { get; }
    public bool[] Roads { get; }

    /// <summary>Landblocks that were present in the dat.</summary>
    public int BlocksLoaded { get; private set; }

    public int Index(int vx, int vy) => vy * VerticesX + vx;

    /// <summary>
    /// Reads the landblocks <paramref name="x0"/>..x0+wide-1 by <paramref name="y0"/>..y0+high-1 from
    /// <paramref name="source"/> (null = not in the dat, left as deep sea at height 0).
    /// </summary>
    public static TerrainGrid Load(Func<int, int, Landblock?> source, IReadOnlyList<float> heightTable,
        int x0, int y0, int wide, int high, CancellationToken cancel = default)
    {
        var grid = new TerrainGrid(x0, y0, wide, high);
        for (int bx = 0; bx < wide; bx++)
        {
            cancel.ThrowIfCancellationRequested();
            for (int by = 0; by < high; by++)
            {
                int lbx = x0 + bx, lby = y0 + by;
                if (lbx is < 0 or > 255 || lby is < 0 or > 255) continue;
                Landblock? block;
                try { block = source(lbx, lby); }
                catch (Exception) { block = null; } // a damaged entry shows as sea rather than stopping the map
                if (block is null) continue;
                grid.BlocksLoaded++;
                for (int vx = 0; vx < Landblock.VerticesPerSide; vx++)
                for (int vy = 0; vy < Landblock.VerticesPerSide; vy++)
                {
                    int i = grid.Index(bx * CellsPerBlock + vx, by * CellsPerBlock + vy);
                    grid.Heights[i] = heightTable[block.HeightIndexAt(vx, vy)];
                    grid.Types[i] = (byte)block.TypeAt(vx, vy);
                    grid.Roads[i] = block.IsRoadAt(vx, vy);
                }
            }
        }
        return grid;
    }

    /// <summary>The whole world grid straight from the cell dat, without filling the collection's landblock cache.</summary>
    public static TerrainGrid LoadWorld(DatCollection dats, CancellationToken cancel = default)
    {
        int wide = Math.Clamp(dats.Region.BlocksX, 1, 256), high = Math.Clamp(dats.Region.BlocksY, 1, 256);
        return Load((x, y) => dats.Cell.Read(Landblock.FileId(x, y)) is { } data ? Landblock.Parse(data) : null,
            dats.Region.LandHeights, 0, 0, wide, high, cancel);
    }

    public static bool IsWater(byte type) => type is >= (byte)TerrainType.WaterRunning and <= (byte)TerrainType.WaterDeepSea;
}
