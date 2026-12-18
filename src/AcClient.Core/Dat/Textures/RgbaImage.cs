namespace AcClient.Core.Dat.Textures;

/// <summary>A decoded image: RGBA8 pixels, row-major, top row first.</summary>
/// <param name="HasAlpha">True when at least one pixel is not fully opaque.</param>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels, bool HasAlpha)
{
    /// <summary>Wraps a pixel buffer, working out <see cref="HasAlpha"/> from its contents.</summary>
    public static RgbaImage FromPixels(int width, int height, byte[] pixels)
    {
        bool alpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 255) { alpha = true; break; }
        return new RgbaImage(width, height, pixels, alpha);
    }

    /// <summary>A 1x1 image of one colour.</summary>
    public static RgbaImage Solid(byte r, byte g, byte b, byte a) => new(1, 1, [r, g, b, a], a != 255);
}
