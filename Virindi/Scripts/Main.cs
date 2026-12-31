using System.Linq;
using System.Collections.Concurrent;
using AcClient.Core;
using AcClient.Core.Dat;
using AcClient.Core.Session;
using Godot;
using Virindi.Ui;
using Virindi.World;

namespace Virindi;

/// <summary>
/// The application root. Owns the network client and the dat files, and swaps between the
/// login, character select and world screens. Network events arrive on a background thread
/// and are queued here to run on Godot's main thread.
/// </summary>
public partial class Main : Node
{
    private readonly ConcurrentQueue<Action> _mainThread = new();
    private Node? _screen;

    public GameClient? Client { get; private set; }
    public DatCollection? Dats { get; private set; }
    public ModelCache? Models { get; private set; }
    public TextureCache? Textures { get; private set; }
    public CellBuilder? Cells { get; private set; }

    /// <summary>The ground texture array, built on first use (it takes a moment).</summary>
    public Texture2DArray? GroundTextures => _ground ??= Textures?.TerrainArray();
    private Texture2DArray? _ground;
    public Settings Settings { get; } = Settings.Load();
    public CharacterLooks Looks { get; } = new();

    public override void _Ready()
    {
        GetWindow().Title = "Virindi";
        Keybinds.Initialize();
        GameSettings.Current.ApplyAll();
        AddChild(new GlobalHotkeys());
        AddChild(new Virindi.Audio.UiSounds(() => Dats?.Portal));
        // While the player signs in: what the first second in the world runs.
        AcClient.Core.WarmUp.Enabled = true;
        Virindi.Automation.BotDriver.PrepareProfiles();
        AcClient.Core.WarmUp.Compile([typeof(AcClient.Core.WarmUp).Assembly, typeof(Main).Assembly, typeof(RynthCore.Engine.RynthUi).Assembly]);
        Virindi.Plugins.PluginDriver.Prepare();

        // Development aids (after "--" on the Godot command line), no login needed:
        // "--model 02000001" shows a model, "--landscape A9B4" the terrain around a landblock,
        // "--dungeon 0002" a dungeon's cells.
        var args = OS.GetCmdlineUserArgs();
        // Dev views are rendered offline (often with --write-movie): never take keyboard focus from
        // a game window the user is typing in.
        if (args.Any(a => a is "--map-preview" or "--music-check" or "--login-check" or "--room-check" or "--collision" or "--dungeon" or "--landscape" or "--model" or "--combat-preview" or "--portal-preview" or "--servers-preview" or "--login-preview" or "--effects" or "--options-preview" or "--inspect-preview" or "--inventory-preview" or "--character-preview" or "--hud-preview" or "--frames-preview" or "--social-preview" or "--chargen-preview" or "--quests-preview" or "--charselect-preview" or "--lifetank-preview" or "--magtools-preview" or "--housing-preview" or "--barber-preview" or "--plugins-check" or "--rynth-preview"))
        {
            DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.NoFocus, true);
            Virindi.Plugins.ProfileFolders.Start(offline: true);
        }
        else Virindi.Plugins.ProfileFolders.Start(offline: false);
        int login = Array.IndexOf(args, "--login-check"); // e.g. "--login-check 01300113"
        if (login >= 0)
        {
            OpenDats();
            Client = LoginCheck.Client(this, args.Skip(login + 1).ToArray());
            AddChild(new LoginCheck());
            return;
        }
        if (args.Contains("--music-check"))
        {
            AddChild(new Virindi.Audio.MusicCheck());
            return;
        }
        int effects = Array.IndexOf(args, "--effects");
        if (effects >= 0 && effects + 1 < args.Length)
        {
            OpenDats();
            Swap(new Virindi.Effects.EffectsPreview(this, Convert.ToUInt32(args[effects + 1], 16)));
            return;
        }
        int model = Array.IndexOf(args, "--model");
        if (model >= 0 && model + 1 < args.Length)
        {
            OpenDats();
            Swap(new ModelViewer(this, Convert.ToUInt32(args[model + 1], 16)));
            return;
        }
        int landscape = Array.IndexOf(args, "--landscape"); // e.g. "--landscape A9B4"
        if (landscape >= 0 && landscape + 1 < args.Length)
        {
            OpenDats();
            int block = Convert.ToInt32(args[landscape + 1], 16);
            Swap(new LandscapeViewer(this, block >> 8, block & 0xFF));
            return;
        }
        int check = Array.IndexOf(args, "--room-check"); // e.g. "--room-check A9B4"
        if (check >= 0 && check + 1 < args.Length)
        {
            OpenDats();
            int block = Convert.ToInt32(args[check + 1], 16);
            Swap(new RoomCheck(this, block >> 8, block & 0xFF));
            return;
        }
        int dungeon = Array.IndexOf(args, "--dungeon"); // e.g. "--dungeon 0002"
        if (dungeon >= 0 && dungeon + 1 < args.Length)
        {
            OpenDats();
            int block = Convert.ToInt32(args[dungeon + 1], 16);
            Swap(new DungeonViewer(this, block >> 8, block & 0xFF) { Inside = args.Contains("--inside"), Elevation = args.Contains("--below") ? -60f : 60f });
            return;
        }
        if (args.Contains("--plugins-check")) // with "--plugins folder"
        {
            Virindi.Plugins.PluginDriver.Check(this);
            return;
        }
        if (args.Contains("--rynth-preview") && (args.Contains("--plugin-files") || args.Contains("--at") || args.Contains("--as-player"))) OpenDats();
        if (args.Contains("--rynth-preview") && Array.IndexOf(args, "--shot") is >= 0 and var rynthShot && rynthShot + 1 < args.Length)
        {
            Virindi.Plugins.PluginDriver.Preview(this, args[rynthShot + 1]);
            return;
        }
        if (args.Contains("--portal-preview"))
        {
            var layer = new CanvasLayer();
            var portal = new Virindi.World.PortalSpace();
            layer.AddChild(portal);
            Swap(layer);
            portal.Enter(() => true);
            portal.Arrive();
            return;
        }
        int options = Array.IndexOf(args, "--options-preview"); // e.g. "--options-preview menu" or "keys"
        if (options >= 0)
        {
            Swap(new Virindi.Ui.Options.OptionsPreview(this, options + 1 < args.Length ? args[options + 1] : "menu"));
            return;
        }
        int housing = Array.IndexOf(args, "--housing-preview"); // "sale", "mine" or "none"
        if (housing >= 0)
        {
            string page = housing + 1 < args.Length && !args[housing + 1].StartsWith("--") ? args[housing + 1] : "sale";
            Swap(new Virindi.Ui.Housing.HousingPreview(page));
            return;
        }
        if (args.Contains("--map-preview")) // see MapPreview for its options
        {
            OpenDats();
            Swap(new Virindi.Ui.Map.MapPreview(this));
            return;
        }
        if (args.Contains("--character-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Character.CharacterPreview(Dats!, this));
            return;
        }
        if (args.Contains("--inventory-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Inventory.InventoryPreview(this));
            return;
        }
        if (args.Contains("--inspect-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Inspect.InspectPreview(this));
            return;
        }
        if (args.Contains("--hud-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Hud.HudPreview(this));
            return;
        }
        int charSelect = Array.IndexOf(args, "--charselect-preview"); // optional: an account, then character names, to show remembered looks
        if (charSelect >= 0)
        {
            OpenDats();
            var rest = args.Skip(charSelect + 1).TakeWhile(a => !a.StartsWith("--")).ToArray();
            string account = rest.Length > 0 ? rest[0] : "preview";
            var names = rest.Length > 1 ? rest[1..] : ["Ardent Shield", "Mira of Yaraq"];
            var entries = names.Select((n, i) => new AcClient.Core.Messages.CharacterEntry(0x50000001u + (uint)i, n, 0)).ToList();
            entries.Add(new(0x50000100, "Oldmule", 1)); // one pending deletion
            var select = new CharacterSelectScreen(this, new AcClient.Core.Messages.CharacterList(entries, 11, account, true), new AcClient.Core.Messages.ServerName("My Server", 14, 500));
            Swap(select);
            // "--deleting ask", "delete" or "restore": that far through deleting the first character.
            if (Array.IndexOf(args, "--deleting") is >= 0 and var deleting && deleting + 1 < args.Length)
                GetTree().CreateTimer(4).Timeout += () => select.Demonstrate(args[deleting + 1]);
            // "--options [page]": the Settings window over it.
            if (Array.IndexOf(args, "--options") is >= 0 and var over)
                GetTree().CreateTimer(4).Timeout += () => select.OpenOptions(over + 1 < args.Length && Enum.TryParse<Virindi.Ui.Options.OptionsWindow.Page>(args[over + 1], true, out var page) ? page : null);
            // "--shot file.png": save a frame once the town stands, and quit.
            if (Array.IndexOf(args, "--shot") is >= 0 and var selectShot && selectShot + 1 < args.Length)
                GetTree().CreateTimer(8).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(args[selectShot + 1]); GetTree().Quit(); };
            return;
        }
        int lifeTank = Array.IndexOf(args, "--lifetank-preview"); // e.g. "--lifetank-preview Loot"
        if (lifeTank >= 0)
        {
            Swap(new Virindi.Ui.LifeTank.LifeTankPreview(this, lifeTank + 1 < args.Length && !args[lifeTank + 1].StartsWith("--") ? args[lifeTank + 1] : null));
            return;
        }
        int magTools = Array.IndexOf(args, "--magtools-preview"); // e.g. "--magtools-preview Combat"
        if (magTools >= 0)
        {
            Swap(new Virindi.Ui.MagTools.MagToolsPreview(this, magTools + 1 < args.Length && !args[magTools + 1].StartsWith("--") ? args[magTools + 1] : null));
            return;
        }
        if (args.Contains("--quests-preview")) // add "conversation" for an NPC's page
        {
            Swap(new Virindi.Ui.Quests.QuestPreview(args.Contains("conversation")));
            return;
        }
        int social = Array.IndexOf(args, "--social-preview"); // e.g. "--social-preview Fellowship"
        if (social >= 0)
        {
            string page = social + 1 < args.Length && !args[social + 1].StartsWith("--") ? args[social + 1] : "Friends";
            Swap(new Virindi.Ui.Social.SocialPreview(page: page));
            return;
        }
        int chargen = Array.IndexOf(args, "--chargen-preview"); // e.g. "--chargen-preview Skills Sho Female"
        if (chargen >= 0)
        {
            OpenDats();
            var rest = args.Skip(chargen + 1).TakeWhile(a => !a.StartsWith("--")).ToArray();
            Swap(Virindi.Ui.CharGen.CharGenPreview.Create(this, rest));
            return;
        }
        if (args.Contains("--frames-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Hud.FramesPreview(this));
            return;
        }
        if (Array.IndexOf(args, "--chess-preview") is >= 0 and var chess) // "idle", "white", "black", "mate" or "resign"
        {
            OpenDats();
            Swap(new Virindi.Ui.Chess.ChessPreview(chess + 1 < args.Length ? args[chess + 1] : "idle"));
            return;
        }
        if (args.Contains("--barber-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Barber.BarberPreview(this));
            return;
        }
        if (args.Contains("--combat-preview"))
        {
            OpenDats();
            Swap(new Virindi.Ui.Combat.CombatPreview(this));
            return;
        }
        int collision = Array.IndexOf(args, "--collision"); // e.g. "--collision A9B4 --run 66,131.5 76,131.5 82.2,128.8"
        if (collision >= 0 && collision + 1 < args.Length)
        {
            OpenDats();
            int block = Convert.ToInt32(args[collision + 1], 16);
            Swap(new CollisionViewer(this, block >> 8, block & 0xFF, CollisionViewer.ParsePath(System.Linq.Enumerable.Skip(args, collision + 2))));
            return;
        }
        try { OpenDats(); }
        catch (Exception ex) { GD.PushWarning($"Dats not opened yet ({ex.Message}); the login screen has no backdrop."); }
        AddChild(new Virindi.Audio.MusicPlayer());
        ShowLogin();
        // Only on launch. Returning from the world or a failed login goes straight to the menu.
        if (args.Contains("--splash-preview") || !args.Contains("--login-preview") && !args.Contains("--servers-preview"))
        {
            var layer = new CanvasLayer { Layer = 100 };
            layer.AddChild(new OpeningSplash());
            AddChild(layer);
        }
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("server messages");
        while (_mainThread.TryDequeue(out var action)) action();
    }

    /// <summary>Runs <paramref name="action"/> on the main thread at the next frame.</summary>
    public void Post(Action action) => _mainThread.Enqueue(action);

    /// <summary>
    /// The same for a screen's or controller's own work, dropped if <paramref name="owner"/> has closed by then
    /// (chat and motions still queued when you log out).
    /// </summary>
    public void Post(Node owner, Action action) => _mainThread.Enqueue(() =>
    {
        if (IsInstanceValid(owner) && !owner.IsQueuedForDeletion()) action();
    });

    // ------------------------------------------------------------------ screens

    /// <summary>
    /// The login panel, over the account's last-played character standing in their home town
    /// (when the dats are open). The 3D scene must not sit under a Control, so both go in a plain Node.
    /// </summary>
    public void ShowLogin(string? message = null)
    {
        Virindi.Audio.MusicPlayer.Instance?.At(AcClient.Core.World.Map.MusicPlace.Login);
        if (Dats is null)
        {
            Swap(new LoginScreen(this, message));
            return;
        }
        var scene = new Node { Name = "Login" };
        var backdrop = new TownBackdrop(this, pedestal: false, cameraShift: -1.85f);
        scene.AddChild(backdrop);
        var layer = new CanvasLayer();
        layer.AddChild(new LoginScreen(this, message));
        scene.AddChild(layer);
        Swap(scene);

        string account = Settings.Account;
        if (account != "" && Looks.LastPlayed(account) is { } last)
            backdrop.ShowCharacter(Looks.Get(account, last));
    }

    public void ShowCharacterSelect()
    {
        Virindi.Audio.MusicPlayer.Instance?.At(AcClient.Core.World.Map.MusicPlace.Login);
        Virindi.Plugins.PluginDriver.Prepare(); // for the next character: the last one's plugins are gone
        Swap(new CharacterSelectScreen(this));
    }

    /// <summary>Character creation, from character select; returns there when done or cancelled.</summary>
    public void ShowCharGen()
    {
        if (Client is not { } client) return;
        if (Virindi.Ui.CharGen.CharGenScreen.NewDraft(this, out string? problem) is not { } draft)
        {
            GD.PushWarning(problem);
            return;
        }
        Swap(new Virindi.Ui.CharGen.CharGenScreen(this, draft, request => client.CreateCharacterAsync(request), ShowCharacterSelect));
    }

    /// <summary>Build the world under the portal animation before asking the server for objects.</summary>
    public async Task<bool> ShowWorldAsync()
    {
        if (Dats is not null && Client is { } client) Virindi.Ui.Combat.SpellData.For(Dats).UseServer(client.Server?.Name);
        // Inherit Disabled down the tree while it is incomplete. The tunnel shader animates
        // from TIME, but gameplay, input and the portal timeout wait until the last stage.
        var world = new WorldScreen(this) { ProcessMode = ProcessModeEnum.Disabled };
        Swap(world);
        using var stages = world.Open().GetEnumerator();
        while (true)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            using (FrameWatch.Time("- opening the world screen"))
            {
                do
                {
                    long step = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (!stages.MoveNext())
                    {
                        world.ProcessMode = ProcessModeEnum.Inherit;
                        return true;
                    }
                    FrameWatch.Trace?.Invoke(stages.Current, System.Diagnostics.Stopwatch.GetElapsedTime(step).TotalMilliseconds);
                } while (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < 8);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_screen != world || !IsInstanceValid(world) || world.IsQueuedForDeletion()) return false;
        }
    }

    private void Swap(Node screen)
    {
        _screen?.QueueFree();
        _screen = screen;
        AddChild(screen);
    }

    // ------------------------------------------------------------------ session

    /// <summary>Opens the dats (once) and logs in. Throws with a readable message on failure.</summary>
    public async Task LoginAsync(string host, int port, string account, string password)
    {
        OpenDats();

        await DisconnectAsync();
        var client = new GameClient(new GodotLog());
        client.Disconnected += reason => Post(() =>
        {
            if (Client != client) return;
            Client = null;
            ShowLogin($"Disconnected: {reason}");
        });
        Client = client;
        BugReporter.Logins.Add(account);
        await client.LoginAsync(host, port, account, password);
    }

    private void OpenDats()
    {
        if (Dats is not null) return;
        Dats = new DatCollection(Settings.AcFolder);
        Textures = new TextureCache(Dats);
        Models = new ModelCache(Dats) { SurfaceMaterial = Textures.Surface };
        Cells = new CellBuilder(Dats, Models, Textures);
        _ = Effects.EffectResources.For(Dats, Models); // its shaders are made behind the login screen
    }

    public async Task DisconnectAsync()
    {
        var client = Client;
        Client = null;
        if (client is not null) await client.DisposeAsync();
    }

    public override void _Notification(int what)
    {
        // Sound off while another window has the focus (Options > Audio).
        if (what == NotificationApplicationFocusOut) GameSettings.Current.InBackground = true;
        else if (what == NotificationApplicationFocusIn) GameSettings.Current.InBackground = false;
    }

    public override void _ExitTree()
    {
        // A close request can still be followed by a frame. Keep the dats open until
        // child screens have exited, and invalidate the queued return to login.
        var client = Client;
        Client = null;
        client?.Disconnect();
        Virindi.Ui.Map.WorldMapService.Close();
        Dats?.Dispose();
    }

    private sealed class GodotLog : IClientLog
    {
        // Per-message traces only with "-- --verbose": printing every packet costs frame time.
        private static readonly bool Verbose = OS.GetCmdlineUserArgs().Contains("--verbose");
        public void Debug(string message) { if (Verbose) GD.Print(message); }
        public void Info(string message) => GD.Print(message);
        public void Error(string message) => GD.PushError(message);
    }
}
