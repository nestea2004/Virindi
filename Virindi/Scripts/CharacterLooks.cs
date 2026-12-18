using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using Godot;

namespace Virindi;

/// <summary>How a character looked the last time they were in the world: enough to draw them.</summary>
public sealed record CharacterLook(uint SetupId, uint MotionTableId, float Scale, ObjDesc Appearance, int Heritage);

/// <summary>What the character select cards show besides the name, as of the last time the character played.</summary>
public sealed record CharacterDetails(int Level, string? Place, DateTimeOffset? LastPlayed);

/// <summary>
/// Remembers each character's appearance between runs. The server's character list carries only
/// names, so the login and character select screens use what was seen in the world last time.
/// </summary>
public sealed class CharacterLooks
{
    private const string FilePath = "user://characters.cfg";
    private readonly ConfigFile _file = new();

    public CharacterLooks() => _file.Load(FilePath);

    /// <summary>The character this account played last, if any.</summary>
    public string? LastPlayed(string account) =>
        _file.HasSectionKey("last", Key(account)) ? (string)_file.GetValue("last", Key(account)) : null;

    public CharacterLook? Get(string account, string character)
    {
        string section = Section(account, character);
        if (!_file.HasSection(section)) return null;
        try
        {
            var bytes = Convert.FromBase64String((string)_file.GetValue(section, "appearance", ""));
            var reader = new PacketReader(bytes);
            return new CharacterLook(
                (uint)(long)_file.GetValue(section, "setup", 0L),
                (uint)(long)_file.GetValue(section, "motion_table", 0L),
                (float)_file.GetValue(section, "scale", 1f),
                bytes.Length > 0 ? ObjDesc.Read(ref reader) : ObjDesc.Empty,
                (int)_file.GetValue(section, "heritage", 0));
        }
        catch (Exception)
        {
            return null; // a damaged entry: draw the default figure instead
        }
    }

    /// <summary>Records how <paramref name="player"/> looks right now and marks them last played.</summary>
    public void Remember(string account, WorldObject player, int heritage)
    {
        if (player.SetupId == 0 || string.IsNullOrEmpty(player.Name)) return;
        var writer = new PacketWriter();
        player.Appearance.Write(writer);

        string section = Section(account, player.Name);
        _file.SetValue(section, "setup", (long)player.SetupId);
        _file.SetValue(section, "motion_table", (long)player.MotionTableId);
        _file.SetValue(section, "scale", player.Scale > 0 ? player.Scale : 1f);
        _file.SetValue(section, "appearance", Convert.ToBase64String(writer.ToArray()));
        if (heritage != 0) _file.SetValue(section, "heritage", heritage);
        _file.SetValue("last", Key(account), player.Name);
        _file.Save(FilePath);
    }

    /// <summary>Records the character's level and whereabouts, and that they are being played now.</summary>
    public void RememberDetails(string account, string character, int level, string? place)
    {
        if (string.IsNullOrEmpty(character)) return;
        string section = Section(account, character);
        if (level > 0) _file.SetValue(section, "level", level);
        if (!string.IsNullOrEmpty(place)) _file.SetValue(section, "place", place);
        _file.SetValue(section, "last_played", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _file.Save(FilePath);
    }

    /// <summary>The character's remembered level, place and last play time; null when never seen.</summary>
    public CharacterDetails? Details(string account, string character)
    {
        string section = Section(account, character);
        if (!_file.HasSection(section)) return null;
        long last = (long)_file.GetValue(section, "last_played", 0L);
        string place = (string)_file.GetValue(section, "place", "");
        return new CharacterDetails(
            (int)_file.GetValue(section, "level", 0),
            place == "" ? null : place,
            last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last) : null);
    }

    private static string Key(string account) => account.ToLowerInvariant();
    private static string Section(string account, string character) => $"{Key(account)}/{character}";
}
