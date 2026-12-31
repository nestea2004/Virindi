using System.Text.Json;

namespace AcClient.Core.World.Interface;

/// <summary>
/// Where a window was put, on a screen of what size. <see cref="Width"/> and <see cref="Height"/>
/// are 0 for windows that can't be resized.
/// </summary>
public sealed record WindowPlace(float X, float Y, float Width, float Height, float ViewWidth, float ViewHeight)
{
    /// <summary>How much of a window's width stays on the screen, and how much below its top edge.</summary>
    private const float Kept = 80, KeptBelow = 40;

    /// <summary>
    /// Its top left corner on a screen of this size. On another size than it was placed on, a
    /// window keeps its distance from the side it was nearest to; it always stays in reach.
    /// </summary>
    public (float X, float Y) On(float viewWidth, float viewHeight, float width, float height) =>
        (Clamp(Along(X, width, ViewWidth, viewWidth), Kept - width, viewWidth - Kept),
         Clamp(Along(Y, height, ViewHeight, viewHeight), 0, viewHeight - KeptBelow));

    private static float Along(float at, float length, float was, float now)
    {
        if (was <= 0 || was == now) return at;
        float middle = (at + length / 2) / was;
        return middle < 1 / 3f ? at : middle > 2 / 3f ? at + now - was : at + (now - was) / 2;
    }

    private static float Clamp(float value, float least, float most) => MathF.Max(least, MathF.Min(value, most));
}

/// <summary>
/// The window layouts kept on this computer: one for each character, and those saved by name
/// with @saveui. A layout has each window's place by the window's name.
/// </summary>
public sealed class WindowLayouts
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public Dictionary<string, Dictionary<string, WindowPlace>> Characters { get; init; } = new();
    public Dictionary<string, Dictionary<string, WindowPlace>> Named { get; init; } = new();

    public static string CharacterKey(string server, string character) => $"{server}|{character.TrimStart('+')}";

    /// <summary>A character's layout, empty for one that hasn't moved anything yet.</summary>
    public Dictionary<string, WindowPlace> Of(string character)
    {
        if (!Characters.TryGetValue(character, out var places)) Characters[character] = places = new();
        return places;
    }

    /// <summary>Keeps a character's layout under a name (any case); one already there is replaced.</summary>
    public void SaveAs(string name, string character) =>
        Named[Find(name) ?? name.Trim()] = new(Of(character));

    /// <summary>Gives a character the layout saved under a name; false when there is none.</summary>
    public bool LoadInto(string character, string name)
    {
        if (Find(name) is not { } found) return false;
        Characters[character] = new(Named[found]);
        return true;
    }

    private string? Find(string name) => Named.Keys.FirstOrDefault(k => k.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads the file's text; null when it is damaged.</summary>
    public static WindowLayouts? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<WindowLayouts>(json); }
        catch (JsonException) { return null; }
    }
}
