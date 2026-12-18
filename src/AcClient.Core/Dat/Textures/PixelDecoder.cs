using System.Buffers.Binary;

namespace AcClient.Core.Dat.Textures;

/// <summary>
/// Converts RenderSurface pixel data to RGBA8. Multi-byte formats are little-endian D3D layouts,
/// so e.g. A8R8G8B8 is stored B,G,R,A and R8G8B8 is stored B,G,R; the custom landscape RGB format
/// is the exception and is stored R,G,B.
/// </summary>
public static class PixelDecoder
{
    /// <summary>Whether <see cref="Decode"/> can handle this format (indexed ones need a palette).</summary>
    public static bool IsSupported(SurfacePixelFormat format) => format switch
    {
        SurfacePixelFormat.R8G8B8 or SurfacePixelFormat.CustomB8G8R8 or SurfacePixelFormat.CustomLscapeR8G8B8
            or SurfacePixelFormat.A8R8G8B8 or SurfacePixelFormat.X8R8G8B8 or SurfacePixelFormat.A8B8G8R8
            or SurfacePixelFormat.X8B8G8R8 or SurfacePixelFormat.CustomR8G8B8A8 or SurfacePixelFormat.CustomA8B8G8R8
            or SurfacePixelFormat.R5G6B5 or SurfacePixelFormat.X1R5G5B5 or SurfacePixelFormat.A1R5G5B5
            or SurfacePixelFormat.A4R4G4B4 or SurfacePixelFormat.X4R4G4B4
            or SurfacePixelFormat.A8 or SurfacePixelFormat.CustomLscapeAlpha or SurfacePixelFormat.L8
            or SurfacePixelFormat.P8 or SurfacePixelFormat.Index16
            or SurfacePixelFormat.Dxt1 or SurfacePixelFormat.Dxt2 or SurfacePixelFormat.Dxt3
            or SurfacePixelFormat.Dxt4 or SurfacePixelFormat.Dxt5 => true,
        _ => false,
    };

    /// <summary>
    /// Decodes a texture. Indexed formats look colours up in <paramref name="palette"/> (0xAARRGGBB);
    /// with <paramref name="clipMap"/>, indices below 8 become fully transparent, as the client does
    /// for Base1ClipMap surfaces. A8 / landscape-alpha maps decode to grey with the same alpha.
    /// Throws <see cref="InvalidDataException"/> or <see cref="NotSupportedException"/> on failure.
    /// </summary>
    public static RgbaImage Decode(RenderSurface tex, uint[]? palette = null, bool clipMap = false)
    {
        int w = tex.Width, h = tex.Height, n = w * h;
        var src = tex.Data.AsSpan();
        var dst = new byte[n * 4];

        switch (tex.Format)
        {
            case SurfacePixelFormat.Dxt1:
                return RgbaImage.FromPixels(w, h, DxtDecoder.DecodeDxt1(src, w, h));
            case SurfacePixelFormat.Dxt2 or SurfacePixelFormat.Dxt3:
                return RgbaImage.FromPixels(w, h, DxtDecoder.DecodeDxt3(src, w, h));
            case SurfacePixelFormat.Dxt4 or SurfacePixelFormat.Dxt5:
                return RgbaImage.FromPixels(w, h, DxtDecoder.DecodeDxt5(src, w, h));

            case SurfacePixelFormat.R8G8B8 or SurfacePixelFormat.CustomB8G8R8:
                Need(src, n * 3, tex);
                for (int i = 0; i < n; i++) Put(dst, i, src[i * 3 + 2], src[i * 3 + 1], src[i * 3], 255);
                break;
            case SurfacePixelFormat.CustomLscapeR8G8B8:
                Need(src, n * 3, tex);
                for (int i = 0; i < n; i++) Put(dst, i, src[i * 3], src[i * 3 + 1], src[i * 3 + 2], 255);
                break;

            case SurfacePixelFormat.A8R8G8B8 or SurfacePixelFormat.X8R8G8B8:
            {
                Need(src, n * 4, tex);
                bool opaque = tex.Format == SurfacePixelFormat.X8R8G8B8;
                for (int i = 0; i < n; i++)
                    Put(dst, i, src[i * 4 + 2], src[i * 4 + 1], src[i * 4], opaque ? (byte)255 : src[i * 4 + 3]);
                break;
            }
            case SurfacePixelFormat.A8B8G8R8 or SurfacePixelFormat.X8B8G8R8 or SurfacePixelFormat.CustomA8B8G8R8:
            {
                Need(src, n * 4, tex);
                bool opaque = tex.Format == SurfacePixelFormat.X8B8G8R8;
                for (int i = 0; i < n; i++)
                    Put(dst, i, src[i * 4], src[i * 4 + 1], src[i * 4 + 2], opaque ? (byte)255 : src[i * 4 + 3]);
                break;
            }
            case SurfacePixelFormat.CustomR8G8B8A8: // 0xRRGGBBAA as a little-endian dword: A,B,G,R in memory
                Need(src, n * 4, tex);
                for (int i = 0; i < n; i++) Put(dst, i, src[i * 4 + 3], src[i * 4 + 2], src[i * 4 + 1], src[i * 4]);
                break;

            case SurfacePixelFormat.R5G6B5:
                Need(src, n * 2, tex);
                for (int i = 0; i < n; i++)
                {
                    Expand565(BinaryPrimitives.ReadUInt16LittleEndian(src[(i * 2)..]), out byte r, out byte g, out byte b);
                    Put(dst, i, r, g, b, 255);
                }
                break;
            case SurfacePixelFormat.X1R5G5B5 or SurfacePixelFormat.A1R5G5B5:
            {
                Need(src, n * 2, tex);
                bool hasAlpha = tex.Format == SurfacePixelFormat.A1R5G5B5;
                for (int i = 0; i < n; i++)
                {
                    ushort v = BinaryPrimitives.ReadUInt16LittleEndian(src[(i * 2)..]);
                    Put(dst, i, Expand5(v >> 10), Expand5(v >> 5), Expand5(v),
                        hasAlpha && (v & 0x8000) == 0 ? (byte)0 : (byte)255);
                }
                break;
            }
            case SurfacePixelFormat.A4R4G4B4 or SurfacePixelFormat.X4R4G4B4:
            {
                Need(src, n * 2, tex);
                bool hasAlpha = tex.Format == SurfacePixelFormat.A4R4G4B4;
                for (int i = 0; i < n; i++)
                {
                    ushort v = BinaryPrimitives.ReadUInt16LittleEndian(src[(i * 2)..]);
                    Put(dst, i, (byte)((v >> 8 & 0xF) * 17), (byte)((v >> 4 & 0xF) * 17), (byte)((v & 0xF) * 17),
                        hasAlpha ? (byte)((v >> 12 & 0xF) * 17) : (byte)255);
                }
                break;
            }

            case SurfacePixelFormat.A8 or SurfacePixelFormat.CustomLscapeAlpha:
                Need(src, n, tex);
                for (int i = 0; i < n; i++) Put(dst, i, src[i], src[i], src[i], src[i]);
                break;
            case SurfacePixelFormat.L8:
                Need(src, n, tex);
                for (int i = 0; i < n; i++) Put(dst, i, src[i], src[i], src[i], 255);
                break;

            case SurfacePixelFormat.P8:
                Need(src, n, tex);
                if (palette is null) // no palette: show the indices as grey
                    for (int i = 0; i < n; i++) Put(dst, i, src[i], src[i], src[i], 255);
                else
                    for (int i = 0; i < n; i++) PutIndexed(dst, i, src[i], palette, clipMap);
                break;
            case SurfacePixelFormat.Index16:
                Need(src, n * 2, tex);
                if (palette is null) throw new InvalidDataException($"Texture 0x{tex.Id:X8} is indexed but has no palette.");
                for (int i = 0; i < n; i++)
                    PutIndexed(dst, i, BinaryPrimitives.ReadUInt16LittleEndian(src[(i * 2)..]), palette, clipMap);
                break;

            case SurfacePixelFormat.CustomRawJpeg:
                throw new NotSupportedException("JPEG textures are not supported.");
            default:
                throw new NotSupportedException($"Pixel format {tex.Format} ({(uint)tex.Format}) is not supported.");
        }
        return RgbaImage.FromPixels(w, h, dst);
    }

    /// <summary>Expands an R5G6B5 colour to 8 bits per channel by bit replication (so 31 maps to 255).</summary>
    public static void Expand565(ushort v, out byte r, out byte g, out byte b)
    {
        r = Expand5(v >> 11);
        int g6 = (v >> 5) & 0x3F;
        g = (byte)((g6 << 2) | (g6 >> 4));
        b = Expand5(v);
    }

    private static byte Expand5(int v)
    {
        v &= 0x1F;
        return (byte)((v << 3) | (v >> 2));
    }

    private static void PutIndexed(byte[] dst, int i, int index, uint[] palette, bool clipMap)
    {
        if (clipMap && index < 8) { Put(dst, i, 0, 0, 0, 0); return; }
        uint c = index < palette.Length ? palette[index] : 0xFFFF00FF; // out of range: magenta
        Put(dst, i, (byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24));
    }

    private static void Put(byte[] dst, int i, byte r, byte g, byte b, byte a)
    {
        int d = i * 4;
        dst[d] = r; dst[d + 1] = g; dst[d + 2] = b; dst[d + 3] = a;
    }

    private static void Need(ReadOnlySpan<byte> src, int bytes, RenderSurface tex)
    {
        if (src.Length < bytes)
            throw new InvalidDataException($"Texture 0x{tex.Id:X8} ({tex.Format} {tex.Width}x{tex.Height}) has {src.Length} bytes, needs {bytes}.");
    }
}
