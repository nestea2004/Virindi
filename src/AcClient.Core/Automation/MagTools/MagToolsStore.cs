using System.Text.Json;
using System.Text.Json.Serialization;

namespace AcClient.Core.Automation.MagTools;

/// <summary>
/// The trackers' files: JSON under <see cref="IBotHost.MagToolsDataFolder"/>, one per character
/// or per server. A file that can't be read is treated as empty; nothing here throws.
/// </summary>
public static class MagToolsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>A name safe to use as a file name ("Aerin", "My Server").</summary>
    public static string SafeName(string name)
    {
        string safe = string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
        return safe.Length == 0 ? "unknown" : safe;
    }

    /// <summary>The path of <paramref name="file"/> in <paramref name="area"/> (a sub-folder), or null without a data folder.</summary>
    public static string? PathOf(IBotHost host, string area, string file) =>
        host.MagToolsDataFolder is { Length: > 0 } root ? Path.Combine(root, area, file) : null;

    public static T? Load<T>(string? path) where T : class
    {
        if (path is null || !File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json); }
        catch (Exception) { return null; }
    }

    public static bool Save<T>(string? path, T value)
    {
        if (path is null) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception) { return false; }
    }
}
