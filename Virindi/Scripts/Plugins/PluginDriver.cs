using AcClient.Core.Automation;
using AcClient.Core.Messages;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Session;
using AcClient.Core.World;
using Godot;

namespace Virindi.Plugins;

/// <summary>
/// Runs the RynthSuite plugins found in the "plugins" folder beside Virindi.exe (each in a folder of its
/// own). Nothing is loaded from anywhere else, and with no such folder this does nothing. "/plugins" in
/// chat lists them.
/// </summary>
public partial class PluginDriver : Node
{
    private readonly GameClient _client;
    private readonly Main _main;
    private readonly RynthPlugins _plugins;
    private readonly System.Collections.Concurrent.ConcurrentQueue<uint> _changed = new();
    private volatile bool _inventoryChanged;
    private bool _writing;

    /// <param name="host">LifeTank's way into the game, which the plugins share.</param>
    public PluginDriver(GameClient client, Main main, GameClientBotHost host)
    {
        _client = client;
        _main = main;
        Name = "Plugins";
        _plugins = new RynthPlugins(new RynthGame(host)
        {
            Write = (text, type) => Show(new ChatLine(type, "", text)),
            Command = text => Command?.Invoke(text),
            Log = text => GD.Print("[Plugins] " + text),
            Post = action => _main.Post(this, action),
            Account = () => _client.Account,
        });
    }

    /// <summary>Shows a line in the chat window.</summary>
    public Action<ChatLine>? Display { get; set; }
    /// <summary>Runs a line as if typed.</summary>
    public Action<string>? Command { get; set; }

    public static string Folder
    {
        get
        {
            string[] args = OS.GetCmdlineUserArgs();
            int at = Array.IndexOf(args, "--plugins");
            if (at >= 0 && at + 1 < args.Length) return args[at + 1];
            return OS.HasFeature("editor")
                ? Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "build", "plugins")
                : Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "plugins");
        }
    }

    public IReadOnlyList<RynthPlugin> All => _plugins.All;

    public override void _Ready()
    {
        _plugins.LoadFolder(Folder);
        _client.ObjectStateChanged += OnObjectState;
        _client.InventoryChanged += OnInventory;
    }

    public override void _ExitTree()
    {
        _client.ObjectStateChanged -= OnObjectState;
        _client.InventoryChanged -= OnInventory;
        _plugins.Dispose();
    }

    // Network thread: noted here, passed on from _Process.
    private void OnObjectState(WorldObject o) { if (_plugins.Any) _changed.Enqueue(o.Guid); }
    private void OnInventory() => _inventoryChanged = true;

    public override void _Process(double delta)
    {
        while (_changed.TryDequeue(out uint id)) _plugins.ObjectChanged(id);
        if (_inventoryChanged) { _inventoryChanged = false; _plugins.InventoryChanged(); }
        _plugins.Tick();
    }

    private void Show(ChatLine line)
    {
        _writing = true;
        try { Display?.Invoke(line); }
        finally { _writing = false; }
    }

    /// <summary>A line about to be shown. True: a plugin asks for it to be left out.</summary>
    public bool Hides(ChatLine line) => !_writing && _plugins.Any && _plugins.ChatShown(RynthPlugins.Wording(line), line.Type);

    /// <summary>A line the player typed. True: it was "/plugins", or a plugin's own command.</summary>
    public bool Takes(string text)
    {
        if (text.Trim().Equals("/plugins", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string line in Describe()) Show(new ChatLine(ChatMessageType.System, "", line));
            return true;
        }
        return _plugins.Any && _plugins.ChatTyped(text);
    }

    public IEnumerable<string> Describe()
    {
        if (_plugins.All.Count == 0) yield return "No plugins. They go in folders of their own in: " + Path.GetFullPath(Folder);
        foreach (var p in _plugins.All)
            yield return p.Running ? $"{p.Name} {p.Version}: running" : $"{p.Name}: not loaded, because {p.Problem}.";
    }

    /// <summary>"--plugins-check": loads the plugins with no game, prints how each did, and quits.</summary>
    public static async void Check(Main main)
    {
        var client = new GameClient();
        var driver = new PluginDriver(client, main, new GameClientBotHost(client, post: main.Post)) { Display = line => GD.Print("chat: " + line.Text) };
        main.AddChild(driver);
        for (int i = 0; i < 10; i++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
        driver.Hides(new ChatLine(ChatMessageType.Speech, "Tester", "hello"));
        driver.Takes("/plugins");
        driver.QueueFree();
        for (int i = 0; i < 3; i++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print("plugins unloaded");
        main.GetTree().Quit();
    }
}
