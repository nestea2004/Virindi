using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;

namespace AcClient.Core.World.Map;

/// <summary>
/// A rendered map and the piece of the world it covers. Pixel (0,0) is the north-west corner;
/// x runs east, y runs south.
/// </summary>
public sealed record MapImage(RgbaImage Image, int BlockX0, int BlockY0, int BlocksWide, int BlocksHigh)
{
    public float WestEdge => BlockX0 * Landblock.Size;
    public float SouthEdge => BlockY0 * Landblock.Size;
    public float WidthMetres => BlocksWide * Landblock.Size;
    public float HeightMetres => BlocksHigh * Landblock.Size;
    public float MetresPerPixel => WidthMetres / Image.Width;

    /// <summary>Pixel position (fractional, 0..width) of a global x/y in metres.</summary>
    public Vector2 ToPixel(float x, float y) =>
        new((x - WestEdge) / WidthMetres * Image.Width, (1f - (y - SouthEdge) / HeightMetres) * Image.Height);

    /// <summary>Global x/y in metres of a (fractional) pixel position.</summary>
    public Vector2 ToGlobal(float px, float py) =>
        new(WestEdge + px / Image.Width * WidthMetres, SouthEdge + (1f - py / Image.Height) * HeightMetres);

    /// <summary>Texture coordinates (0..1, v down) of a global x/y.</summary>
    public Vector2 ToUv(float x, float y) => ToPixel(x, y) / new Vector2(Image.Width, Image.Height);
}

/// <summary>How a map is drawn.</summary>
public sealed record MapStyle
{
    /// <summary>Multiplies slopes before shading; small maps need more to show their hills.</summary>
    public float ReliefExaggeration { get; init; } = 3f;
    /// <summary>Shade range: flat ground is 1.</summary>
    public float MinShade { get; init; } = 0.45f;
    public float MaxShade { get; init; } = 1.35f;
    /// <summary>Darkens land next to water so coastlines read.</summary>
    public float ShoreDarkening { get; init; } = 0.75f;

    public static MapStyle World { get; } = new();
    public static MapStyle Local { get; } = new() { ReliefExaggeration = 1.6f, ShoreDarkening = 0.85f };
}

/// <summary>
/// Turns terrain vertices into a coloured, hill-shaded map image: each vertex coloured by its
/// terrain type (or road), water tinted by depth type, land lit from the north-west.
/// </summary>
public static class MapRenderer
{
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-1f, 1f, 1.3f)); // from the north-west, x east, y north

    /// <summary>
    /// Renders <paramref name="grid"/> at <paramref name="pixelsPerCell"/> (a whole number ≥ 1, or 1/n
    /// to average n×n cells per pixel; the world map uses 0.5 = 2×2 cells per pixel).
    /// </summary>
    public static MapImage Render(TerrainGrid grid, TerrainColours colours, float pixelsPerCell, MapStyle? style = null,
        CancellationToken cancel = default)
    {
        style ??= MapStyle.World;
        int cellsX = grid.VerticesX - 1, cellsY = grid.VerticesY - 1;
        int width, height;
        if (pixelsPerCell >= 1f)
        {
            int n = (int)MathF.Round(pixelsPerCell);
            width = cellsX * n; height = cellsY * n;
        }
        else
        {
            int step = Math.Max(1, (int)MathF.Round(1f / pixelsPerCell));
            width = Math.Max(1, cellsX / step); height = Math.Max(1, cellsY / step);
        }

        // Pass 1: base colour, height and water mask per pixel (rows from the south).
        var colour = new Vector3[width * height];
        var h = new float[width * height];
        var water = new float[width * height];
        float scaleX = (float)cellsX / width, scaleY = (float)cellsY / height; // cells per pixel
        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancel }, py =>
        {
            for (int px = 0; px < width; px++)
            {
                int i = py * width + px;
                if (scaleX > 1f) Average(grid, colours, px * scaleX, py * scaleY, scaleX, out colour[i], out h[i], out water[i]);
                else Sample(grid, colours, (px + 0.5f) * scaleX, (py + 0.5f) * scaleY, out colour[i], out h[i], out water[i]);
            }
        });

        // Pass 2: shade and write out, flipping so the top row is north.
        float spacingX = scaleX * Landblock.CellSize, spacingY = scaleY * Landblock.CellSize;
        var pixels = new byte[width * height * 4];
        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancel }, py =>
        {
            int up = Math.Min(py + 1, height - 1), down = Math.Max(py - 1, 0);
            for (int px = 0; px < width; px++)
            {
                int i = py * width + px;
                int right = Math.Min(px + 1, width - 1), left = Math.Max(px - 1, 0);
                var c = colour[i];
                float w = water[i];
                float dx = (h[py * width + right] - h[py * width + left]) / ((right - left) * spacingX + 1e-3f);
                float dy = (h[up * width + px] - h[down * width + px]) / ((up - down) * spacingY + 1e-3f);
                var normal = Vector3.Normalize(new Vector3(-dx * style.ReliefExaggeration, -dy * style.ReliefExaggeration, 1f));
                float shade = Math.Clamp(Vector3.Dot(normal, Light) / Light.Z, style.MinShade, style.MaxShade);
                // Water is flat-lit; land is relief-shaded, and darkened where it meets water.
                float s = shade + (1f - shade) * w;
                if (w < 0.5f)
                {
                    float near = MathF.Max(MathF.Max(water[py * width + left], water[py * width + right]),
                        MathF.Max(water[up * width + px], water[down * width + px]));
                    if (near >= 0.5f) s *= style.ShoreDarkening;
                }
                c *= s;
                int o = ((height - 1 - py) * width + px) * 4;
                pixels[o] = ToByte(c.X); pixels[o + 1] = ToByte(c.Y); pixels[o + 2] = ToByte(c.Z); pixels[o + 3] = 255;
            }
        });

        return new MapImage(new RgbaImage(width, height, pixels, false), grid.BlockX0, grid.BlockY0, grid.BlocksWide, grid.BlocksHigh);
    }

    /// <summary>Generates the full world map from the dats: about 1020×1020 at 2×2 cells per pixel.</summary>
    public static MapImage RenderWorld(DatCollection dats, float pixelsPerCell = 0.5f, CancellationToken cancel = default)
    {
        var grid = TerrainGrid.LoadWorld(dats, cancel);
        var library = new TextureLibrary(dats.Portal, dats.HighRes, preferHighRes: false);
        var textures = TerrainTextures.Load(dats.Portal, library, out _);
        var colours = textures is null ? TerrainColours.Fallback : TerrainColours.FromTextures(textures);
        return Render(grid, colours, pixelsPerCell, MapStyle.World, cancel);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

    private static Vector3 VertexColour(TerrainGrid grid, TerrainColours colours, int i)
    {
        var (r, g, b) = grid.Roads[i] && !TerrainGrid.IsWater(grid.Types[i]) ? colours.Road : colours[grid.Types[i]];
        return new Vector3(r, g, b);
    }

    /// <summary>Box average over the vertices of cells [cx, cx+size) × [cy, cy+size), edges included.</summary>
    private static void Average(TerrainGrid grid, TerrainColours colours, float cx, float cy, float size,
        out Vector3 colour, out float height, out float water)
    {
        int x0 = (int)cx, y0 = (int)cy;
        int x1 = Math.Min((int)(cx + size), grid.VerticesX - 1), y1 = Math.Min((int)(cy + size), grid.VerticesY - 1);
        var sum = Vector3.Zero;
        float hs = 0, ws = 0;
        int n = 0, roads = 0;
        var roadColour = new Vector3(colours.Road.R, colours.Road.G, colours.Road.B);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            int i = grid.Index(x, y);
            var (r, g, b) = colours[grid.Types[i]];
            sum += new Vector3(r, g, b);
            hs += grid.Heights[i];
            bool wet = TerrainGrid.IsWater(grid.Types[i]);
            if (wet) ws++;
            else if (grid.Roads[i]) roads++;
            n++;
        }
        colour = sum / n;
        // A road crossing a 3×3 block touches about a third of it; show it boldly.
        colour = Vector3.Lerp(colour, roadColour, Math.Min(1f, roads * 2.2f / n));
        height = hs / n;
        water = ws / n;
    }

    /// <summary>Bilinear sample at a fractional vertex position.</summary>
    private static void Sample(TerrainGrid grid, TerrainColours colours, float vx, float vy,
        out Vector3 colour, out float height, out float water)
    {
        int x0 = Math.Clamp((int)vx, 0, grid.VerticesX - 2), y0 = Math.Clamp((int)vy, 0, grid.VerticesY - 2);
        float fx = Math.Clamp(vx - x0, 0, 1), fy = Math.Clamp(vy - y0, 0, 1);
        int i00 = grid.Index(x0, y0), i10 = grid.Index(x0 + 1, y0), i01 = grid.Index(x0, y0 + 1), i11 = grid.Index(x0 + 1, y0 + 1);
        float w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;

        // Ground blends smoothly; roads are drawn as a band where the road weight passes one half,
        // which follows the line between neighbouring road vertices.
        var ground = Ground(grid, colours, i00) * w00 + Ground(grid, colours, i10) * w10 + Ground(grid, colours, i01) * w01 + Ground(grid, colours, i11) * w11;
        float road = Road(grid, i00) * w00 + Road(grid, i10) * w10 + Road(grid, i01) * w01 + Road(grid, i11) * w11;
        var roadColour = new Vector3(colours.Road.R, colours.Road.G, colours.Road.B);
        colour = Vector3.Lerp(ground, roadColour, Math.Clamp((road - 0.4f) * 5f, 0f, 1f));
        height = grid.Heights[i00] * w00 + grid.Heights[i10] * w10 + grid.Heights[i01] * w01 + grid.Heights[i11] * w11;
        water = Wet(grid, i00) * w00 + Wet(grid, i10) * w10 + Wet(grid, i01) * w01 + Wet(grid, i11) * w11;
    }

    private static Vector3 Ground(TerrainGrid grid, TerrainColours colours, int i)
    {
        var (r, g, b) = colours[grid.Types[i]];
        return new Vector3(r, g, b);
    }

    private static float Road(TerrainGrid grid, int i) => grid.Roads[i] && !TerrainGrid.IsWater(grid.Types[i]) ? 1f : 0f;
    private static float Wet(TerrainGrid grid, int i) => TerrainGrid.IsWater(grid.Types[i]) ? 1f : 0f;
}
