using System.Buffers.Binary;

namespace AcClient.Core.Dat.Textures;

/// <summary>Block-compression (S3TC) decoding to RGBA8. Images smaller than 4x4 still use whole blocks.</summary>
public static class DxtDecoder
{
    /// <summary>Bytes needed for an image of this size: 8 per 4x4 block for DXT1, 16 otherwise.</summary>
    public static int RequiredBytes(int width, int height, bool dxt1) =>
        Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * (dxt1 ? 8 : 16);

    public static byte[] DecodeDxt1(ReadOnlySpan<byte> src, int width, int height) => Decode(src, width, height, 1);
    public static byte[] DecodeDxt3(ReadOnlySpan<byte> src, int width, int height) => Decode(src, width, height, 3);
    public static byte[] DecodeDxt5(ReadOnlySpan<byte> src, int width, int height) => Decode(src, width, height, 5);

    private static byte[] Decode(ReadOnlySpan<byte> src, int width, int height, int kind)
    {
        int blockBytes = kind == 1 ? 8 : 16;
        if (src.Length < RequiredBytes(width, height, kind == 1))
            throw new InvalidDataException($"DXT{kind} data too short for {width}x{height}.");

        var dst = new byte[width * height * 4];
        int blocksX = Math.Max(1, (width + 3) / 4), blocksY = Math.Max(1, (height + 3) / 4);
        Span<byte> colors = stackalloc byte[16]; // 4 palette entries, RGBA
        Span<byte> alphas = stackalloc byte[16]; // per-pixel alpha of the current block

        int offset = 0;
        for (int by = 0; by < blocksY; by++)
        for (int bx = 0; bx < blocksX; bx++, offset += blockBytes)
        {
            var block = src.Slice(offset, blockBytes);
            var colorBlock = kind == 1 ? block : block[8..];

            if (kind == 3) ExplicitAlpha(block, alphas);
            else if (kind == 5) InterpolatedAlpha(block, alphas);

            ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(colorBlock);
            ushort c1 = BinaryPrimitives.ReadUInt16LittleEndian(colorBlock[2..]);
            ColorPalette(c0, c1, fourColor: kind != 1 || c0 > c1, colors);
            uint indices = BinaryPrimitives.ReadUInt32LittleEndian(colorBlock[4..]);

            for (int py = 0; py < 4; py++)
            for (int px = 0; px < 4; px++)
            {
                int x = bx * 4 + px, y = by * 4 + py;
                int p = py * 4 + px;
                if (x >= width || y >= height) continue;
                int ci = (int)(indices >> (2 * p)) & 3;
                int d = (y * width + x) * 4;
                dst[d] = colors[ci * 4];
                dst[d + 1] = colors[ci * 4 + 1];
                dst[d + 2] = colors[ci * 4 + 2];
                dst[d + 3] = kind == 1 ? colors[ci * 4 + 3] : alphas[p];
            }
        }
        return dst;
    }

    private static void ColorPalette(ushort c0, ushort c1, bool fourColor, Span<byte> pal)
    {
        PixelDecoder.Expand565(c0, out pal[0], out pal[1], out pal[2]);
        PixelDecoder.Expand565(c1, out pal[4], out pal[5], out pal[6]);
        pal[3] = pal[7] = 255;
        for (int ch = 0; ch < 3; ch++)
        {
            int a = pal[ch], b = pal[4 + ch];
            if (fourColor)
            {
                pal[8 + ch] = (byte)((2 * a + b + 1) / 3);
                pal[12 + ch] = (byte)((a + 2 * b + 1) / 3);
            }
            else
            {
                pal[8 + ch] = (byte)((a + b) / 2);
                pal[12 + ch] = 0;
            }
        }
        pal[11] = 255;
        pal[15] = fourColor ? (byte)255 : (byte)0; // DXT1 3-colour mode: index 3 is transparent black
    }

    private static void ExplicitAlpha(ReadOnlySpan<byte> block, Span<byte> alphas)
    {
        ulong bits = BinaryPrimitives.ReadUInt64LittleEndian(block);
        for (int i = 0; i < 16; i++)
            alphas[i] = (byte)(((bits >> (4 * i)) & 0xF) * 17);
    }

    private static void InterpolatedAlpha(ReadOnlySpan<byte> block, Span<byte> alphas)
    {
        int a0 = block[0], a1 = block[1];
        Span<byte> table = stackalloc byte[8];
        table[0] = (byte)a0;
        table[1] = (byte)a1;
        if (a0 > a1)
            for (int i = 1; i < 7; i++) table[i + 1] = (byte)(((7 - i) * a0 + i * a1 + 3) / 7);
        else
        {
            for (int i = 1; i < 5; i++) table[i + 1] = (byte)(((5 - i) * a0 + i * a1 + 2) / 5);
            table[6] = 0;
            table[7] = 255;
        }
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)block[2 + i] << (8 * i);
        for (int i = 0; i < 16; i++)
            alphas[i] = table[(int)((bits >> (3 * i)) & 7)];
    }
}
