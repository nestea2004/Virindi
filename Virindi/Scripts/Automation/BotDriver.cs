using AcClient.Core.Automation;
using AcClient.Core.Session;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Automation;

/// <summary>
/// Runs LifeTank inside Virindi: owns the <see cref="BotEngine"/>, ticks it each frame on the
/// game thread, and keeps the character's profile in user://lifetank/&lt;name&gt;.json.
/// </summary>
public partial class BotDriver : Node
{
    private readonly GameClient _client;
    private string _profileName = "";
    private double _saveIn = 30;

    public BotDriver(GameClient client, Main main, ISteering? steering, Action<string> notify)
    {
        _client = client;
        Name = "LifeTank";
        Host = new GameClientBotHost(client, steering, notify, main.Post);
        // Spell names, families and levels from the dat, for casting by family (combat, buffs).
        if (main.Dats is { } dats)
        {
            var table = Virindi.Ui.Combat.SpellData.For(dats).Table;
            Host.CombatSpellTable = table?.Spells;
            Host.BuffsSpells = table;
        }
        Engine = new BotEngine(Host);
    }

    public GameClientBotHost Host { get; }
    public BotEngine Engine { get; }

    /// <summary>Gives the host the client's own movement once it exists.</summary>
    public void SetSteering(ISteering steering) => Host.Steering = steering;

    public override void _Process(double delta)
    {
        // Each character has its own profile: load it once the player is known.
        string name = _client.Player?.Name ?? "";
        if (name.Length > 0 && name != _profileName)
        {
            if (_profileName.Length > 0) Save();
            _profileName = name;
            Load();
        }
        Engine.Tick(DateTime.UtcNow);
        if ((_saveIn -= delta) <= 0) { _saveIn = 30; Save(); }
    }

    public override void _ExitTree()
    {
        Engine.Stop();
        Save();
    }

    private string PathFor(string name) => $"user://lifetank/{string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_'))}.json";

    private void Load()
    {
        string path = PathFor(_profileName);
        string? json = FileAccess.FileExists(path) ? FileAccess.GetFileAsString(path) : null;
        Engine.Load(BotProfile.FromJson(json));
    }

    /// <summary>Writes the current character's profile now.</summary>
    public void Save()
    {
        if (_profileName.Length == 0) return;
        DirAccess.MakeDirRecursiveAbsolute("user://lifetank");
        using var file = FileAccess.Open(PathFor(_profileName), FileAccess.ModeFlags.Write);
        file?.StoreString(Engine.Save().ToJson());
    }
}
