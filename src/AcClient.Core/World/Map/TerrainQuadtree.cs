using System.Numerics;

namespace AcClient.Core.World.Map;

/// <summary>
/// Which patches of ground to draw, and how finely: CDLOD (continuous distance-dependent level of
/// detail, after Filip Strugar's paper). The whole world is one height grid under a quadtree; near
/// ground is drawn from small nodes, far ground from big ones, all with the same small mesh. Each
/// level's vertices slide onto the next level's before the change, so nothing pops or cracks.
/// Units are grid cells across (x east, y north) and metres for heights and distances.
/// </summary>
public sealed class TerrainQuadtree
{
    /// <summary>Quads along a patch's side, and a leaf node's cells (a node is 2×2 patches).</summary>
    public const int PatchQuads = 16, LeafCells = PatchQuads * 2;

    /// <summary>A patch to draw: its south-west corner in cells and its level (each quad is 2^level cells).</summary>
    public readonly record struct Patch(int X, int Y, int Level);

    private readonly float _cell;
    private readonly int _cells;
    private readonly (float Min, float Max)[][] _bounds; // per level, nodes row by row
    private readonly int[] _across;                      // nodes along a side, per level

    /// <summary><paramref name="heights"/>: <paramref name="vertices"/> squared, row 0 the south.</summary>
    public TerrainQuadtree(float[] heights, int vertices, float cellMetres)
    {
        _cell = cellMetres;
        _cells = vertices - 1;
        var levels = new List<(float, float)[]>();
        var across = new List<int>();
        int n = (_cells + LeafCells - 1) / LeafCells;
        var level = new (float Min, float Max)[n * n];
        for (int ny = 0; ny < n; ny++)
        for (int nx = 0; nx < n; nx++)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (int y = ny * LeafCells; y <= Math.Min((ny + 1) * LeafCells, _cells); y++)
            for (int x = nx * LeafCells; x <= Math.Min((nx + 1) * LeafCells, _cells); x++)
            {
                float h = heights[y * vertices + x];
                if (h < min) min = h;
                if (h > max) max = h;
            }
            level[ny * n + nx] = (min, max);
        }
        levels.Add(level);
        across.Add(n);
        while (n > 1)
        {
            int m = (n + 1) / 2;
            var up = new (float Min, float Max)[m * m];
            Array.Fill(up, (float.MaxValue, float.MinValue));
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                ref var u = ref up[y / 2 * m + x / 2];
                var (min, max) = level[y * n + x];
                u = (MathF.Min(u.Min, min), MathF.Max(u.Max, max));
            }
            level = up;
            n = m;
            levels.Add(level);
            across.Add(n);
        }
        _bounds = levels.ToArray();
        _across = across.ToArray();
    }

    public int Levels => _bounds.Length;

    /// <summary>How far from the eye level <paramref name="level"/> is drawn, when level 0 reaches <paramref name="nearest"/> metres.</summary>
    public float Range(int level, float nearest) => level >= Levels - 1 ? float.MaxValue : nearest * (1 << level);

    /// <summary>
    /// The least reach level 0 may have: a node must be wholly inside its range's morph-free part
    /// for neighbours to differ by one level at most.
    /// </summary>
    public float LeastReach => LeafCells * _cell * 3f;

    /// <summary>
    /// Fills <paramref name="into"/> with the patches to draw from <paramref name="eye"/> (metres: x
    /// east, y north, z up). <paramref name="visible"/> says whether a box (min, max) may be on screen.
    /// </summary>
    public void Select(Vector3 eye, float nearest, Func<Vector3, Vector3, bool> visible, List<Patch> into)
    {
        into.Clear();
        nearest = MathF.Max(nearest, LeastReach);
        Visit(Levels - 1, 0, 0, eye, nearest, visible, into);
    }

    /// <summary>False: the node is beyond its level's reach, and its parent must draw that quarter.</summary>
    private bool Visit(int level, int nx, int ny, Vector3 eye, float nearest, Func<Vector3, Vector3, bool> visible, List<Patch> into)
    {
        int across = _across[level];
        if (nx >= across || ny >= across) return true; // off the world: nothing there to draw
        var (low, high) = _bounds[level][ny * across + nx];
        int size = LeafCells << level;
        var min = new Vector3(nx * size * _cell, ny * size * _cell, low);
        var max = new Vector3(Math.Min((nx + 1) * size, _cells) * _cell, Math.Min((ny + 1) * size, _cells) * _cell, high);
        float distance = Vector3.Distance(eye, Vector3.Clamp(eye, min, max));
        if (distance > Range(level, nearest)) return false;
        if (!visible(min, max)) return true;
        bool split = level > 0 && distance <= Range(level - 1, nearest);
        for (int q = 0; q < 4; q++)
        {
            int cx = nx * 2 + (q & 1), cy = ny * 2 + (q >> 1);
            if (split && Visit(level - 1, cx, cy, eye, nearest, visible, into)) continue;
            int px = cx * (size / 2), py = cy * (size / 2);
            if (px < _cells && py < _cells) into.Add(new Patch(px, py, level));
        }
        return true;
    }
}
