using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Character;

/// <summary>
/// The skill table, experience table and skill icons from the dats, loaded once per portal dat
/// and shared by every character window. Main thread only.
/// </summary>
public sealed class CharacterData
{
    private static CharacterData? _shared;

    private readonly TextureLibrary _library;
    private readonly Dictionary<uint, Texture2D?> _icons = new();

    private CharacterData(DatCollection dats)
    {
        Dats = dats;
        _library = new TextureLibrary(dats.Portal, dats.HighRes);
        try { Rules = CharacterRules.Load(dats.Portal); }
        catch (Exception ex) { GD.PushWarning($"Skill/experience tables unreadable: {ex.Message}"); }
    }

    public DatCollection Dats { get; }

    /// <summary>Null when the dat has no readable skill or experience table.</summary>
    public CharacterRules? Rules { get; }

    public static CharacterData For(DatCollection dats)
    {
        if (_shared?.Dats != dats) _shared = new CharacterData(dats);
        return _shared;
    }

    public Texture2D? SkillIcon(uint skillId) => Rules?.Skill(skillId) is { } info ? Icon(info.IconId) : null;

    public Texture2D? Icon(uint iconId)
    {
        if (iconId == 0) return null;
        if (_icons.TryGetValue(iconId, out var cached)) return cached;
        Texture2D? texture = null;
        if (_library.GetTexture(iconId) is { } rgba)
            texture = ImageTexture.CreateFromImage(Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, IconCompositor.BlackOutline(rgba).Pixels));
        return _icons[iconId] = texture;
    }
}

/// <summary>What the window's buttons do; normally the matching <see cref="AcClient.Core.Session.GameClient"/> calls.</summary>
public sealed record CharacterCommands(
    Action<AttributeId, uint> RaiseAttribute,
    Action<VitalId, uint> RaiseVital,
    Action<uint, uint> RaiseSkill,
    Action<uint, int> TrainSkill)
{
    public static CharacterCommands For(AcClient.Core.Session.GameClient client) =>
        new(client.RaiseAttribute, client.RaiseVital, client.RaiseSkill, client.TrainSkill);

    /// <summary>Buttons that only print what they would send (previews).</summary>
    public static CharacterCommands Logging { get; } = new(
        (a, xp) => GD.Print($"RaiseAttribute {a} {xp}"),
        (v, xp) => GD.Print($"RaiseVital {v} {xp}"),
        (s, xp) => GD.Print($"RaiseSkill {s} {xp}"),
        (s, c) => GD.Print($"TrainSkill {s} {c}"));
}
