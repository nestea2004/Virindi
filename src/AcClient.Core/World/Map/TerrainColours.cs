using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;

namespace AcClient.Core.World.Map;

/// <summary>
/// One flat colour per terrain type for the map: the average colour of the type's ground texture,
/// a little more saturated so the map reads at a glance. Colours are linear 0..1 RGB.
/// </summary>
public sealed class TerrainColours
{
    public const int TypeCount = 32;

    private readonly (float R, float G, float B)[] _colours;

    private TerrainColours((float, float, float)[] colours) => _colours = colours;

    public (float R, float G, float B) this[int type] => _colours[type & 31];

    /// <summary>Roads: packed dirt, a touch lighter than the ground around it.</summary>
    public (float R, float G, float B) Road { get; init; } = (0.62f, 0.53f, 0.40f);

    /// <summary>Hand-picked colours, used where a type has no readable texture (and in tests).</summary>
    public static TerrainColours Fallback
    {
        get
        {
            var c = new (float, float, float)[TypeCount];
            Array.Fill(c, (0.45f, 0.50f, 0.32f));
            void Set(TerrainType t, float r, float g, float b) => c[(int)t] = (r, g, b);
            Set(TerrainType.BarrenRock, 0.45f, 0.42f, 0.38f);
            Set(TerrainType.Grassland, 0.36f, 0.48f, 0.20f);
            Set(TerrainType.Ice, 0.78f, 0.86f, 0.92f);
            Set(TerrainType.LushGrass, 0.26f, 0.44f, 0.16f);
            Set(TerrainType.MarshSparseSwamp, 0.33f, 0.38f, 0.22f);
            Set(TerrainType.MudRichDirt, 0.38f, 0.29f, 0.19f);
            Set(TerrainType.ObsidianPlain, 0.18f, 0.16f, 0.18f);
            Set(TerrainType.PackedDirt, 0.55f, 0.45f, 0.32f);
            Set(TerrainType.PatchyDirt, 0.48f, 0.42f, 0.28f);
            Set(TerrainType.PatchyGrassland, 0.42f, 0.47f, 0.25f);
            Set(TerrainType.SandYellow, 0.80f, 0.70f, 0.45f);
            Set(TerrainType.SandGrey, 0.62f, 0.60f, 0.54f);
            Set(TerrainType.SandRockStrewn, 0.66f, 0.58f, 0.44f);
            Set(TerrainType.SedimentaryRock, 0.55f, 0.46f, 0.36f);
            Set(TerrainType.SemiBarrenRock, 0.47f, 0.45f, 0.36f);
            Set(TerrainType.Snow, 0.92f, 0.93f, 0.96f);
            Set(TerrainType.WaterRunning, 0.20f, 0.38f, 0.55f);
            Set(TerrainType.WaterStandingFresh, 0.18f, 0.34f, 0.50f);
            Set(TerrainType.WaterShallowSea, 0.17f, 0.36f, 0.52f);
            Set(TerrainType.WaterShallowStillSea, 0.16f, 0.33f, 0.50f);
            Set(TerrainType.WaterDeepSea, 0.08f, 0.17f, 0.32f);
            return new TerrainColours(c);
        }
    }

    /// <summary>Averages each type's ground texture. Types without one keep the <see cref="Fallback"/> colour.</summary>
    public static TerrainColours FromTextures(TerrainTextures textures, float saturation = 1.3f)
    {
        var fallback = Fallback;
        var c = new (float, float, float)[TypeCount];
        for (int t = 0; t < TypeCount; t++)
        {
            c[t] = fallback[t];
            RgbaImage? image;
            try { image = textures.GetTerrainTexture((TerrainType)t); }
            catch (Exception) { image = null; }
            if (image is null || image.Pixels.Length < 4) continue;
            c[t] = Saturate(Average(image), saturation);
        }
        // Water reads best as a clear blue whatever the texture's average is; keep the
        // texture's brightness but pull it towards the fallback hue.
        for (int t = (int)TerrainType.WaterRunning; t <= (int)TerrainType.WaterDeepSea; t++)
            c[t] = Mix(c[t], fallback[t], 0.6f);
        return new TerrainColours(c);
    }

    /// <summary>The mean RGB of an image, 0..1, sampling at most ~64k pixels.</summary>
    public static (float R, float G, float B) Average(RgbaImage image)
    {
        int count = image.Width * image.Height;
        int step = Math.Max(1, count / 65536);
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int p = 0; p < count; p += step)
        {
            int i = p * 4;
            r += image.Pixels[i]; g += image.Pixels[i + 1]; b += image.Pixels[i + 2];
            n++;
        }
        return ((float)(r / n / 255), (float)(g / n / 255), (float)(b / n / 255));
    }

    private static (float, float, float) Saturate((float R, float G, float B) c, float amount)
    {
        float grey = c.R * 0.3f + c.G * 0.59f + c.B * 0.11f;
        return (Math.Clamp(grey + (c.R - grey) * amount, 0, 1), Math.Clamp(grey + (c.G - grey) * amount, 0, 1),
            Math.Clamp(grey + (c.B - grey) * amount, 0, 1));
    }

    private static (float, float, float) Mix((float R, float G, float B) a, (float R, float G, float B) b, float t) =>
        (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
}
