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
    /// <param name="lifeTank">Whether LifeTank is running: then no plugin may drive the character.</param>
    public PluginDriver(GameClient client, Main main, GameClientBotHost host, Func<bool>? lifeTank = null)
    {
        _client = client;
        _main = main;
        Name = "Plugins";
        bool timeLogin = OS.GetCmdlineUserArgs().Contains("--login-check");
        _game = new RynthGame(host)
        {
            Write = (text, type) => Show(new ChatLine(type, "", text)),
            Command = Run,
            Log = text => GD.Print(timeLogin ? $"[Plugins {Time.GetTicksMsec()} ms] {text}" : "[Plugins] " + text),
            Post = action => _main.Post(this, action),
            Account = () => _client.Account,
            // Previews and checks: "--as-server play.coldeve.ac" stands in for being connected there.
            ServerHost = () => OS.GetCmdlineUserArgs() is var a && Array.IndexOf(a, "--as-server") is >= 0 and var s && s + 1 < a.Length ? a[s + 1] : _client.Host,
            Windows = new PluginWindows(this),
            Shortcuts = () => _client.Shortcuts,
            Character = () => (_client.Character, _main.Dats is { } dats ? Virindi.Ui.Character.CharacterData.For(dats).Rules : null, _client.Sheet, _client.Enchantments),
            Keys = action => action.StartsWith("UseQuickSlot_") && int.TryParse(action[13..], out int slot) && slot is >= 1 and <= 9
                ? string.Join(", ", Enumerable.Range(0, Keybinds.Slots).Select(i => Keybinds.Get(GameAction.QuickSlot(slot), i)).Where(k => k != KeyChord.None)) : "",
            LifeTank = lifeTank,
            Motion = id => _client.Motions.GetValueOrDefault(id),
            Body = o => o.SetupId >> 24 == 0x02 && _main.Models?.Library.GetSetup(o.SetupId) is { } setup
                ? (setup.Height * o.Scale, setup.Radius * o.Scale) : null,
            Options = () => _client.CharacterOptions1 is uint one ? (one, _client.CharacterOptions2 ?? 0) : null,
            ImGui = RynthPlugins.FilesIn(Folder).Count > 0 ? RynthUi.Context() : IntPtr.Zero,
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

    /// <summary>Has the plugins read and compiled in the background, for entering the world soon.</summary>
    public static void Prepare() => RynthPluginFile.Prepare(Folder);

    public IReadOnlyList<RynthPlugin> All => _plugins.All;
    internal bool StartupPending => _plugins.StartupPending;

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

    /// <summary>The quick bar's slots and the game's own windows, for a plugin's item bar.</summary>
    public Action<int, int, uint>? Shortcut { set => _game.Shortcut = value; }
    public Func<int, int, int>? Panel { set => _game.Panel = value; }
    /// <summary>The player middle-clicked something in the world.</summary>
    public void MiddleClicked(uint id) => _game.Picked(id, 2);

    /// <summary>Where plugins mark the world.</summary>
    public PluginView? View { set => _game.View = value; }

    private sealed unsafe class PluginWindows(PluginDriver driver) : IRynthWindows
    {
        public uint Colour(int token) => RynthUi.Colour(token);
        public IntPtr Font(int token) => RynthUi.Font(token);
        public IntPtr Picture(int kind, uint id) => kind is >= 0 and <= 2 ? driver.Icon((UiIcon)kind, id) : IntPtr.Zero;
        public IntPtr MakePicture(ReadOnlySpan<byte> rgba, int width, int height) => RynthUiLayer.MakePicture(rgba, width, height);
        public void FreePicture(IntPtr picture) => RynthUiLayer.FreePicture(picture);
        public int Open(byte* panel, int mode)
        {
            int open = RynthUi.PanelOpen(panel, mode);
            if (open < 0 && mode > 0 && System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)panel) is { Length: > 0 } name)
                driver.Say($"RynthCore's {name} window isn't in Virindi yet.");
            return open;
        }
        public int PopOut(byte* panel, int mode) => RynthUi.PanelPopOut(panel, mode);
        public int TextSize(byte* panel, int delta) => RynthUi.PanelTextSize(panel, delta);
        public float Drawer(byte* key, float width, float room, int flags) => RynthUi.SettingsDrawer(key, width, room, flags);
        public int Scale(byte* panel, int percent) => RynthUi.PanelScale(panel, percent);
        public void Drag() => RynthUi.DragPanel();
        public uint Dropped(string window, float left, float top, float right, float bottom, bool accepting, out bool dragging)
        {
            dragging = false;
            return driver._ui?.Dropped(window, new Rect2(left, top, right - left, bottom - top), accepting, out dragging) ?? 0;
        }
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

    /// <summary>
    /// The Radar's backdrop outdoors: Virindi's own map of the ground (the minimap's), the sharp patch round
    /// the player when it covers <paramref name="reach"/>, else the whole of Dereth. Asks for a new patch as
    /// the player travels. Main thread (RynthUI draws there).
    /// </summary>
    /// <summary>The Skills panel's snapshot, from Virindi's character sheet and the spells on the player.</summary>
    private bool ReadProgress(RynthCore.Engine.Compatibility.PlayerProgress p)
    {
        var c = _client.Character;
        if (_client.PlayerGuid is not { } me || !c.Loaded) return false;
        var rules = _main.Dats is { } dats ? Virindi.Ui.Character.CharacterData.For(dats).Rules : null;
        var buffedVitals = AcClient.Core.World.Combat.BuffedVitals.Of(_client.Sheet, _client.Enchantments);
        lock (c.SyncRoot)
        {
            p.PlayerId = me;
            p.Level = c.Level;
            p.SkillCredits = c.SkillCredits;
            p.TotalXp = c.TotalXp;
            p.UnassignedXp = c.UnassignedXp;
            var (into, span) = c.Level >= rules?.Xp.MaxLevel ? rules.LevelProgress(c) : (0, 0);
            p.PastChartToNext = span - into;
            p.PastChartXp = rules?.XpPastTable(c) ?? 0;
            p.SkillTableRead = true;
            foreach (var s in c.Skills.Values)
            {
                if (s.Id is 0 or > RynthCore.Engine.Compatibility.PlayerProgress.MaxSkill) continue;
                var info = rules?.Skill(s.Id);
                p.SkillInTable[s.Id] = true;
                p.SkillClass[s.Id] = (uint)s.Training;
                p.SkillXpSpent[s.Id] = s.XpSpent;
                p.SkillRanks[s.Id] = s.Ranks;
                p.SkillInit[s.Id] = s.InitLevel;
                p.SkillLevelKnown[s.Id] = true;
                p.SkillBase[s.Id] = (int)c.SkillBase(s.Id, info);
                p.SkillBuffed[s.Id] = (int)AcClient.Core.World.Combat.BuffedSkills.Skill(c, s.Id, info, _client.Enchantments);
            }
            p.AttributeCacheRead = true;
            foreach (var a in c.Attributes)
            {
                int i = (int)a.Id;
                (p.AttrRanks[i], p.AttrInit[i], p.AttrXpSpent[i], p.AttrBase[i]) = (a.Ranks, a.Start, a.XpSpent, a.Base);
                p.AttrBuffed[i] = AcClient.Core.World.Combat.BuffedSkills.Attribute(c, a.Id, _client.Enchantments);
            }
            foreach (var v in c.Vitals)
            {
                int i = ((int)v.Id + 1) / 2; // 1 health, 2 stamina, 3 mana
                (p.VitalRanks[i], p.VitalInit[i], p.VitalXpSpent[i]) = (v.Ranks, v.Start, v.XpSpent);
                p.VitalBase[i] = c.VitalMax(v.Id);
                p.VitalBuffed[i] = buffedVitals[i - 1].Max;
            }
        }
        // The spells that change a stat, ending this many seconds from now on the panel's clock.
        double now = System.Environment.TickCount64 / 1000.0;
        foreach (var e in _client.Enchantments.Snapshot())
        {
            var spell = e.Spell;
            if (spell.IsVitae) { p.Vitae = spell.StatModValue; continue; }
            if ((spell.StatModType & 0x13) == 0 || p.BuffCount >= RynthCore.Engine.Compatibility.PlayerProgress.MaxBuffs) continue;
            int k = p.BuffCount++;
            p.BuffSpell[k] = spell.SpellId;
            p.BuffExpiry[k] = double.IsInfinity(e.Remaining) ? double.MaxValue : now + e.Remaining;
            p.BuffType[k] = spell.StatModType;
            p.BuffKey[k] = spell.StatModKey;
            p.BuffVal[k] = spell.StatModValue;
            p.BuffCategory[k] = spell.Category;
        }
        return true;
    }

    /// <summary>The Skills panel's raises (kind 1 attribute, 2 vital, 3 skill) and training (4, with skill credits).</summary>
    private bool Train(int kind, uint stat, uint amount)
    {
        if (_client.PlayerGuid is null) return false;
        try
        {
            switch (kind)
            {
                case 1: _client.RaiseAttribute((AcClient.Core.World.Character.AttributeId)stat, amount); break;
                case 2: _client.RaiseVital((AcClient.Core.World.Character.VitalId)stat, amount); break;
                case 3: _client.RaiseSkill(stat, amount); break;
                case 4: _client.TrainSkill(stat, (int)amount); break;
                default: return false;
            }
            return true;
        }
        catch (InvalidOperationException) { return false; } // not connected
    }

    private UiMapPicture? MapPicture(float x, float y, float reach)
    {
        if (_main.Dats is not { } dats) return null;
        Virindi.Ui.Map.WorldMapService.Poll();
        Virindi.Ui.Map.WorldMapService.RequestWorld(dats);
        int blockX = (int)(x / 192f), blockY = (int)(y / 192f);
        if (blockX is >= 0 and < 255 && blockY is >= 0 and < 255) Virindi.Ui.Map.WorldMapService.RequestLocal(dats, blockX, blockY);
        static bool Covers(AcClient.Core.World.Map.MapImage m, float x, float y, float reach) =>
            x - reach >= m.WestEdge && x + reach <= m.WestEdge + m.WidthMetres && y - reach >= m.SouthEdge && y + reach <= m.SouthEdge + m.HeightMetres;
        var (map, texture) = Virindi.Ui.Map.WorldMapService.Local is { } local && Virindi.Ui.Map.WorldMapService.LocalTexture is { } lt && Covers(local, x, y, reach)
            ? (local, lt)
            : (Virindi.Ui.Map.WorldMapService.World, Virindi.Ui.Map.WorldMapService.WorldTexture);
        if (map is null || texture is null) return null;
        return new UiMapPicture(RynthUiLayer.Picture(texture), map.WestEdge, map.SouthEdge, map.WidthMetres, map.HeightMetres);
    }

    private void OpenUi()
    {
        if (!_plugins.Any) return; // no plugins: no bar
        RynthUi.Export = (name, export) => _plugins.All.FirstOrDefault(p => p.Running && p.Name.Contains(name, StringComparison.OrdinalIgnoreCase))?.Export(export) ?? IntPtr.Zero;
        RynthUi.Plugins = () => _plugins.All.Select(p => new UiPlugin($"{p.Name} {p.Version}".Trim(), p.Running ? "OK" : p.Problem!, !p.Running));
        RynthUi.Server = () => _plugins.Active is { } s ? (s.Id, s.Name) : null;
        RynthUi.Selected = () => _game.Host.MagSelected is { } id && _client.Objects.TryGetValue(id, out var o) ? new UiSelection(id, o.Name, (uint)o.Type,
            o.WeenieClassId, (uint)o.DescriptionFlags, o.Details.PetOwner, (o.DescriptionFlags & AcClient.Core.World.Interaction.ObjectDescriptionFlags.Attackable) != 0) : default;
        RynthUi.SpellName = id => _game.Host.BuffsSpellTable.TryGetValue(id, out var spell) ? spell.Name : null;
        RynthUi.PlayerId = () => _client.PlayerGuid ?? 0;
        RynthUi.Icon = Icon;
        RynthUi.Command = Run;
        RynthUi.SelectObject = id => { if (_client.Objects.ContainsKey(id)) _game.Host.MagSelect(id); };
        RynthUi.ObjectIds = () => _client.Objects.Keys.ToArray();
        RynthUi.ObjectPlace = id => _client.Objects.TryGetValue(id, out var o) && o.Position is { } p ? (p.Cell, p.Local) : null;
        RynthUi.HealthOf = _game.HealthRatio;
        RynthUi.MapPicture = MapPicture;
        RynthUi.ReadProgress = ReadProgress;
        RynthUi.Train = Train;
        RynthUi.PortalFile = id => _main.Dats?.Portal.Read(id);
        RynthUi.PlayerPose = () => _client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var o) && o.Position is { } p ? (p.Cell, p.Local, p.Rotation) : null;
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
        Virindi.World.DungeonLight.Floor = 0;
        _plugins = new RynthPlugins(_game);
        _plugins.LoadFolder(Folder);
        OpenUi();
        Show(new ChatLine(ChatMessageType.System, "", $"Plugins loaded again: {string.Join(", ", Describe())}"));
    }

    public override void _Ready()
    {
        ProfileFolders.Ready();
        // Plugins built for Virindi keep their files here, apart from the ones they keep for RynthCore.
        string own = UiFolder ?? ProjectSettings.GlobalizePath("user://rynth");
        System.Environment.SetEnvironmentVariable("RYNTHCORE_DATA_DIR", Path.Combine(own, "plugins"));
        System.Environment.SetEnvironmentVariable("RYNTHCORE_DIR", Path.Combine(own, "core"));
        System.Environment.SetEnvironmentVariable("RYNTHSUITE_DIR", Path.Combine(own, "suite"));
        // RynthNav's walking-map tiles and the files it keeps beside them (a copy of a RynthCore install's NavData).
        System.Environment.SetEnvironmentVariable("RYNTHNAV_NAVDATA", Path.Combine(own, "navdata"));
        // Previews: "--navdata <folder>" (the tiles are too big to copy into the preview's own folder).
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--navdata") is >= 0 and var navArg && navArg + 1 < OS.GetCmdlineUserArgs().Length)
            System.Environment.SetEnvironmentVariable("RYNTHNAV_NAVDATA", OS.GetCmdlineUserArgs()[navArg + 1]);
        System.Environment.SetEnvironmentVariable("RYNTHCORE_AC_DIR", _main.Settings.AcFolder);
        if (!Staged) foreach (var _ in LoadStages()) { }
    }

    // WorldScreen advances these stages on the main thread, in folder order. Offline plugin
    // previews still load synchronously in _Ready and must defer adding children to the root.
    internal bool Staged { get; init; }

    internal IEnumerable<string> LoadStages()
    {
        string folder = Folder;
        string own = UiFolder ?? ProjectSettings.GlobalizePath("user://rynth");
        ShareData(Path.Combine(own, "suite"));
        yield return "- plugin data";
        foreach (string file in RynthPlugins.FilesIn(folder))
        {
            var plugin = _plugins.Load(file);
            yield return $"- {plugin.Name} init";
        }
        if (Staged) OpenUi();
        else Callable.From(OpenUi).CallDeferred();
        _client.ObjectStateChanged += OnObjectState;
        _client.InventoryChanged += OnInventory;
        _client.CombatNotice += OnCombat;
        yield return "- plugin UI setup";
    }

    // RynthAi looks for the tables that come with it (which monster is weak to what) in its folder for files.
    private static void ShareData(string suite)
    {
        foreach (string plugin in RynthPlugins.FilesIn(Folder))
        {
            string from = Path.Combine(Path.GetDirectoryName(plugin)!, "Data");
            if (!Directory.Exists(from)) continue;
            string to = Path.Combine(suite, Path.GetFileNameWithoutExtension(plugin).Split('.')[^1], "Data");
            try
            {
                Directory.CreateDirectory(to);
                foreach (string file in Directory.GetFiles(from))
                {
                    var source = new FileInfo(file);
                    var dest = new FileInfo(Path.Combine(to, source.Name));
                    if (dest.Exists && dest.Length == source.Length && dest.LastWriteTimeUtc == source.LastWriteTimeUtc) continue;
                    source.CopyTo(dest.FullName, overwrite: true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning("[Plugins] " + e.Message); }
        }
    }

    public override void _ExitTree()
    {
        _client.ObjectStateChanged -= OnObjectState;
        _client.InventoryChanged -= OnInventory;
        _client.CombatNotice -= OnCombat;
        RynthUi.PluginsGone();
        // OpenUi binds static panel callbacks to this session. Release them on logout,
        // including the game host whose selection delegates capture the world and its inventory.
        RynthUi.Plugins = null;
        RynthUi.Server = null;
        RynthUi.Selected = null;
        RynthUi.SpellName = null;
        RynthUi.PlayerId = null;
        RynthUi.Icon = null;
        RynthUi.Command = null;
        RynthUi.SelectObject = null;
        RynthUi.ObjectIds = null;
        RynthUi.ObjectPlace = null;
        RynthUi.HealthOf = null;
        RynthUi.MapPicture = null;
        RynthUi.ReadProgress = null;
        RynthUi.Train = null;
        RynthUi.PortalFile = null;
        RynthUi.PlayerPose = null;
        RynthUi.Write = null;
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

    private bool _sawPlayer;

    public override void _Process(double delta)
    {
        _game.WatchSelection();
        // LifeTank loads its profile when the player's name arrives. Give plugin login
        // its own frame, keeping queued changes intact until then.
        if (!_sawPlayer && _game.Host.Player is { Name.Length: > 0 })
        {
            _sawPlayer = true;
            return;
        }
        using var watch = FrameWatch.Time("plugins");
        while (_changed.TryDequeue(out uint id)) _plugins.ObjectChanged(id);
        if (_inventoryChanged) { _inventoryChanged = false; _plugins.InventoryChanged(); }
        _plugins.Trace = FrameWatch.Trace;
        _plugins.Tick();
        if (_ui is null) return;
        // The panels are hidden in portal space. Read their manifests after the initial
        // callbacks settle, without delaying UI work once the panels are visible.
        if (_plugins.StartingPlugin && UiBlocked?.Invoke() == true) return;
        RynthUi.Character = _game.Host.Player?.Name ?? "";
        using (FrameWatch.Time("- plugin UI step")) RynthUi.Step();
        if (RynthUi.Reload) { RynthUi.Reload = false; Reload(); }
    }

    private void Show(ChatLine line)
    {
        _writing = true;
        try { Display?.Invoke(line); }
        finally { _writing = false; }
    }

    /// <summary>One of RynthNav's commands, without its "/rnav". False: it is not running.</summary>
    public bool AskNav(string command) => _plugins.Any && _plugins.ChatTyped("/rnav " + command);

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
        string[] words = text.Trim().Split(' ', 2);
        bool rynth = words[0].Equals("/rynth", StringComparison.OrdinalIgnoreCase);
        // "/rynth /vt opt set ...": for the plugins alone, where LifeTank or Mag-Tools has the same command.
        if (rynth && words.Length > 1)
        {
            if (!_plugins.Any || !_plugins.ChatTyped(words[1].Trim())) Say($"No plugin knows \"{words[1].Trim()}\".");
            return true;
        }
        if (rynth)
        {
            if (_ui is null) Say("The RynthCore bar comes with a plugin, and none is running. /plugins lists them.");
            else _ui.PutAway = !_ui.PutAway;
            return true;
        }
        if (_plugins.Any && _plugins.ChatTyped(text)) return true;
        // RynthCore's own commands, which a plugin's buttons use: never sent to the server as chat.
        if (!_plugins.Any || !words[0].Equals("/rc", StringComparison.OrdinalIgnoreCase)) return false;
        string[] order = words.Length < 2 ? [""] : words[1].Trim().Split(' ', 2);
        if (order[0].Equals("settings", StringComparison.OrdinalIgnoreCase))
        {
            if (RynthUi.Settings(order.Length > 1 ? order[1].Trim() : "") is { } answer) Say(answer);
            return true;
        }
        if (RynthUi.EditorWindow(order[0], order.Length > 1 ? order[1].Trim() : "") is { } said)
        {
            if (said.Length > 0) Say(said);
            return true;
        }
        if (words.Length < 2 || !words[1].StartsWith("unlockactions", StringComparison.OrdinalIgnoreCase)) Say($"RynthCore's \"{text.Trim()}\" isn't in Virindi.");
        return true;
    }

    /// <summary>The same for what the player typed in Virindi's own chat box: LifeTank and Mag-Tools keep their commands there.</summary>
    public bool TakesTyped(string text) =>
        text.TrimStart().Split(' ', 2)[0].ToLowerInvariant() is not ("/vt" or "/vtank" or "/ub" or "/utilitybelt" or "/mt" or "/magtools") && Takes(text);

    private void Say(string text) => Show(new ChatLine(ChatMessageType.System, "", text));

    public IEnumerable<string> Describe()
    {
        if (_plugins.All.Count == 0) yield return "No plugins. They go in folders of their own in: " + Path.GetFullPath(Folder);
        foreach (var p in _plugins.All)
            yield return p.Running ? $"{p.Name} {p.Version}: running" : $"{p.Name}: not loaded, because {p.Problem}.";
        if (_plugins.Elsewhere is { Count: > 0 } others)
            yield return $"Only for other servers, so not loaded here: {string.Join(", ", others.Select(s => s.Name))}.";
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
        // "--radar round=1;rotate=1": the Radar's settings to start with.
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--radar") is >= 0 and var radarArg && radarArg + 1 < OS.GetCmdlineUserArgs().Length)
        {
            Directory.CreateDirectory(Path.Combine(folder, "RynthCore"));
            File.WriteAllLines(Path.Combine(folder, "RynthCore", "radar_settings.txt"), OS.GetCmdlineUserArgs()[radarArg + 1].Split(';'));
        }
        if (OS.GetCmdlineUserArgs().Contains("--as-player")) // a little fight history for RynthAi's Monsters window
        {
            string past = Path.Combine(folder, "suite", "RynthAi", "SettingsProfiles", "ACEmulator", "Tester");
            Directory.CreateDirectory(past);
            File.WriteAllLines(Path.Combine(past, "monster_damage.txt"),
            [
                "H|940|Drudge Prowler|45|12", "D|940|Drudge Prowler|2147483680|Slash|0|31|24|1.6|12|58|3|28|21",
                "H|7|Olthoi Soldier|820|5", "D|7|Olthoi Soldier|2147483680|Fire|0|96|40|9.2|5|180|6|84|34", "T|7|Olthoi Soldier|Pierce|14|33|71",
            ]);
        }
        // "--plugin-files <folder>": files for the plugins to find (a saved inventory).
        string[] args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--plugin-files") is >= 0 and var at && at + 1 < args.Length)
            foreach (string file in Directory.GetFiles(args[at + 1], "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(folder, "plugins", Path.GetRelativePath(args[at + 1], file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        var host = new GameClientBotHost(client, post: main.Post);
        uint previewPick = 0x80000020; // the sword below; a click on the Radar picks another
        if (args.Contains("--as-player")) host.MagSelectedProvider = () => previewPick;
        var driver = new PluginDriver(client, main, host)
        {
            UiFolder = folder,
            Display = line => GD.Print("chat: " + line.Text),
            Command = text => GD.Print("sent: " + text),
        };
        main.AddChild(driver);
        async Task Frames(int n) { for (int i = 0; i < n; i++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Click(Vector2 at, MouseButton button = MouseButton.Left)
        {
            main.GetViewport().PushInput(new InputEventMouseMotion { Position = at });
            await Frames(3);
            main.GetViewport().PushInput(new InputEventMouseButton { Position = at, ButtonIndex = button, Pressed = true });
            await Frames(3);
            main.GetViewport().PushInput(new InputEventMouseButton { Position = at, ButtonIndex = button });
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
        // "--as-player": a pretend character beside a monster, for RynthAi's own windows; "--open <panel>" opens one.
        if (args.Contains("--as-player"))
        {
            var here = new Position(0xA9B40011, new(10, 10, 60), System.Numerics.Quaternion.Identity);
            RynthUi.SelectObject = id => previewPick = id;
            // The preview has no HUD: a pretend world map, so the dashboard's World button shows.
            bool worldMap = false;
            RynthUi.WorldMapShown ??= () => worldMap;
            RynthUi.ToggleWorldMap ??= () => GD.Print($"world map: {((worldMap = !worldMap) ? "shown" : "hidden")}");
            // "--facing 30": turned that many degrees about the vertical.
            if (Array.IndexOf(args, "--facing") is >= 0 and var faceArg && faceArg + 1 < args.Length)
                here = here with { Rotation = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, float.Parse(args[faceArg + 1]) * MathF.PI / 180f) };
            // "--at 0002": in that dungeon instead, in its first room.
            if (Array.IndexOf(args, "--at") is >= 0 and var atArg && atArg + 1 < args.Length && main.Cells is { } cells)
            {
                uint block = Convert.ToUInt32(args[atArg + 1], 16);
                if (cells.Library.GetCells((int)(block >> 8), (int)(block & 0xFF)).Select(c => c.Cell).FirstOrDefault() is { } room)
                    here = new Position((block << 16) | (room.Id & 0xFFFF), new(room.Frame.Origin.X, room.Frame.Origin.Y, room.Frame.Origin.Z + 0.5f),
                        System.Numerics.Quaternion.Identity);
            }
            client.Sheet.Endurance = client.Sheet.Self = 100;
            for (int i = 0; i < 3; i++) client.Sheet.VitalCurrent[i] = 100;
            // A character sheet for the Skills panel: level 50, XP to spend, a few skills.
            var sheet = client.Character;
            sheet.Level = 50; sheet.TotalXp = 40_000_000; sheet.UnassignedXp = 6_000_000; sheet.SkillCredits = 6;
            foreach (var a in Enum.GetValues<AcClient.Core.World.Character.AttributeId>()) sheet.SetAttribute(a, 60, 100, 2_000_000);
            foreach (uint v in new uint[] { 1, 3, 5 }) sheet.SetVital(v, 40, 0, 500_000, 100);
            sheet.SetSkill(6, 120, AcClient.Core.World.Character.SkillTraining.Specialized, 8_000_000, 10, 0, 0);   // melee defence
            sheet.SetSkill(45, 90, AcClient.Core.World.Character.SkillTraining.Trained, 0, 5, 0, 0);       // light weapons
            sheet.SetSkill(31, 70, AcClient.Core.World.Character.SkillTraining.Trained, 1_500_000, 5, 0, 0);       // creature enchantment
            sheet.SetSkill(15, 0, AcClient.Core.World.Character.SkillTraining.Untrained, 0, 0, 0, 0);              // magic defence
            sheet.SetSkill(37, 0, AcClient.Core.World.Character.SkillTraining.Untrained, 0, 0, 0, 0);              // healing
            sheet.Loaded = true;
            RynthUi.Train = (kind, stat, amount) => { GD.Print($"train: kind {kind} stat {stat} amount {amount}"); return true; };
            // A view for the plugins' marks and light floor (there's no 3D world here to draw them in).
            var marks = new PluginView(() => here);
            main.AddChild(marks);
            driver.View = marks;
            client.Pretend(new WorldObject(0x50000001) { Name = "Tester", Type = ItemType.Creature, Position = here },
                new WorldObject(0x80000010) { Name = "Drudge Prowler", WeenieClassId = 940, Type = ItemType.Creature, Position = here with { Local = new(14, 12, 60) },
                    DescriptionFlags = AcClient.Core.World.Interaction.ObjectDescriptionFlags.Attackable },
                new WorldObject(0x80000020) { Name = "Fire Sword", WeenieClassId = 301, Type = ItemType.MeleeWeapon, ContainerId = 0x50000001 },
                new WorldObject(0x80000021) { Name = "Oak Bow", WeenieClassId = 306, Type = ItemType.MissileWeapon, ContainerId = 0x50000001 },
                new WorldObject(0x80000022) { Name = "Plain Healing Kit", WeenieClassId = 629, Type = ItemType.Misc, ContainerId = 0x50000001,
                    DescriptionFlags = AcClient.Core.World.Interaction.ObjectDescriptionFlags.Healer });
            await main.ToSignal(main.GetTree().CreateTimer(6), SceneTreeTimer.SignalName.Timeout);
            string panel = Array.IndexOf(args, "--open") is >= 0 and var o && o + 1 < args.Length ? args[o + 1] : "RynthAi";
            if (panel.StartsWith('/')) driver.Takes(panel);
            else if (!RynthUi.IsOpen(panel)) RynthUi.Toggle(panel);
            await main.ToSignal(main.GetTree().CreateTimer(2), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"{panel}: {(RynthUi.IsOpen(panel) ? "open" : "closed")}; light floor {Virindi.World.DungeonLight.Floor:X6}");
        }
        if (args.Contains("--plugin-files") || args.Contains("--as-player"))
        {
            if (args.Contains("--plugin-files")) driver.Takes("/ginv");
            await Frames(120);
            GD.Print($"inventory window: {(RynthUi.IsOpen("script:RynthInventory/Main") ? "open" : "closed")}");
            void Snap(string name) => main.GetViewport().GetTexture().GetImage().SavePng(Path.ChangeExtension(shot, null) + name + ".png");
            Snap("");
            float f = main.GetTree().Root.ContentScaleFactor;
            if (Array.IndexOf(args, "--click") is >= 0 and var c && c + 1 < args.Length)
                foreach (string spot in args[c + 1].Split(';'))
                {
                    if (spot.StartsWith('=')) foreach (char letter in spot[1..]) await Press(Key.None, letter);
                    else
                    {
                        // "r300,170" is a right-click.
                        bool right = spot.StartsWith('r');
                        float[] xy = spot.TrimStart('r').Split(',').Select(float.Parse).ToArray();
                        await Click(new Vector2(xy[0], xy[1]) / f, right ? MouseButton.Right : MouseButton.Left);
                    }
                    await Frames(20);
                }
            await Frames(60);
            Snap("-after");
            GD.Print($"typing: {driver.Typing}");
            GD.Print($"selected: 0x{previewPick:X8}");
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
