using AcClient.Core.Automation;
using AcClient.Core.Messages;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Session;
using AcClient.Core.World;
using Godot;
using RynthCore.Engine;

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
    private readonly RynthGame _game;
    private RynthPlugins _plugins;
    private static Virindi.Ui.Inventory.ItemIcons? _itemIcons; // one set for the program: the panels keep the pictures
    private static Virindi.Ui.Combat.SpellData? _spellIcons;
    private RynthUiLayer? _ui;
    private int _commanding;
    private readonly System.Collections.Concurrent.ConcurrentQueue<uint> _changed = new();
    private volatile bool _inventoryChanged;
    private bool _writing;

    /// <param name="host">LifeTank's way into the game, which the plugins share.</param>
    public PluginDriver(GameClient client, Main main, GameClientBotHost host)
    {
        _client = client;
        _main = main;
        Name = "Plugins";
        _game = new RynthGame(host)
        {
            Write = (text, type) => Show(new ChatLine(type, "", text)),
            Command = Run,
            Log = text => GD.Print("[Plugins] " + text),
            Post = action => _main.Post(this, action),
            Account = () => _client.Account,
            Windows = new PluginWindows(),
        };
        _plugins = new RynthPlugins(_game);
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

    /// <summary>The panels stay back while this says so (the game menu, a portal).</summary>
    public Func<bool>? UiBlocked { get; set; }
    /// <summary>The panels' settings folder, when it isn't the player's own (the previews).</summary>
    public string? UiFolder { get; init; }
    /// <summary>A panel is being typed in: the game's keys are not for the game.</summary>
    public bool Typing => _ui?.Typing == true;
    /// <summary>RynthChat's panel is open and set to stand in for Virindi's chat window.</summary>
    public bool ReplacesChat => _ui is { PutAway: false } && RynthUi.ReplacesChat;

    // A line from a plugin or panel, run as if typed: another plugin's commands work in it too.
    private void Run(string text)
    {
        if (_commanding > 3) return; // a plugin answering a command with the same command
        _commanding++;
        try { if (!Takes(text)) Command?.Invoke(text); }
        finally { _commanding--; }
    }

    private sealed unsafe class PluginWindows : IRynthWindows
    {
        public int Submit(string plugin, byte* data, int length) => RynthUi.Submit(plugin, data, length);
        public int Events(string plugin, byte* buffer, int capacity, int* remaining) => RynthUi.Events(plugin, buffer, capacity, remaining);
        public int Info(void* info) => RynthUi.Info(info);
    }

    private IntPtr Icon(UiIcon kind, uint id)
    {
        if (_main.Dats is not { } dats) return 0;
        var items = _itemIcons ??= new(dats);
        var spells = _spellIcons ??= Virindi.Ui.Combat.SpellData.For(dats);
        return RynthUiLayer.Picture(kind switch
        {
            UiIcon.Object => _client.Objects.TryGetValue(id, out var o) ? items.For(o) : null,
            UiIcon.Spell => _game.Host.BuffsSpellTable.TryGetValue(id, out var spell) ? spells.IconTexture(spell.IconId) : null,
            _ => spells.IconTexture(id < 0x06000000 ? id + 0x06000000 : id),
        });
    }

    private void OpenUi()
    {
        if (!_plugins.Any) return; // no plugins: no bar
        RynthUi.Export = (name, export) => _plugins.All.FirstOrDefault(p => p.Running && p.Name.Contains(name, StringComparison.OrdinalIgnoreCase))?.Export(export) ?? IntPtr.Zero;
        RynthUi.Plugins = () => _plugins.All.Select(p => new UiPlugin($"{p.Name} {p.Version}".Trim(), p.Running ? "OK" : p.Problem!, !p.Running));
        RynthUi.Selected = () => _game.Host.MagSelected is { } id && _client.Objects.TryGetValue(id, out var o) ? new UiSelection(id, o.Name, (uint)o.Type) : default;
        RynthUi.PlayerId = () => _client.PlayerGuid ?? 0;
        RynthUi.Icon = Icon;
        RynthUi.Command = Run;
        RynthUi.Write = text => Show(new ChatLine(ChatMessageType.System, "", text));
        RynthUi.PluginFolder = Path.GetFullPath(Folder);
        if (_ui is not null) { RynthUi.Buttons(); return; }
        _ui = UiFolder is null ? new RynthUiLayer { Blocked = () => UiBlocked?.Invoke() == true }
            : new RynthUiLayer { Folder = UiFolder, Blocked = () => UiBlocked?.Invoke() == true };
        GetTree().Root.AddChild(_ui);
    }

    private void Reload()
    {
        RynthUi.PluginsGone();
        _plugins.Dispose();
        _plugins = new RynthPlugins(_game);
        _plugins.LoadFolder(Folder);
        OpenUi();
        Show(new ChatLine(ChatMessageType.System, "", $"Plugins loaded again: {string.Join(", ", Describe())}"));
    }

    public override void _Ready()
    {
        // Plugins built for Virindi keep their files here, apart from the ones they keep for RynthCore.
        System.Environment.SetEnvironmentVariable("RYNTHCORE_DATA_DIR", Path.Combine(UiFolder ?? ProjectSettings.GlobalizePath("user://rynth"), "plugins"));
        _plugins.LoadFolder(Folder);
        Callable.From(OpenUi).CallDeferred(); // the root is still adding this screen
        _client.ObjectStateChanged += OnObjectState;
        _client.InventoryChanged += OnInventory;
        _client.CombatNotice += OnCombat;
    }

    public override void _ExitTree()
    {
        _client.ObjectStateChanged -= OnObjectState;
        _client.InventoryChanged -= OnInventory;
        _client.CombatNotice -= OnCombat;
        RynthUi.PluginsGone();
        _ui?.QueueFree();
        _ui = null;
        _plugins.Dispose();
    }

    // Network thread: noted here, passed on from _Process.
    private void OnObjectState(WorldObject o) { if (_plugins.Any) _changed.Enqueue(o.Guid); }
    private void OnInventory() => _inventoryChanged = true;
    private void OnCombat(AcClient.Core.World.Combat.CombatNotice notice)
    {
        if (notice.Kind == AcClient.Core.World.Combat.CombatNoticeKind.YouKilled) _main.Post(this, () => _plugins.Killed(notice.Name));
    }

    public override void _Process(double delta)
    {
        while (_changed.TryDequeue(out uint id)) _plugins.ObjectChanged(id);
        if (_inventoryChanged) { _inventoryChanged = false; _plugins.InventoryChanged(); }
        _plugins.Tick();
        if (_ui is null) return;
        RynthUi.Character = _game.Host.Player?.Name ?? "";
        RynthUi.Step();
        if (RynthUi.Reload) { RynthUi.Reload = false; Reload(); }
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
        if (text.Trim().Equals("/rynth", StringComparison.OrdinalIgnoreCase))
        {
            if (_ui is null) Show(new ChatLine(ChatMessageType.System, "", "The RynthCore bar comes with a plugin, and none is running. /plugins lists them."));
            else _ui.PutAway = !_ui.PutAway;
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

    /// <summary>
    /// "--rynth-preview --plugins folder --shot file.png": the bar and panels over a plain backdrop, with no
    /// game. Presses and types as a player would, says what came of it, and quits.
    /// </summary>
    public static async void Preview(Main main, string shot)
    {
        var layer = new CanvasLayer { Layer = -1 };
        var back = new ColorRect { Color = new Color(0.16f, 0.24f, 0.2f) };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(back);
        main.AddChild(layer);
        var client = new GameClient();
        string folder = Path.Combine(Path.GetTempPath(), "virindi-rynth-preview");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        // "--plugin-files <folder>": files for the plugins to find (a saved inventory).
        string[] args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--plugin-files") is >= 0 and var at && at + 1 < args.Length)
            foreach (string file in Directory.GetFiles(args[at + 1], "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(folder, "plugins", Path.GetRelativePath(args[at + 1], file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        var driver = new PluginDriver(client, main, new GameClientBotHost(client, post: main.Post))
        {
            UiFolder = folder,
            Display = line => GD.Print("chat: " + line.Text),
            Command = text => GD.Print("sent: " + text),
        };
        main.AddChild(driver);
        async Task Frames(int n) { for (int i = 0; i < n; i++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Click(Vector2 at)
        {
            main.GetViewport().PushInput(new InputEventMouseMotion { Position = at });
            await Frames(3);
            main.GetViewport().PushInput(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left, Pressed = true });
            await Frames(3);
            main.GetViewport().PushInput(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left });
            await Frames(3);
        }
        async Task Press(Key key, long unicode = 0)
        {
            main.GetViewport().PushInput(new InputEventKey { Keycode = key, Unicode = unicode, Pressed = true });
            await Frames(2);
            main.GetViewport().PushInput(new InputEventKey { Keycode = key, Unicode = unicode });
            await Frames(1);
        }
        for (int i = 0; i < 600 && _ready(driver) is false; i++) await Frames(1);
        static bool _ready(PluginDriver d) => d._ui is not null && RynthUi.Messages.Any(m => m.Contains("fonts baked"));
        await Frames(10);
        if (args.Contains("--plugin-files"))
        {
            driver.Takes("/ginv");
            await Frames(120);
            GD.Print($"inventory window: {(RynthUi.IsOpen("script:RynthInventory/Main") ? "open" : "closed")}");
            void Snap(string name) => main.GetViewport().GetTexture().GetImage().SavePng(Path.ChangeExtension(shot, null) + name + ".png");
            Snap("");
            float f = main.GetTree().Root.ContentScaleFactor;
            if (Array.IndexOf(args, "--click") is >= 0 and var c && c + 1 < args.Length)
                foreach (string spot in args[c + 1].Split(';'))
                {
                    if (spot.StartsWith('=')) foreach (char letter in spot[1..]) await Press(Key.None, letter);
                    else { float[] xy = spot.Split(',').Select(float.Parse).ToArray(); await Click(new Vector2(xy[0], xy[1]) / f); }
                    await Frames(20);
                }
            await Frames(60);
            Snap("-after");
            GD.Print($"typing: {driver.Typing}");
            driver._ui!.Spent = 0;
            await Frames(200);
            GD.Print($"work a frame: {driver._ui.Spent / 200 * 1e6:0} us");
            foreach (string line in RynthUi.Messages) GD.Print("ui: " + line);
            driver.QueueFree();
            await Frames(3);
            main.GetTree().Quit();
            return;
        }
        (ChatMessageType Type, string Who, string Text)[] said =
        [
            (ChatMessageType.System, "", "Welcome to Asheron's Call!"), (ChatMessageType.Speech, "Tester", "Anyone for the Olthoi?"),
            (ChatMessageType.Tell, "Helper", "Meet me at 42.1N, 33.6E"), (ChatMessageType.CombatSelf, "", "You slash Drudge Prowler for 41 points of slashing damage!"),
            (ChatMessageType.Magic, "", "You cast Strength Self VI on yourself"),
        ];
        foreach (var (type, who, text) in said) driver.Hides(new ChatLine(type, who, text));
        bool was = RynthUi.IsOpen("Chat");
        await Click(new Vector2(50 + 4 + 16 + 12 + 3 + 10, 5 + 3 + 10)); // the bar's first button
        await Frames(30);
        GD.Print($"chat button: {(was ? "open" : "closed")} -> {(RynthUi.IsOpen("Chat") ? "open" : "closed")}");
        RynthUi.BeginChat();
        foreach (char c in "hello there") await Press(Key.None, c);
        GD.Print($"typing: {driver.Typing}");
        await Frames(5);
        void Shot(string name) => main.GetViewport().GetTexture().GetImage().SavePng(Path.ChangeExtension(shot, null) + name + ".png");
        Shot("");
        GD.Print($"work a frame, chat panel open: {await Cost():0} us");
        async Task<double> Cost()
        {
            driver._ui!.Spent = 0;
            await Frames(200);
            return driver._ui.Spent / 200 * 1e6;
        }
        await Press(Key.Enter);
        await Frames(5);
        GD.Print($"typing after Enter: {driver.Typing}");
        // Drag the chat panel by its header, then open the rest at a bigger interface scale.
        Vector2 from = new(250, 112), to = new(850, 412);
        main.GetViewport().PushInput(new InputEventMouseMotion { Position = from });
        await Frames(3);
        main.GetViewport().PushInput(new InputEventMouseButton { Position = from, ButtonIndex = MouseButton.Left, Pressed = true });
        for (int i = 1; i <= 10; i++) { await Frames(2); main.GetViewport().PushInput(new InputEventMouseMotion { Position = from.Lerp(to, i / 10f), ButtonMask = MouseButtonMask.Left }); }
        await Frames(2);
        main.GetViewport().PushInput(new InputEventMouseButton { Position = to, ButtonIndex = MouseButton.Left });
        foreach (string panel in new[] { "Status", "Tracker" }) if (!RynthUi.IsOpen(panel)) RynthUi.Toggle(panel);
        await Frames(30);
        Shot("-dragged");
        GD.Print($"work a frame, three panels open: {await Cost():0} us");
        main.GetTree().Root.ContentScaleFactor = 1.5f;
        await Frames(90);
        Shot("-scaled");
        main.GetTree().Root.ContentScaleFactor = 1f;
        await Frames(60);
        driver.Reload();
        await Frames(30);
        GD.Print($"after reload: {string.Join(", ", driver.Describe())}");
        foreach (string line in RynthUi.Messages) GD.Print("ui: " + line);
        driver.QueueFree();
        await Frames(3);
        main.GetTree().Quit();
    }
}
