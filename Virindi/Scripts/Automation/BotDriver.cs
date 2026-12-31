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
    private readonly AcClient.Core.Dat.DatCollection? _dats;
    private string _profileName = "";
    private double _saveIn = 30;
    private AcClient.Core.Automation.VTank.ClientLink? _link;

    // Preparing methods alone misses the generic JSON converters and their reflection metadata.
    // Warm the shared BotProfile options while signing in. These modules never attach to a host,
    // and all real profile reads and changes to the running engine stay on the game thread.
    internal static void PrepareProfiles()
    {
        _ = Task.Run(() =>
        {
            try
            {
                var modules = BotEngine.DiscoverModules().ToArray();
                var defaults = new BotProfile();
                defaults.Set("Macro", new MacroSettings());
                foreach (var module in modules) module.SaveSettings(defaults);
                var profile = BotProfile.FromJson(defaults.ToJson());
                _ = profile.Get<MacroSettings>("Macro");
                foreach (var module in modules) module.LoadSettings(profile);
            }
            catch (Exception) { /* Optional warm-up. Fall back to normal first use. */ }
        });
    }

    public BotDriver(GameClient client, Main main, ISteering? steering, Action<string> notify)
    {
        _client = client;
        _dats = main.Dats;
        Name = "LifeTank";
        Host = new GameClientBotHost(client, steering, notify, main.Post);
        // Spell names, families and levels from the dat, for casting by family (combat, buffs).
        if (main.Dats is { } dats)
        {
            var table = Virindi.Ui.Combat.SpellData.For(dats).Table;
            Host.CombatSpellTable = table?.Spells;
            Host.BuffsSpells = table;
        }
        // A cast refused for components says which spell it was, and what it lacks.
        client.ComponentRefusal = id => Host.BuffsSpellTable.GetValueOrDefault(id) is { } spell
            ? AcClient.Core.World.Combat.SpellNeeds.Refusal(spell.Name, AcClient.Core.World.Combat.SpellNeeds.Missing(spell, Host.ExprComponents,
                client.Inventory.AllCarried(), client.Character.Int(AcClient.Core.World.Combat.SpellNeeds.InfusionOf(spell.School)) is > 0))
            : null;
        Engine = new BotEngine(Host);
        // Travel, then hunt: RynthNav's Go takes the character there; saved routes come from the route files.
        Host.Travel = new RynthNavTravel();
        if (Engine.TryModule<AcClient.Core.Automation.Nav.TravelModule>() is { } travel) travel.SavedRoute = Virindi.Ui.LifeTank.NavRouteFiles.Load;
        Engine.Logged += WriteLog;
    }

    private bool _pathsReady;

    private void InitializePaths()
    {
        // RynthNav's navmesh tiles, for walking round walls: the folder the plugins were given
        // (set as the plugins load, so read once everything is in the tree), else Virindi's own copy.
        string folder = System.Environment.GetEnvironmentVariable("RYNTHNAV_NAVDATA") is { Length: > 0 } nav
            ? nav : ProjectSettings.GlobalizePath("user://rynth/navdata");
        var paths = new AcClient.Core.Automation.Nav.NavMeshPaths(folder);
        Host.NavPaths = paths.Available ? paths : null;
        // Dungeons and buildings: their rooms and doorways, straight from the dat.
        if (_dats is { } dats) Host.CellPaths = new AcClient.Core.Automation.Nav.CellPaths(new AcClient.Core.Dat.Cells.CellLibrary(dats));
        _pathsReady = true;
    }

    private StreamWriter? _logFile;
    private string _logFor = "";

    /// <summary>
    /// The macro's log, as the Log tab shows it, also goes to user://lifetank/logs/&lt;name&gt;-&lt;date&gt;.log,
    /// so what it did (and why it didn't) can be read after the fact.
    /// </summary>
    private void WriteLog(BotLogLine line)
    {
        if (_profileName.Length == 0) return;
        try
        {
            if (_logFile is null || _logFor != _profileName)
            {
                _logFile?.Dispose();
                string dir = ProjectSettings.GlobalizePath("user://lifetank/logs");
                Directory.CreateDirectory(dir);
                string safe = string.Concat(_profileName.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_'));
                _logFile = new StreamWriter(Path.Combine(dir, $"{safe}-{DateTime.Now:yyyy-MM-dd}.log"), append: true) { AutoFlush = true };
                _logFor = _profileName;
            }
            _logFile.WriteLine($"{line.Time.ToLocalTime():HH:mm:ss.f} {line.Level,-7} {line.Module}: {line.Text}");
        }
        catch (IOException) { _logFile = null; }
        catch (UnauthorizedAccessException) { _logFile = null; }
    }

    public GameClientBotHost Host { get; }
    public BotEngine Engine { get; }

    /// <summary>Gives the host the client's own movement once it exists.</summary>
    public void SetSteering(ISteering steering) => Host.Steering = steering;

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("LifeTank");
        // Plugin setup can now span several frames. Processing starts only once the entire world is ready.
        if (!_pathsReady) InitializePaths();
        // Each character has its own profile: load it once the player is known.
        string name = _client.Player?.Name ?? "";
        if (name.Length > 0 && name != _profileName)
        {
            if (_profileName.Length > 0) Save();
            _profileName = name;
            Load();
            // Joined once in the game (never in a preview): "/ub bc" on one client then reaches the others on this PC.
            if (_link is null && Engine.TryModule<AcClient.Core.Automation.VTank.Meta.MetaModule>() is { } meta &&
                !OS.GetCmdlineUserArgs().Any(a => a.StartsWith("--") && a.EndsWith("-preview")))
                meta.Link = _link = new AcClient.Core.Automation.VTank.ClientLink();
        }
        Engine.Tick(DateTime.UtcNow);
        if ((_saveIn -= delta) <= 0) { _saveIn = 30; Save(); }
    }

    public override void _ExitTree()
    {
        _link?.Dispose();
        Engine.Stop();
        Save();
        _logFile?.Dispose();
        _logFile = null;
    }

    private string PathFor(string name) => $"user://lifetank/{string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_'))}.json";

    private void Load()
    {
        string path = PathFor(_profileName);
        string? json = FileAccess.FileExists(path) ? FileAccess.GetFileAsString(path) : null;
        Plugins.ProfileFolders.Ready();
        Engine.Load(BotProfile.FromJson(AcClient.Core.Automation.VTank.ProfileLibrary.Repoint(json)));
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
