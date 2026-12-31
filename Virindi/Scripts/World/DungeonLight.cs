using AcClient.Core.Dat.Models;
using Godot;

namespace Virindi.World;

/// <summary>
/// Light below ground, where neither sun nor sky reaches: a dim light everywhere, the torches,
/// lamps and crystals' own lights (from their Setups), and a faint one that goes with the player.
/// </summary>
public static class DungeonLight
{
    private const string TownLamps = "town_lamps";
    /// <summary>Render layers, on top of the usual first one: rooms and what stands in them; creatures and items.</summary>
    public const uint RoomLayer = 1 << 10, FigureLayer = 1 << 11;
    /// <summary>Indoors by day a lamp still shows, at this share of its strength.</summary>
    private const float IndoorsByDay = 0.4f;
    /// <summary>How dark it is outside: 0 by day, 1 at night.</summary>
    private static float _night = 1;

    /// <summary>A lamp under the sky, or in a room with a view of it: full at night, fading out as the day comes.</summary>
    public static OmniLight3D MakeTown(SetupLight light, bool indoors)
    {
        var lamp = Make(light);
        lamp.SetMeta("least", indoors ? IndoorsByDay : 0f);
        // A house's lamps light its rooms and who is in them, not the roof and the grass behind the wall.
        if (indoors) lamp.LightCullMask = RoomLayer | FigureLayer;
        else { lamp.OmniRange *= 1.5f; lamp.SetMeta("strength", 1.7f); }
        lamp.AddToGroup(TownLamps);
        lamp.TreeEntered += () => Dim(lamp);
        return lamp;
    }

    private static void Dim(OmniLight3D lamp)
    {
        float share = Math.Max(_night, lamp.GetMeta("least").AsSingle());
        lamp.LightEnergy = TorchEnergy * share * lamp.GetMeta("strength", 1f).AsSingle();
        lamp.Visible = share > 0.02f;
    }

    /// <summary>Sets how dark it is outside, and the lamps with it.</summary>
    public static void SetNight(SceneTree tree, float night)
    {
        if (Math.Abs(night - _night) < 0.02f && (night is > 0 and < 1 || night == _night)) return;
        _night = night;
        foreach (var node in tree.GetNodesInGroup(TownLamps)) if (node is OmniLight3D lamp) Dim(lamp);
    }

    /// <summary>The light in every corner, as a share of full brightness on screen.</summary>
    public const float Ambient = 0.32f;
    /// <summary>
    /// The light that goes with the player: its strength, its reach, and how high over the feet it hangs (m):
    /// high enough for a shadow to fall by whoever casts it, lower under a low ceiling.
    /// </summary>
    public const float CarriedEnergy = 2.4f, CarriedRange = 15f, CarriedHeight = 3.6f, CarriedLowest = 2.2f, CarriedClear = 0.35f;

    /// <summary>The least ambient light a plugin asks for, 0x00RRGGBB (0: none; RynthVision's Dungeon Light).</summary>
    public static uint Floor;
    /// <summary>The ambient light the world asked for and the one drawn last frame, 0xAARRGGBB.</summary>
    public static uint Asked, Drawn;

    /// <summary>The ambient colour and energy with <see cref="Floor"/> under them; notes what was asked and drawn.</summary>
    public static (Color Colour, float Energy) WithFloor(Color colour, float energy)
    {
        var asked = new Color(colour.R * energy, colour.G * energy, colour.B * energy);
        Asked = Argb(asked);
        if (Floor == 0) { Drawn = Asked; return (colour, energy); }
        var floor = new Color(((Floor >> 16) & 0xFF) / 255f, ((Floor >> 8) & 0xFF) / 255f, (Floor & 0xFF) / 255f);
        var drawn = new Color(Math.Max(asked.R, floor.R), Math.Max(asked.G, floor.G), Math.Max(asked.B, floor.B));
        Drawn = Argb(drawn);
        return (drawn, 1f);
    }

    private static uint Argb(Color c) => 0xFF000000u | (Byte(c.R) << 16) | (Byte(c.G) << 8) | Byte(c.B);
    private static uint Byte(float v) => (uint)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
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
