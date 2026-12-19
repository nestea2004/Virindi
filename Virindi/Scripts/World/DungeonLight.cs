using AcClient.Core.Dat.Models;
using Godot;

namespace Virindi.World;

/// <summary>
/// Light below ground, where neither sun nor sky reaches: a dim light everywhere, the torches,
/// lamps and crystals' own lights (from their Setups), and a faint one that goes with the player.
/// </summary>
public static class DungeonLight
{
    /// <summary>The light in every corner, as a share of full brightness on screen.</summary>
    public const float Ambient = 0.48f;
    /// <summary>The light that goes with the player: its strength, and its reach in metres.</summary>
    public const float CarriedEnergy = 0.75f, CarriedRange = 13f;
    /// <summary>A Setup's falloff is where its light has all but gone; drawn a little past it, so it fades out instead of stopping.</summary>
    private const float Reach = 1.4f;
    private const float TorchEnergy = 1.9f;

    /// <summary>A Setup's light as a Godot one, at its place on the model. The dats give every light the same strength; colour and falloff tell them apart.</summary>
    public static OmniLight3D Make(SetupLight light) => new()
    {
        Name = "Light",
        Position = new Vector3(light.Origin.X, light.Origin.Z, -light.Origin.Y),
        LightColor = new Color(light.Colour.X, light.Colour.Y, light.Colour.Z),
        LightEnergy = TorchEnergy,
        LightSpecular = 0,
        OmniRange = Math.Clamp(light.Falloff, 1f, 20f) * Reach,
        OmniAttenuation = 0.8f,
        // Large dungeons hold over a thousand: the far ones fade out.
        DistanceFadeEnabled = true,
        DistanceFadeBegin = 45f,
        DistanceFadeLength = 15f,
    };
}
