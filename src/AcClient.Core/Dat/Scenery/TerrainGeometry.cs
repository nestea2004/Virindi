using System.Numerics;

namespace AcClient.Core.Dat.Scenery;

/// <summary>
/// AC's outdoor ground surface: each 24 m cell is split into two triangles along a diagonal
/// picked by a pseudo-random function of the cell's global coordinates (as the client's
/// LandblockStruct::ConstructPolygons does), and heights are planar within each triangle.
/// </summary>
public static class TerrainGeometry
{
    private const int CellsPerSide = Landblock.VerticesPerSide - 1;

    /// <summary>
    /// True when the cell's diagonal runs SW-NE (triangles SW,SE,NE and SW,NE,NW); false when it
    /// runs SE-NW (triangles SW,SE,NW and NE,NW,SE). Global cell coordinates are
    /// landblock x/y * 8 + the cell's x/y (0..7) within the landblock.
    /// </summary>
    public static bool IsSWtoNECut(int globalCellX, int globalCellY)
    {
        uint x = (uint)globalCellX, y = (uint)globalCellY;
        uint split = unchecked(y * (x * 214614067u + 1813693831u) - x * 1109124029u - 1369149221u);
        return split * 2.3283064e-10 >= 0.5;
    }

    /// <summary>True when the cell's diagonal runs SW-NE; <paramref name="cellX"/>/<paramref name="cellY"/> are 0..7.</summary>
    public static bool IsSWtoNECut(int landblockX, int landblockY, int cellX, int cellY) =>
        IsSWtoNECut(landblockX * CellsPerSide + cellX, landblockY * CellsPerSide + cellY);

    /// <summary>
    /// The ground under a landblock-local point (0..192 on both axes; clamped): its height and the
    /// upward unit normal of the triangle it lies in.
    /// </summary>
    public static (float Height, Vector3 Normal) Sample(Landblock block, Region region, float localX, float localY)
    {
        float x = Math.Clamp(localX, 0f, Landblock.Size), y = Math.Clamp(localY, 0f, Landblock.Size);
        int cx = Math.Min((int)(x / Landblock.CellSize), CellsPerSide - 1);
        int cy = Math.Min((int)(y / Landblock.CellSize), CellsPerSide - 1);
        float u = (x - cx * Landblock.CellSize) / Landblock.CellSize;
        float v = (y - cy * Landblock.CellSize) / Landblock.CellSize;

        float sw = region.HeightOf(block.HeightIndexAt(cx, cy));
        float se = region.HeightOf(block.HeightIndexAt(cx + 1, cy));
        float nw = region.HeightOf(block.HeightIndexAt(cx, cy + 1));
        float ne = region.HeightOf(block.HeightIndexAt(cx + 1, cy + 1));

        // Height rises by dx per unit u and dy per unit v within the triangle; points on the
        // diagonal belong to the first triangle, as in the client's find_terrain_poly.
        float height, dx, dy;
        if (IsSWtoNECut(block.X, block.Y, cx, cy))
        {
            if (u >= v) { dx = se - sw; dy = ne - se; height = sw + dx * u + dy * v; }
            else { dx = ne - nw; dy = nw - sw; height = sw + dx * u + dy * v; }
        }
        else
        {
            if (u + v <= 1f) { dx = se - sw; dy = nw - sw; height = sw + dx * u + dy * v; }
            else { dx = ne - nw; dy = ne - se; height = ne - dx * (1f - u) - dy * (1f - v); }
        }

        var normal = Vector3.Normalize(new Vector3(-dx, -dy, Landblock.CellSize));
        return (height, normal);
    }

    /// <summary>The ground height under a landblock-local point, in metres.</summary>
    public static float Height(Landblock block, Region region, float localX, float localY) =>
        Sample(block, region, localX, localY).Height;
}
