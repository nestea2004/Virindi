using AcClient.Core.Dat.Textures;

namespace AcClient.Core.Tests.Textures;

/// <summary>Decoder checks on hand-made data (no dats needed).</summary>
public class PixelDecoderTests
{
    private static RenderSurface Tex(SurfacePixelFormat f, int w, int h, byte[] data, uint palette = 0) =>
        new(0x06000001, w, h, f, data, palette);

    [Fact]
    public void A8R8G8B8_IsStoredBgra()
    {
        var img = PixelDecoder.Decode(Tex(SurfacePixelFormat.A8R8G8B8, 1, 1, [0x30, 0x20, 0x10, 0x80]));
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30, 0x80 }, img.Pixels);
        Assert.True(img.HasAlpha);
    }

    [Fact]
    public void R8G8B8_IsStoredBgr_LandscapeIsRgb()
    {
        Assert.Equal(new byte[] { 3, 2, 1, 255 }, PixelDecoder.Decode(Tex(SurfacePixelFormat.R8G8B8, 1, 1, [1, 2, 3])).Pixels);
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, PixelDecoder.Decode(Tex(SurfacePixelFormat.CustomLscapeR8G8B8, 1, 1, [1, 2, 3])).Pixels);
    }

    [Fact]
    public void R5G6B5_WhiteIsWhite()
    {
        var img = PixelDecoder.Decode(Tex(SurfacePixelFormat.R5G6B5, 1, 1, [0xFF, 0xFF]));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, img.Pixels);
        Assert.False(img.HasAlpha);
    }

    [Fact]
    public void A4R4G4B4_ExpandsNibbles()
    {
        // 0x8F00: a=8, r=15, g=0, b=0
        var img = PixelDecoder.Decode(Tex(SurfacePixelFormat.A4R4G4B4, 1, 1, [0x00, 0x8F]));
        Assert.Equal(new byte[] { 255, 0, 0, 136 }, img.Pixels);
    }

    [Fact]
    public void Index16_UsesPalette_AndClipMapCutsLowIndices()
    {
        var palette = new uint[16];
        palette[3] = 0xFF112233;
        palette[9] = 0xFF445566;
        var tex = Tex(SurfacePixelFormat.Index16, 2, 1, [3, 0, 9, 0]);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 255, 0x44, 0x55, 0x66, 255 }, PixelDecoder.Decode(tex, palette).Pixels);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0x44, 0x55, 0x66, 255 }, PixelDecoder.Decode(tex, palette, clipMap: true).Pixels);
    }

    [Fact]
    public void Dxt1_DecodesBothColourModes()
    {
        // c0 = red (0xF800) > c1 = blue (0x001F): 4-colour mode. All indices 0 -> red, except pixel 1 -> index 1 (blue).
        byte[] four = [0x00, 0xF8, 0x1F, 0x00, 0b0000_0100, 0, 0, 0];
        var img = PixelDecoder.Decode(Tex(SurfacePixelFormat.Dxt1, 4, 4, four));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, img.Pixels[..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, img.Pixels[4..8]);
        Assert.False(img.HasAlpha);

        // c0 <= c1: 3-colour mode, index 3 is transparent.
        byte[] three = [0x1F, 0x00, 0x00, 0xF8, 0xFF, 0xFF, 0xFF, 0xFF];
        var clear = PixelDecoder.Decode(Tex(SurfacePixelFormat.Dxt1, 4, 4, three));
        Assert.All(Enumerable.Range(0, 16), i => Assert.Equal(0, clear.Pixels[i * 4 + 3]));
    }

    [Fact]
    public void Dxt5_InterpolatesAlpha_AndCropsSmallImages()
    {
        // a0 = 255, a1 = 0, every alpha index 1 -> 0; colour all c0 white.
        byte[] block = [255, 0, 0b01001001, 0b10010010, 0b00100100, 0b01001001, 0b10010010, 0b00100100,
                        0xFF, 0xFF, 0x00, 0x00, 0, 0, 0, 0];
        var img = PixelDecoder.Decode(Tex(SurfacePixelFormat.Dxt5, 2, 2, block));
        Assert.Equal(16, img.Pixels.Length);
        Assert.Equal(new byte[] { 255, 255, 255, 0 }, img.Pixels[..4]);
    }

    [Fact]
    public void ShortData_Throws()
    {
        Assert.Throws<InvalidDataException>(() => PixelDecoder.Decode(Tex(SurfacePixelFormat.A8R8G8B8, 4, 4, new byte[10])));
    }
}
