using AcClient.Core.Net;

namespace AcClient.Core.Dat.Textures;

/// <summary>
/// A raw texture (0x06 RenderSurface): dimensions, pixel format and undecoded pixel bytes.
/// Indexed formats (P8, INDEX16) also name their default palette.
/// </summary>
public sealed record RenderSurface(uint Id, int Width, int Height, SurfacePixelFormat Format, byte[] Data, uint DefaultPaletteId)
{
    public bool IsIndexed => Format is SurfacePixelFormat.P8 or SurfacePixelFormat.Index16;

    public static RenderSurface Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        r.ReadUInt32(); // data category, always 0
        int width = r.ReadInt32();
        int height = r.ReadInt32();
        var format = (SurfacePixelFormat)r.ReadUInt32();
        int length = r.ReadInt32();
        // JPEG textures carry their size inside the JPEG stream and store 0x0 here.
        bool sizeInData = format == SurfacePixelFormat.CustomRawJpeg;
        if (!sizeInData && (width <= 0 || height <= 0 || width > 8192 || height > 8192))
            throw new InvalidDataException($"Bad texture size {width}x{height}.");
        byte[] pixels = r.ReadBytes(length).ToArray();
        uint palette = format is SurfacePixelFormat.P8 or SurfacePixelFormat.Index16 && r.Remaining >= 4 ? r.ReadUInt32() : 0;
        return new RenderSurface(id, width, height, format, pixels, palette);
    }
}

/// <summary>A palette (0x04): a list of 0xAARRGGBB colours.</summary>
public sealed record Palette(uint Id, uint[] Colors)
{
    public static Palette Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        int count = r.ReadInt32();
        if (count < 0 || count > r.Remaining / 4) throw new InvalidDataException($"Bad palette size {count}.");
        var colors = new uint[count];
        for (int i = 0; i < count; i++) colors[i] = r.ReadUInt32();
        return new Palette(id, colors);
    }
}

/// <summary>A SurfaceTexture (0x05): the RenderSurfaces of one image, highest quality first.</summary>
public sealed record SurfaceTexture(uint Id, uint[] Textures)
{
    public static SurfaceTexture Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        r.ReadUInt32(); // data category
        r.ReadByte();   // texture type (2 = 2D)
        int count = r.ReadInt32();
        if (count < 0 || count > r.Remaining / 4) throw new InvalidDataException($"Bad texture count {count}.");
        var ids = new uint[count];
        for (int i = 0; i < count; i++) ids[i] = r.ReadUInt32();
        return new SurfaceTexture(id, ids);
    }
}
