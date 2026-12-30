using AcClient.Core.Automation;
using AcClient.Core.Automation.Options;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// Named LifeTank profiles (LifeTank's profile save-as/load): the whole macro's settings in
/// Documents\Virindi\LifeTank\Profiles\&lt;name&gt;.json. Also reads other characters' own profiles
/// (user://lifetank/&lt;character&gt;.json, kept by the <see cref="Automation.BotDriver"/>) so settings
/// can be copied from one character to another.
/// </summary>
public sealed class ProfileStore : IProfileStore
{
    public static string Folder => AcClient.Core.Automation.VTank.ProfileLibrary.Profiles;
    private const string CharacterFolder = "user://lifetank";
    private readonly Automation.BotDriver _driver;

    public ProfileStore(Automation.BotDriver driver) => _driver = driver;

    public static string Clean(string name) => string.Concat(name.Trim().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();

    public IReadOnlyList<string> List() => Names(Folder);

    /// <summary>The characters with a profile of their own.</summary>
    public IReadOnlyList<string> Characters() => Names(CharacterFolder);

    public bool Save(string name)
    {
        name = Clean(name);
        if (name == "") return false;
        DirAccess.MakeDirRecursiveAbsolute(Folder);
        using var file = FileAccess.Open($"{Folder}/{name}.json", FileAccess.ModeFlags.Write);
        if (file is null) return false;
        file.StoreString(_driver.Engine.Save().ToJson());
        _driver.Engine.Log("Profile", $"Saved profile \"{name}\"", BotLogLevel.Action);
        return true;
    }

    public bool Load(string name) => LoadFrom($"{Folder}/{Clean(name)}.json", $"profile \"{Clean(name)}\"");

    /// <summary>Copies another character's settings onto this one.</summary>
    public bool LoadCharacter(string character) => LoadFrom($"{CharacterFolder}/{Clean(character)}.json", character + "'s settings");

    public bool Delete(string name)
    {
        string path = $"{Folder}/{Clean(name)}.json";
        if (Clean(name) == "" || !FileAccess.FileExists(path)) return false;
        return DirAccess.RemoveAbsolute(path) == Error.Ok;
    }

    private bool LoadFrom(string path, string what)
    {
        if (!FileAccess.FileExists(path)) return false;
        var engine = _driver.Engine;
        bool wasRunning = engine.Running;
        if (wasRunning) engine.Stop();
        engine.Load(BotProfile.FromJson(AcClient.Core.Automation.VTank.ProfileLibrary.Repoint(FileAccess.GetFileAsString(path))));
        _driver.Save();
        engine.Log("Profile", "Loaded " + what, BotLogLevel.Action);
        return true;
    }

    private static List<string> Names(string folder)
    {
        using var dir = DirAccess.Open(folder);
        if (dir is null) return new();
        return dir.GetFiles().Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .Select(f => f[..^5]).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
