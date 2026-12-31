using System.Diagnostics;
using System.Runtime.InteropServices;
using AcClient.Core.Automation;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>One plugin: what it calls itself, and whether it is running.</summary>
public sealed class RynthPlugin
{
    internal RynthPlugin(string path) => Name = Path.GetFileNameWithoutExtension(path).Replace("RynthCore.Plugin.", "");
    public string Name { get; internal set; }
    public string Version { get; internal set; } = "";
    /// <summary>Why it isn't running, in words; null when it is.</summary>
    public string? Problem { get; internal set; }
    public bool Running => Problem is null;
    internal RynthPluginFile? File;
    /// <summary>The one server it is for; null: every server.</summary>
    public RynthServer? Server { get; internal set; }
    /// <summary>The server messages it asked to see: opcodes, and game events.</summary>
    internal (uint[] Opcodes, uint[] Events) Wants = ([], []);

    internal bool Wanted(uint opcode, uint e) => Wants.Opcodes.Contains(opcode) || Wants.Opcodes.Contains(uint.MaxValue) || (e != 0 && Wants.Events.Contains(e));

    /// <summary>One of the plugin's own exports (zero when it has none by that name).</summary>
    public IntPtr Export(string name) => File?.Export(name) ?? IntPtr.Zero;
}

/// <summary>
/// Runs RynthSuite plugins in this client, doing RynthCore's part: loads them from a folder, hands them the
/// calls in <see cref="RynthCalls"/> and passes on what happens in the game. Everything here runs on the
/// game thread. One at a time: the calls are static.
/// </summary>
public sealed unsafe class RynthPlugins : IDisposable
{
    private readonly RynthGame _game;
    private readonly List<RynthPlugin> _plugins = new();
    private readonly RynthApiTable* _table;
    private bool _loggedIn, _disposed, _busy;
    private readonly RynthActs _acts;
    private uint _selected;
    private CombatMode _mode = CombatMode.NonCombat;
    private HashSet<uint> _open = new(), _nextOpen = new();
    private uint _vendor;
    private int _spellsVersion = -1;
    private Dictionary<uint, long> _spells = new();

    public RynthPlugins(RynthGame game)
    {
        _game = game;
        _table = (RynthApiTable*)NativeMemory.AllocZeroed((nuint)sizeof(RynthApiTable));
        *_table = RynthCalls.Table(game.ImGui);
        game.Acts = _acts = new RynthActs(game)
        {
            Wanted = (opcode, e) => Array.Exists(_listeners, p => p.Wanted(opcode, e)),
            Pass = Heard,
        };
        game.Find = name => _plugins.FirstOrDefault(p => p.Running && p.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        game.ServerState = () => RynthServer.StateJson(Servers(), Active, Owner?.Name ?? "", Host, _game.Host.ExprWorldName);
        RynthCalls.Attach(game);
        game.Host.ObjectAdded += OnAdded;
        game.Host.ObjectRemoved += OnRemoved;
        game.Host.HealthUpdated += OnHealth;
        game.Host.CombatNotice += OnCombat;
    }

    public IReadOnlyList<RynthPlugin> All => _plugins;

    // ---- plugins for one server

    private readonly List<(string Path, RynthServer Server)> _elsewhere = new();
    private string _world = "";
    private long _nextNotice;
    /// <summary>The servers there are plugins for that aren't this one.</summary>
    public IReadOnlyList<RynthServer> Elsewhere => _elsewhere.Select(e => e.Server).DistinctBy(s => s.Id).ToList();
    /// <summary>The server this is, when a running plugin is for it.</summary>
    public RynthServer? Active => Owner?.Server;
    private string Host => _game.ServerHost?.Invoke() ?? "";
    // The plugin other plugins ask about the server: one that answers such questions.
    private RynthPlugin? Owner => _plugins.FirstOrDefault(p => p.Running && p.Server is not null && p.Export("RynthPluginQueryInterface") != IntPtr.Zero);
    private IEnumerable<RynthServer> Servers() => _plugins.Where(p => p.Server is not null).Select(p => p.Server!).Concat(_elsewhere.Select(e => e.Server)).DistinctBy(s => s.Id);

    // A server may be reached by an address its plugin doesn't know: then the name it gives itself tells.
    private void CheckWorld()
    {
        string world = _game.Host.ExprWorldName;
        if (world == _world) return;
        _world = world;
        foreach (var (path, server) in _elsewhere.Where(e => e.Server.Is(Host, world)).ToList())
        {
            _elsewhere.RemoveAll(e => e.Path == path);
            Load(path);
        }
    }

    // As RynthCore does, now and again: a plugin that missed it once still hears which server this is.
    private void NoticeServer()
    {
        if (!_loggedIn || _toWelcome.Count > 0 || Environment.TickCount64 < _nextNotice) return;
        _nextNotice = Environment.TickCount64 + 10_000;
        if (Active is null) return;
        IntPtr verb = Marshal.StringToHGlobalAnsi("servermenu"), text = Marshal.StringToHGlobalAnsi(RynthServer.Notice(Servers(), Active));
        try
        {
            foreach (var p in _plugins)
                if ((p.Server is not null || p.Name == "RynthAi") && Has(p, "RynthPluginApplyRemoteCommand", out var f))
                    using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)f)(verb, text);
        }
        finally { Marshal.FreeHGlobal(verb); Marshal.FreeHGlobal(text); }
    }

    private volatile RynthPlugin[] _listeners = []; // the same, for the network thread
    public bool Any => _plugins.Any(p => p.Running);

    /// <summary>The plugin DLLs in a folder: each in a folder of its own, or straight in it.</summary>
    public static IReadOnlyList<string> FilesIn(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return new[] { folder }.Concat(Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase))
            .SelectMany(d => Directory.GetFiles(d, "RynthCore.Plugin.*.dll").Order(StringComparer.OrdinalIgnoreCase)).ToList();
    }

    public void LoadFolder(string folder)
    {
        foreach (string file in FilesIn(folder)) Load(file);
    }

    public RynthPlugin Load(string path)
    {
        var plugin = new RynthPlugin(path) { Problem = RynthPluginFile.WhyNot(path), Server = RynthServer.Of(path) };
        if (plugin.Server is { } server && !server.Is(Host, _game.Host.ExprWorldName))
        {
            _elsewhere.Add((path, server));
            plugin.Problem ??= $"it is only for {server.Name}";
            return plugin;
        }
        _plugins.Add(plugin);
        _listeners = _plugins.ToArray();
        if (plugin.Problem is null)
        {
            try { Start(plugin, path); }
            catch (Exception e) { plugin.Problem = "it failed to load: " + e.Message; }
        }
        _game.Log?.Invoke(plugin.Running ? $"{plugin.Name} {plugin.Version} loaded" : $"{plugin.Name} not loaded: {plugin.Problem}");
        return plugin;
    }

    private void Start(RynthPlugin plugin, string path)
    {
        var file = plugin.File = RynthPluginFile.Load(path);
        var init = (delegate* unmanaged[Cdecl]<RynthApiTable*, int>)file.Export("RynthPluginInit");
        if (init == null) { plugin.Problem = "it has no RynthPluginInit, so it isn't a RynthCore plugin"; return; }
        if (TextOf(file, "RynthPluginName") is { Length: > 0 } name) plugin.Name = name;
        plugin.Version = TextOf(file, "RynthPluginVersion") ?? "";
        int result;
        using (RynthCalls.Into(plugin)) result = init(_table);
        if (result != 0)
        {
            plugin.Problem = result == 10 ? "it needs a newer RynthCore than Virindi stands in for" : $"it refused to start (code {result})";
            return;
        }
        Call(plugin, "RynthPluginOnUIInitialized");
        if (!_loggedIn) return;
        if (WarmUp.Enabled) _toWelcome.Add(plugin); else Welcome(plugin);
    }

    /// <summary>Optional per-callback timings for the offline login check, in milliseconds.</summary>
    public Action<string, double>? Trace { get; set; }

    /// <summary>The current frame includes a plugin's login or its first post-login tick.</summary>
    public bool StartingPlugin { get; private set; }

    /// <summary>A login or first tick is pending. Let the world reserve time for that callback.</summary>
    public bool StartupPending => _loggedIn ? _waitingForFirstTick != null || _toWelcome.Count != 0
        : Any && _game.Host.Player is { Name.Length: > 0 };

    private RynthPlugin? _waitingForFirstTick;
    private readonly List<RynthPlugin> _toWelcome = new();
    private long _welcomeFrom;
    private const int LongestWarmUp = 5000; // ms

    // One plugin a frame, once its code is compiled: all of them at once froze the game for a second or two.
    private void WelcomeNext()
    {
        if (!WarmUp.Enabled)
        {
            foreach (var p in _toWelcome.ToList()) { _toWelcome.Remove(p); if (p.Running) Welcome(p); }
            return;
        }
        if (_toWelcome.Count == 0) return;
        if (_welcomeFrom == 0) _welcomeFrom = Environment.TickCount64;
        bool late = Environment.TickCount64 - _welcomeFrom > LongestWarmUp;
        if (_toWelcome.FirstOrDefault(p => late || p.File?.Warm.IsCompleted != false) is not { } next) return;
        _toWelcome.Remove(next);
        if (_toWelcome.Count == 0) _welcomeFrom = 0;
        if (next.Running)
        {
            Welcome(next);
            _waitingForFirstTick = next;
        }
    }

    // In the world now: and so is all this already. A plugin knows only the objects it was told of.
    private void Welcome(RynthPlugin plugin)
    {
        long start = Stopwatch.GetTimestamp();
        Call(plugin, "RynthPluginOnLoginComplete");
        Trace?.Invoke($"- {plugin.Name} login", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        if (!Has(plugin, "RynthPluginOnCreateObject", out var f)) return;
        // Keep this snapshot in the login frame, before any later create/delete notifications.
        start = Stopwatch.GetTimestamp();
        using var turn = RynthCalls.Into(plugin);
        foreach (var o in _game.Host.Objects.ToList()) ((delegate* unmanaged[Cdecl]<uint, void>)f)(o.Guid);
        Trace?.Invoke($"- {plugin.Name} objects", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private static string? TextOf(RynthPluginFile file, string export)
    {
        var f = (delegate* unmanaged[Cdecl]<IntPtr>)file.Export(export);
        return f == null ? null : Marshal.PtrToStringAnsi(f());
    }

    private static void Call(RynthPlugin p, string export)
    {
        using var turn = RynthCalls.Into(p);
        var f = (delegate* unmanaged[Cdecl]<void>)p.Export(export);
        if (f != null) f();
    }

    // A plugin's export and its turn, for the calls that pass something.
    private static bool Has(RynthPlugin p, string export, out IntPtr f) { f = p.Running ? p.Export(export) : IntPtr.Zero; return f != IntPtr.Zero; }

    private void Each(string export)
    {
        foreach (var p in _plugins) if (p.Running) Call(p, export);
    }

    private void Each(string export, uint a)
    {
        foreach (var p in _plugins)
            if (Has(p, export, out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<uint, void>)f)(a);
    }

    /// <summary>Call once a frame: tells the plugins what changed, then gives each its turn.</summary>
    public void Tick()
    {
        if (_disposed) return;
        CheckWorld();
        if (!Any) return;
        var host = _game.Host;
        if (!_loggedIn && host.Player is { Name.Length: > 0 }) { _loggedIn = true; _toWelcome.AddRange(_plugins.Where(p => p.Running)); }
        // Alternate login and first tick. Already-running plugins still tick on both frames.
        // Without warm-up (tests and standalone hosts) WelcomeNext starts everyone immediately.
        bool firstTick = _waitingForFirstTick is not null;
        _waitingForFirstTick = null;
        if (!firstTick) WelcomeNext();
        StartingPlugin = firstTick || _waitingForFirstTick is not null;
        NoticeServer();

        _game.View?.BeginFrame(); // as RynthCore's Nav3D: marks last one tick, the plugins give them again
        _acts.Tick();
        if (_acts.Busy != _busy) Each((_busy = !_busy) ? "RynthPluginOnBusyCountIncremented" : "RynthPluginOnBusyCountDecremented");

        uint selected = host.MagSelected ?? 0;
        if (selected != _selected)
        {
            uint was = _selected;
            _selected = selected;
            RynthCalls.SelectionWas(was);
            foreach (var p in _plugins)
                if (Has(p, "RynthPluginOnSelectedTargetChange", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<uint, uint, void>)f)(selected, was);
        }
        var mode = host.BuffsCombatMode;
        if (mode != _mode)
        {
            var was = _mode;
            _mode = mode;
            foreach (var p in _plugins)
                if (Has(p, "RynthPluginOnCombatModeChange", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<int, int, void>)f)((int)mode, (int)was);
        }
        var open = OpenContainers();
        foreach (uint id in _open) if (!open.Contains(id)) Each("RynthPluginOnStopViewingObjectContents", id);
        foreach (uint id in open) if (!_open.Contains(id)) Each("RynthPluginOnViewObjectContents", id);
        if (!ReferenceEquals(open, _open)) (_open, _nextOpen) = (open, _open);
        uint vendor = host.MagVendor?.Guid ?? 0;
        if (vendor != _vendor)
        {
            if (_vendor != 0) Each("RynthPluginOnVendorClose", _vendor);
            _vendor = vendor;
            if (vendor != 0) Each("RynthPluginOnVendorOpen", vendor);
        }
        if (_loggedIn && host.Enchantments.Version != _spellsVersion) SpellsChanged();
        foreach (var p in _plugins)
        {
            if (!p.Running || p == _waitingForFirstTick || _toWelcome.Contains(p)) continue;
            long start = Trace is null ? 0 : Stopwatch.GetTimestamp();
            Call(p, "RynthPluginTick");
            Trace?.Invoke($"- {p.Name} tick", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        _game.View?.CommitFrame();
    }

    // The spells that came and went since the last look. Both are told by spell, as RynthCore tells them.
    private void SpellsChanged()
    {
        var now = _game.Host.Enchantments.Snapshot().Where(e => !e.Spell.IsVitae && !e.Spell.IsCooldown)
            .GroupBy(e => (uint)e.Spell.SpellId).ToDictionary(g => g.Key, g => g.MaxBy(e => e.Order)!);
        var gone = _spells.Keys.Where(s => !now.ContainsKey(s)).ToList();
        var come = now.Where(s => !_spells.TryGetValue(s.Key, out long order) || order != s.Value.Order).ToList();
        _spells = now.ToDictionary(s => s.Key, s => s.Value.Order);
        bool first = _spellsVersion < 0;
        _spellsVersion = _game.Host.Enchantments.Version;
        if (first) return; // what was already on at login isn't news
        foreach (uint spell in gone) Each("RynthPluginOnEnchantmentRemoved", spell);
        foreach (var (spell, e) in come)
            foreach (var p in _plugins)
                if (Has(p, "RynthPluginOnEnchantmentAdded", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<uint, double, void>)f)(spell, double.IsInfinity(e.Remaining) ? -1 : e.Remaining);
    }

    private void Heard(uint opcode, uint e, byte[] body)
    {
        fixed (byte* b = body)
            foreach (var p in _plugins)
                if (p.Wanted(opcode, e) && Has(p, "RynthPluginOnServerMessage", out var f))
                    using (RynthCalls.Into(p))
                        ((delegate* unmanaged[Cdecl]<uint, byte*, int, void>)f)(opcode, b, body.Length);
    }

    private void OnCombat(World.Combat.CombatNotice n)
    {
        if (n.Kind is not (World.Combat.CombatNoticeKind.YouHit or World.Combat.CombatNoticeKind.YouWereHit)) return;
        uint mine = n.Kind == World.Combat.CombatNoticeKind.YouHit ? 1u : 0;
        foreach (var p in _plugins)
            if (Has(p, "RynthPluginOnCombatDamage", out var f))
                using (RynthCalls.Into(p))
                    ((delegate* unmanaged[Cdecl]<uint, uint, uint, uint, void>)f)(n.Damage, (uint)n.DamageType, n.Critical ? 1u : 0, mine);
    }

    private HashSet<uint> OpenContainers()
    {
        try
        {
            _nextOpen.Clear();
            var ids = _game.Host.MagOpenContainers;
            for (int i = 0; i < ids.Count; i++) _nextOpen.Add(ids[i]);
            return _nextOpen;
        }
        catch (InvalidOperationException) { return _open; } // changed on the network thread mid-read: next frame
    }

    private void OnAdded(WorldObject o) => Each("RynthPluginOnCreateObject", o.Guid);
    private void OnRemoved(uint id) => Each("RynthPluginOnDeleteObject", id);
    /// <summary>An object's properties changed.</summary>
    public void ObjectChanged(uint id) => Each("RynthPluginOnUpdateObject", id);

    /// <summary>The server's notice that the player killed something.</summary>
    public void Killed(string notice)
    {
        fixed (char* t = notice)
            foreach (var p in _plugins)
                if (Has(p, "RynthPluginOnKillNotification", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<IntPtr, void>)f)((IntPtr)t);
    }

    /// <summary>Something carried, or in an open container, moved: the plugins look through these again.</summary>
    public void InventoryChanged()
    {
        if (!Any || _game.Host.PlayerGuid is not { } me) return;
        uint[] containers;
        try { containers = [me, .. _game.Host.LootItemsIn(me).Where(o => o.Details.ItemsCapacity is > 0).Select(o => o.Guid), .. _open]; }
        catch (InvalidOperationException) { return; }
        foreach (uint id in containers) Each("RynthPluginOnUpdateObjectInventory", id);
    }

    private void OnHealth(uint id, float fraction)
    {
        var creature = _game.Host.LootAppraisal(id)?.Creature;
        uint max = creature?.MaxHealth ?? 0;
        foreach (var p in _plugins)
            if (Has(p, "RynthPluginOnUpdateHealth", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<uint, float, uint, uint, void>)f)(id, fraction, (uint)MathF.Round(max * fraction), max);
    }

    /// <summary>A line for the chat window, worded as the original client words it. True: a plugin asks for it not to be shown.</summary>
    public bool ChatShown(string text, ChatMessageType type)
    {
        int eat = 0;
        fixed (char* t = text)
            foreach (var p in _plugins)
                if (Has(p, "RynthPluginOnChatWindowText", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr, void>)f)((IntPtr)t, (int)type, (IntPtr)(&eat));
        return eat != 0;
    }

    /// <summary>A line the player typed. True: a plugin took it (its own command), so it goes no further.</summary>
    public bool ChatTyped(string text)
    {
        int eat = 0;
        fixed (char* t = text)
            foreach (var p in _plugins)
                if (Has(p, "RynthPluginOnChatBarEnter", out var f)) using (RynthCalls.Into(p)) ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)f)((IntPtr)t, (IntPtr)(&eat));
        return eat != 0;
    }

    /// <summary>A chat line as the original client writes it in its window.</summary>
    public static string Wording(ChatLine line)
    {
        if (line.ToSelf) return $"You think, \"{line.Text}\"";
        bool you = line.Sender is "" or "You";
        if (line.Channel == "Tell" || line.Type is ChatMessageType.Tell or ChatMessageType.AdminTell)
            return line.Sender == "" ? line.Text : $"{line.Sender} tells you, \"{line.Text}\"";
        if (line.Type == ChatMessageType.Emote) return line.Sender == "" ? line.Text : $"{line.Sender} {line.Text}";
        if (line.Channel is { } channel) return you ? $"[{channel}] You say, \"{line.Text}\"" : $"[{channel}] {line.Sender} says, \"{line.Text}\"";
        if (line.Sender == "") return line.Text;
        return line.Type is ChatMessageType.Speech or ChatMessageType.Broadcast ? $"{line.Sender} says, \"{line.Text}\"" : $"{line.Sender}: {line.Text}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _game.Host.ObjectAdded -= OnAdded;
        _game.Host.ObjectRemoved -= OnRemoved;
        _game.Host.HealthUpdated -= OnHealth;
        _game.Host.CombatNotice -= OnCombat;
        if (_loggedIn) Each("RynthPluginOnLogout");
        Each("RynthPluginShutdown");
        _acts.Dispose();
        if (_game.Acts == _acts) _game.Acts = null;
        _game.ServerState = null;
        RynthCalls.Detach(_game);
        foreach (var p in _plugins) p.File?.Unload();
        _plugins.Clear();
        _elsewhere.Clear();
        // The table itself is left: a plugin's own thread may still hold it, and its calls now answer "no game".
    }
}
