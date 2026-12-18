namespace AcClient.Core.Dat.Textures;

/// <summary>Surface type flags (portal.dat 0x08 files).</summary>
[Flags]
public enum SurfaceFlags : uint
{
    None = 0,
    Base1Solid = 0x1,
    Base1Image = 0x2,
    /// <summary>Image with cut-out transparency: for indexed textures, palette indices below 8 are holes.</summary>
    Base1ClipMap = 0x4,
    Translucent = 0x10,
    Diffuse = 0x20,
    Luminous = 0x40,
    Alpha = 0x100,
    InvAlpha = 0x200,
    Additive = 0x10000,
    Detail = 0x20000,
    Gouraud = 0x10000000,
    Stippled = 0x40000000,
    Perspective = 0x80000000,
}

/// <summary>
/// A parsed Surface (0x08): either a solid colour or a SurfaceTexture (0x05) reference with an
/// optional palette override, plus material values.
/// </summary>
/// <param name="ColorArgb">The solid colour as 0xAARRGGBB; 0 for textured surfaces.</param>
/// <param name="TextureId">The SurfaceTexture (0x05) id; 0 for solid surfaces.</param>
/// <param name="PaletteId">Palette (0x04) replacing the texture's default palette; 0 for none.</param>
/// <param name="Translucency">0 = opaque, 1 = invisible. Not baked into decoded pixels.</param>
public sealed record SurfaceInfo(
    uint Id,
    SurfaceFlags Flags,
    uint ColorArgb,
    uint TextureId,
    uint PaletteId,
    float Translucency,
    float Luminosity,
    float Diffuse)
{
    public bool IsSolid => (Flags & (SurfaceFlags.Base1Image | SurfaceFlags.Base1ClipMap)) == 0;
    public bool IsClipMap => Flags.HasFlag(SurfaceFlags.Base1ClipMap);
    public bool IsTranslucent => Flags.HasFlag(SurfaceFlags.Translucent) || Translucency > 0;
    public bool UsesAlpha => (Flags & (SurfaceFlags.Alpha | SurfaceFlags.InvAlpha)) != 0;
    public bool IsAdditive => Flags.HasFlag(SurfaceFlags.Additive);
    public bool IsLuminous => Flags.HasFlag(SurfaceFlags.Luminous);

    /// <summary>Parses a Surface file. These have no id header: the type flags come first.</summary>
    public static SurfaceInfo Parse(uint id, byte[] data)
    {
        var r = new Net.PacketReader(data);
        var flags = (SurfaceFlags)r.ReadUInt32();
        uint color = 0, texture = 0, palette = 0;
        if ((flags & (SurfaceFlags.Base1Image | SurfaceFlags.Base1ClipMap)) != 0)
        {
            texture = r.ReadUInt32();
            palette = r.ReadUInt32();
        }
        else
        {
            color = r.ReadUInt32();
        }
        float translucency = r.ReadSingle();
        float luminosity = r.ReadSingle();
        float diffuse = r.ReadSingle();
        return new SurfaceInfo(id, flags, color, texture, palette, translucency, luminosity, diffuse);
    }
}
