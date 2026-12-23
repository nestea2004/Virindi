using AcClient.Core.Dat.Sky;
using Godot;

namespace Virindi.World;

/// <summary>
/// The original client's lighting in Godot's terms. It lit in screen brightness: a face got the
/// ambient light, plus the sun's on a face toward it, each its brightness times its colour, the sum
/// capped at full. Godot adds light linearly, so the same numbers looked far brighter in shade and
/// at night. These pick Godot values that give the original's brightness exactly on a face in shade
/// and on one facing the sun, and close to it between.
/// <para>Surfaces: their luminosity is light of their own (1 = full brightness, whatever the light
/// around), and their diffuse value how much of the light around them they take.</para>
/// </summary>
public static class SkyLight
{
    /// <summary>The ambient light and the sun's addition to it, linear, per channel.</summary>
    public static (Vector3 Ambient, Vector3 Sun) From(SkyState s)
    {
        var amb = s.AmbientColor * s.AmbientBrightness;
        var shade = Cap(amb);
        var lit = Cap(System.Numerics.Vector3.Min(amb, System.Numerics.Vector3.One) + s.SunColor * s.SunBrightness);
        var ambient = Linear(shade);
        return (ambient, (Linear(lit) - ambient).Max(Vector3.Zero));
    }

    /// <summary>A Godot light colour and energy that together give <paramref name="linear"/>.</summary>
    public static (Color Colour, float Energy) ColourAndEnergy(Vector3 linear)
    {
        float energy = Math.Max(linear.X, Math.Max(linear.Y, linear.Z));
        if (energy <= 1e-5f) return (Colors.Black, 0);
        var c = linear / energy;
        return (new Color(Screen(c.X), Screen(c.Y), Screen(c.Z)), energy);
    }

    /// <summary>A surface's own light and its share of the light around it.</summary>
    public static void Shade(StandardMaterial3D material, float luminosity, float diffuse, bool luminousFlag)
    {
        luminosity = luminousFlag ? 1 : Math.Clamp(luminosity, 0, 1);
        if (luminosity >= 0.99f) { material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded; return; }
        diffuse = Math.Clamp(diffuse, 0, 1);
        if (diffuse < 0.999f)
        {
            var c = material.AlbedoColor;
            material.AlbedoColor = new Color(c.R * diffuse, c.G * diffuse, c.B * diffuse, c.A);
        }
        if (luminosity > 0.001f)
        {
            // Its own light: the texture at this share of full brightness, added to what it is lit by.
            material.EmissionEnabled = true;
            material.EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply;
            material.Emission = new Color(luminosity, luminosity, luminosity);
            material.EmissionTexture = material.AlbedoTexture;
            if (material.AlbedoTexture is null)
            {
                var c = material.AlbedoColor;
                float keep = diffuse > 0.001f ? 1 / diffuse : 1;
                material.Emission = new Color(c.R * keep * luminosity, c.G * keep * luminosity, c.B * keep * luminosity);
            }
        }
    }

    private static Vector3 Cap(System.Numerics.Vector3 v) => new(Math.Min(v.X, 1), Math.Min(v.Y, 1), Math.Min(v.Z, 1));

    private static Vector3 Linear(Vector3 v) => new(Linear(v.X), Linear(v.Y), Linear(v.Z));

    /// <summary>sRGB to linear, as Godot decodes colours.</summary>
    public static float Linear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    /// <summary>Linear to sRGB.</summary>
    public static float Screen(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1 / 2.4f) - 0.055f;
}
