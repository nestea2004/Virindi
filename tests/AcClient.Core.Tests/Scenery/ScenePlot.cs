using System.Buffers.Binary;
using System.IO.Compression;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Scenery;

namespace AcClient.Core.Tests.Scenery;

/// <summary>Top-down plot of scenery over terrain types, roads and buildings, written as a PNG.</summary>
internal static class ScenePlot
{
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "virindi-tests", "scenery");
    private const int PixelsPerMetre = 3;

    /// <summary>Plots a square of landblocks (south-west corner first); returns the path, or null if the scratch folder is unavailable.</summary>
    public static string? Write(string name, DatCollection dats, SceneryGenerator generator, int x0, int y0, int blocks)
    {
        if (!Directory.Exists(Path.GetDirectoryName(Folder))) return null;
        Directory.CreateDirectory(Folder);

        int blockPx = (int)Landblock.Size * PixelsPerMetre, size = blockPx * blocks;
        var rgb = new byte[size * size * 3];

        for (int bx = 0; bx < blocks; bx++)
        for (int by = 0; by < blocks; by++)
        {
            var block = dats.GetLandblock(x0 + bx, y0 + by);
            if (block is null) continue;
            int ox = bx * blockPx, oy = by * blockPx;

            // Ground: colour of the nearest vertex's terrain type, roads grey, cell grid faint.
            for (int px = 0; px < blockPx; px++)
            for (int py = 0; py < blockPx; py++)
            {
                float lx = (px + 0.5f) / PixelsPerMetre, ly = (py + 0.5f) / PixelsPerMetre;
                int vx = (int)MathF.Round(lx / Landblock.CellSize), vy = (int)MathF.Round(ly / Landblock.CellSize);
                var c = block.IsRoadAt(vx, vy) ? (150, 140, 120) : TerrainColour(block.TypeAt(vx, vy));
                if (px % (24 * PixelsPerMetre) == 0 || py % (24 * PixelsPerMetre) == 0) c = (c.Item1 * 3 / 4, c.Item2 * 3 / 4, c.Item3 * 3 / 4);
                if (px == 0 || py == 0) c = (255, 255, 255);
                Set(rgb, size, ox + px, oy + py, c);
            }

            if (dats.GetLandblockInfo(x0 + bx, y0 + by) is { } info)
                foreach (var b in info.Buildings)
                    Dot(rgb, size, ox + (int)(b.Origin.X * PixelsPerMetre), oy + (int)(b.Origin.Y * PixelsPerMetre), 6, (220, 30, 30));

            foreach (var s in generator.Generate(x0 + bx, y0 + by))
            {
                var colour = (s.ModelId >> 24) == 0x02 ? (10, 60, 10) : (90, 50, 20);
                Dot(rgb, size, ox + (int)(s.Origin.X * PixelsPerMetre), oy + (int)(s.Origin.Y * PixelsPerMetre), 2, colour);
            }
        }

        string path = Path.Combine(Folder, name + ".png");
        WritePng(path, size, size, rgb);
        return path;
    }

    private static (int, int, int) TerrainColour(TerrainType t) => t switch
    {
        TerrainType.Grassland or TerrainType.LushGrass or TerrainType.PatchyGrassland => (110, 170, 80),
        TerrainType.MarshSparseSwamp => (90, 120, 80),
        TerrainType.MudRichDirt or TerrainType.PackedDirt or TerrainType.PatchyDirt => (150, 120, 80),
        TerrainType.SandYellow or TerrainType.SandGrey or TerrainType.SandRockStrewn => (220, 200, 140),
        TerrainType.Snow or TerrainType.Ice => (235, 235, 245),
        TerrainType.WaterRunning or TerrainType.WaterStandingFresh or TerrainType.WaterShallowSea
            or TerrainType.WaterShallowStillSea or TerrainType.WaterDeepSea => (60, 100, 200),
        TerrainType.ObsidianPlain => (50, 40, 50),
        _ => (140, 140, 130), // rock
    };

    private static void Dot(byte[] rgb, int size, int cx, int cy, int r, (int, int, int) c)
    {
        for (int x = cx - r; x <= cx + r; x++)
        for (int y = cy - r; y <= cy + r; y++)
            if (x >= 0 && y >= 0 && x < size && y < size) Set(rgb, size, x, y, c);
    }

    /// <summary>Sets a pixel; image rows run north to south so north is up.</summary>
    private static void Set(byte[] rgb, int size, int x, int y, (int R, int G, int B) c)
    {
        int i = ((size - 1 - y) * size + x) * 3;
        rgb[i] = (byte)c.R;
        rgb[i + 1] = (byte)c.G;
        rgb[i + 2] = (byte)c.B;
    }

    private static void WritePng(string path, int width, int height, byte[] rgb)
    {
        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // RGB
        Chunk(file, "IHDR", header);

        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0); // no filter
                z.Write(rgb, y * width * 3, width * 3);
            }
        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> b4 = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b4, data.Length);
        s.Write(b4);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(b4, Crc(Crc(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF);
        s.Write(b4);
    }

    private static uint Crc(uint crc, byte[] data)
    {
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }
}
