using System.Globalization;
using System.Text.RegularExpressions;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Expressions;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>The Meta tab's settings, kept in the profile under "Meta".</summary>
public sealed class MetaSettings
{
    /// <summary>Run the loaded meta while the macro runs (VTank's EnableMeta).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Use the older LifeTank convention where a quest on cooldown returns 1.</summary>
    public bool LegacyQuestStatus { get; set; }
    /// <summary>Do what "/ub bc" on another of the player's clients on this PC passes on.</summary>
    public bool TakeBroadcasts { get; set; } = true;
    /// <summary>Where .met (and .nav) files are looked for by name.</summary>
    public string Folder { get; set; } = @"C:\Turbine\Plugins-Dev\VirindiTank";
    /// <summary>The meta file loaded, loaded again at the next login.</summary>
    public string MetaFile { get; set; } = "";
    /// <summary>Seconds between passes over the current state's rules.</summary>
    public double TickSeconds { get; set; } = 0.1;
    /// <summary>Where the player dragged the metas' windows: x and y by window name.</summary>
    public Dictionary<string, float[]> WindowPlaces { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Runs a VirindiTank meta (.met). While the macro runs and the meta is enabled, each pass checks
/// the current state's rules from the top and does the action of each whose condition holds. A rule
/// fires once each time its state is entered: "Always" does its work once and leaves the rules below
/// it to wait for their moment.
/// It doesn't take control of the macro: it switches the other modules on and off (Set VT
/// Option), loads routes (Embed Nav), sends chat and changes its own state, as VTank's meta does.
/// <list type="bullet">
/// <item>Set State ends the pass, lets every rule fire again and resets the seconds-in-state timer, even to
/// the same state (how metas repeat something); the persistent timer
/// (Seconds In State (P)) only resets when the state really changes.</item>
/// <item>Call State goes to a state and remembers where to return; Return From Call goes back.</item>
/// <item>A watchdog (if the character hasn't moved r metres in t seconds, go to state s) is
/// cleared when the state changes.</item>
/// <item>Chat, death and portal events count once: at the next pass after they happened.</item>
/// <item>"/vt" and "/ub" chat commands are carried out here; other lines are sent as typed.</item>
/// </list>
/// </summary>
public sealed partial class MetaModule : BotModule<MetaSettings>, IMacroCommandHandler
{
    private const int MaxLog = 200;

    private readonly Stack<string> _calls = new();
    private readonly List<string> _log = new();
    private readonly Dictionary<string, string> _otherOptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Regex?> _regexes = new(StringComparer.Ordinal);
    private readonly List<ChatLine> _chat = new();
    private BotContext? _ctx;
    private DateTime _stateSince, _persistSince, _nextPass;
    private bool _died, _portalEntered, _portalExited, _wasTeleporting;
    private bool _loadedFromProfile;

    // Which rules have fired since the state was entered; the entry number tells a pass that it was entered anew.
    private readonly HashSet<int> _fired = new(), _replay = new();
    private int _entry;
    private bool _wasRunning, _replaying;

    // The watchdog.
    private (string State, double Range, double Seconds)? _watchdog;
    private Position? _watchAnchor;
    private DateTime _watchSince;

    public override string Name => "Meta";
    public override MacroState State => MacroState.Idle;
    /// <summary>Below everything: it never takes control, it runs alongside in <see cref="Background"/>.</summary>
    public override int Priority => 1;
    public override bool Enabled => Settings.Enabled;

    /// <summary>The meta loaded, or null.</summary>
    public VTankMeta? Meta { get; private set; }
    /// <summary>The file it came from.</summary>
    public string MetaPath { get; private set; } = "";
    public string CurrentState { get; private set; } = VTankMeta.DefaultState;
    /// <summary>How deep in Call State the meta is.</summary>
    public int CallDepth => _calls.Count;
    /// <summary>State changes and what the meta did, newest last.</summary>
    public IReadOnlyList<string> Log => _log;
    /// <summary>The windows the meta has made (Create View); the client draws them.</summary>
    public MetaViews Views { get; } = new();

    /// <summary>
    /// A button in a meta's window was pressed: runs its expression, then goes to its state. It works
    /// with the macro stopped too (the state is where the meta starts).
    /// </summary>
    public void Press(MetaView view, MetaViewControl control)
    {
        Note($"{view.Title}: {(control.Text.Length > 0 ? control.Text : control.Name)} pressed", BotLogLevel.Action);
        if (control.Expression.Trim().Length > 0) Evaluate(control.Expression);
        if (control.State.Length > 0) SetState(control.State, "button");
        Changed?.Invoke();
    }

    private void CreateView(string name, string xml)
    {
        try
        {
            var skipped = new List<string>();
            Views.Set(MetaView.Parse(name, xml, skipped));
            Note($"Window \"{name}\" opened");
            foreach (var type in skipped) Warn($"view:{name}:{type}", $"Window \"{name}\": controls of type \"{type}\" aren't shown.");
        }
        catch (FormatException e) { Warn("view:" + name, $"Window \"{name}\" doesn't read: {e.Message}"); }
    }
    public string? WatchdogText => _watchdog is { } w ? $"\"{w.State}\" if not {w.Range:0.#} m in {w.Seconds:0.#} s" : null;
    /// <summary>The seconds in the current state.</summary>
    public double SecondsInState => _ctx is null ? 0 : (_ctx.Now - _stateSince).TotalSeconds;

    /// <summary>The expression engine (found by reflection if not set).</summary>
    public IMetaExpressions? Expressions { get; set; } = new MetaExpressionBridge();

    /// <summary>"/lt ..." lines from a meta go here (set by <see cref="MacroCommands"/>).</summary>
    public Action<string>? LifeTankCommand { get; set; }

    /// <summary>"/vt loot load name": the loot profile loader, when one is plugged in. Returns false if it couldn't.</summary>
    public Func<string, bool>? LoadLootProfile { get; set; }

    /// <summary>Raised when the meta, its state or its log changes.</summary>
    public event Action? Changed;

    // ------------------------------------------------------------------ set-up

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Engine.StateChanged += () =>
        {
            if (!ctx.Engine.Running || ctx.Engine.Paused) ResetUtilityCommands();
        };
        ctx.Host.Chat += line =>
        {
            if (!Listening) return;
            _chat.Add(line);
            if (_chat.Count > 100) _chat.RemoveRange(0, _chat.Count - 100);
        };
        ctx.Host.MagConfirmationRequested += request => { if (Listening && _dialogs.Count < 20) _dialogs.Add(request.Text); };
        ctx.Host.CombatNotice += n => { if (n.Kind == CombatNoticeKind.YouDied && Listening) _died = true; };
        if (Expressions is IMetaExpressionHost eh) eh.Attach(ctx, this);
        // "/vt loot load <profile>": the looter's VTank profile, by name from the meta folder or a full path.
        LoadLootProfile ??= (Func<string, bool>)((string name) =>
        {
            if (ctx.TryModule<AcClient.Core.Automation.Loot.LootModule>() is not { } loot) return false;
            string path = Resolve(name, ".utl");
            if (!File.Exists(path)) return false;
            loot.Settings.VTankProfilePath = path;
            loot.Settings.UseVTankProfile = true;
            Note("Loot profile: " + Path.GetFileName(path), BotLogLevel.Action);
            return true;
        });
        TryLoadProfileMeta();
    }

    public override void LoadSettings(BotProfile profile)
    {
        ResetUtilityCommands();
        base.LoadSettings(profile);
        _loadedFromProfile = false;
        if (_ctx is not null) TryLoadProfileMeta();
    }

    private void TryLoadProfileMeta()
    {
        if (_loadedFromProfile) return;
        _loadedFromProfile = true;
        if (Meta is not null && Settings.MetaFile == MetaPath) return;
        if (Settings.MetaFile.Length == 0 || !File.Exists(Settings.MetaFile))
        {
            // Another character's profile without this meta: don't carry it over.
            Meta = null;
            MetaPath = "";
            return;
        }
        try { Load(VTankMeta.Load(Settings.MetaFile), Settings.MetaFile); }
        catch (Exception e) { Note($"Couldn't load {Path.GetFileName(Settings.MetaFile)}: {e.Message}", BotLogLevel.Warning); }
    }

    private bool Listening => Meta is not null && Settings.Enabled && _ctx is { } c && c.Engine.Running && !c.Engine.Paused;

    private static IMetaExpressions? FindExpressions()
    {
        try
        {
            var type = typeof(IMetaExpressions).Assembly.GetTypes()
                .FirstOrDefault(t => !t.IsAbstract && !t.IsInterface && typeof(IMetaExpressions).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null);
            return type is null ? null : (IMetaExpressions?)Activator.CreateInstance(type);
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ loading and control

    /// <summary>Loads a meta file (a path, or a name looked for in <see cref="MetaSettings.Folder"/>).</summary>
    public VTankMeta LoadFile(string pathOrName)
    {
        string path = Resolve(pathOrName, ".met");
        var meta = VTankMeta.Load(path);
        Load(meta, path);
        return meta;
    }

    /// <summary>Makes <paramref name="meta"/> the running meta, in its Default state.</summary>
    public void Load(VTankMeta meta, string path = "")
    {
        ResetUtilityCommands();
        Meta = meta;
        MetaPath = path;
        Enter();
        if (path.Length > 0) Settings.MetaFile = path;
        _calls.Clear();
        Views.Clear();
        _chat.Clear();
        _dialogs.Clear();
        _died = _portalEntered = _portalExited = false;
        _watchdog = null;
        _warned.Clear();
        var now = _ctx?.Now ?? DateTime.UtcNow;
        CurrentState = VTankMeta.DefaultState;
        _stateSince = _persistSince = now;
        Note($"Loaded meta {meta.Name} ({meta.Rules.Count} rules, {meta.States.Count} states)", BotLogLevel.Action);
    }

    /// <summary>Forgets the meta.</summary>
    public void Unload()
    {
        ResetUtilityCommands();
        Meta = null;
        MetaPath = "";
        Settings.MetaFile = "";
        Views.Clear();
        _calls.Clear();
        _watchdog = null;
        Enter();
        Note("Meta unloaded");
    }

    /// <summary>Goes to <paramref name="state"/> (VTank's Set Meta State).</summary>
    public void SetState(string state, string why = "")
    {
        var now = _ctx?.Now ?? DateTime.UtcNow;
        bool changed = !state.Equals(CurrentState, StringComparison.Ordinal);
        Enter();
        _stateSince = now;
        if (changed)
        {
            _persistSince = now;
            _watchdog = null;
            Note($"State: {CurrentState} → {state}" + (why.Length > 0 ? $" ({why})" : ""), BotLogLevel.Action);
            CurrentState = state;
        }
        if (Meta is not null && changed && !Meta.RulesFor(state).Any()) Warn("nostate:" + state, $"The meta has no rules in state \"{state}\".");
    }

    /// <summary>A state is entered: all its rules may fire again.</summary>
    private void Enter()
    {
        _entry++;
        _fired.Clear();
        _replay.Clear();
    }

    /// <summary>
    /// The macro starts where it stopped: the state's rules may fire again, since what they set up (a
    /// route, an option) may have been changed. One that fired before keeps its place on a route it had loaded.
    /// </summary>
    private void EnterAgain(DateTime now)
    {
        var before = _fired.ToList();
        Enter();
        _replay.UnionWith(before);
        _stateSince = now;
        _watchdog = null;
    }

    private string Resolve(string pathOrName, string extension)
    {
        string name = pathOrName.Trim().Trim('"');
        if (Path.IsPathRooted(name)) return name;
        string near = MetaPath.Length > 0 ? Path.GetDirectoryName(MetaPath) ?? "" : "";
        if (VTankFolder.Find(Settings.Folder, name, extension, near) is { } found) return found.Path;
        if (!name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name += extension;
        return Path.Combine(Settings.Folder, name);
    }

    // ------------------------------------------------------------------ running

    /// <summary>For commands from chat and from other clients; the meta itself only runs with the macro.</summary>
    public override bool RunsWhenStopped => true;

    public override void Background(BotContext ctx)
    {
        _ctx = ctx;
        StepBroadcasts(ctx);
        StepDelayed(ctx);
        StepCram(ctx);
        if (!ctx.Engine.Running || ctx.Engine.Paused || ctx.Host.PlayerGuid is null)
        {
            if (!ctx.Engine.Running) _wasRunning = false;
            if (_giftsWhileStopped && ctx.Host.PlayerGuid is not null && !ctx.Engine.Running) StepGifts(ctx);
            return;
        }
        if (!_wasRunning) { _wasRunning = true; EnterAgain(ctx.Now); }
        if (_vendor != ctx.Host.MagVendor?.Guid) ClearBuyList();
        if (!Listening) CancelPreparedClick();
        StepGifts(ctx);
        StepQuests(ctx);
        bool teleporting = ctx.Host.NavTeleporting;
        if (teleporting && !_wasTeleporting) _portalEntered = true;
        if (!teleporting && _wasTeleporting) _portalExited = true;
        _wasTeleporting = teleporting;
        (Expressions as MetaExpressionBridge)?.Tick();

        if (Meta is null || !Settings.Enabled || ctx.Now < _nextPass) return;
        _nextPass = ctx.Now + TimeSpan.FromSeconds(Math.Clamp(Settings.TickSeconds, 0.02, 5));
        Pass(ctx);
    }

    /// <summary>One pass over the current state's rules (public for tests and the page's "Step").</summary>
    public void Pass(BotContext ctx)
    {
        _ctx = ctx;
        if (Meta is null) return;
        CheckWatchdog(ctx);
        try
        {
            int entry = _entry;
            foreach (var rule in Meta.RulesFor(CurrentState).ToList())
            {
                if (_fired.Contains(rule.Index)) continue;
                bool holds = Check(ctx, rule.Condition);
                if (_entry != entry) break; // an expression changed the state
                if (!holds) continue;
                _fired.Add(rule.Index);
                _replaying = _replay.Remove(rule.Index);
                Do(ctx, rule.Action);
                if (_entry != entry) break;
            }
        }
        finally
        {
            _replaying = false;
            _chat.Clear();
            _dialogs.Clear();
            _died = _portalEntered = _portalExited = false;
        }
    }

    private void CheckWatchdog(BotContext ctx)
    {
        if (_watchdog is not { } w) return;
        var here = ctx.Host.NavPosition ?? ctx.Host.Player?.Position;
        if (here is not { } p) return;
        if (_watchAnchor is not { } a || NavGeometry.Distance2D(a, p) >= w.Range)
        {
            _watchAnchor = p;
            _watchSince = ctx.Now;
            return;
        }
        if ((ctx.Now - _watchSince).TotalSeconds >= w.Seconds)
        {
            _watchdog = null;
            SetState(w.State, "watchdog");
        }
    }

    // ------------------------------------------------------------------ conditions

    /// <summary>Whether <paramref name="c"/> holds now.</summary>
    public bool Check(BotContext ctx, MetaCondition c)
    {
        var host = ctx.Host;
        switch (c.Type)
        {
            case MetaConditionType.Never: return false;
            case MetaConditionType.Always: return true;
            case MetaConditionType.All: return c.Children.All(x => Check(ctx, x));
            case MetaConditionType.Any: return c.Children.Any(x => Check(ctx, x));
            case MetaConditionType.Not: return c.Children.Count > 0 && !Check(ctx, c.Children[0]);
            case MetaConditionType.ChatMatch:
                return Regex(c.Pattern) is { } chatRegex && _chat.Any(l => ChatTexts(l, host.Player?.Name).Any(t => chatRegex.IsMatch(t)));
            case MetaConditionType.ChatMessageCapture: return Capture(c);
            case MetaConditionType.MainPackSlotsLE: return MainPackSlots(host) <= c.Value;
            case MetaConditionType.SecondsInStateGE: return (ctx.Now - _stateSince).TotalSeconds >= c.Value;
            case MetaConditionType.SecondsInStatePersistGE: return (ctx.Now - _persistSince).TotalSeconds >= c.Value;
            case MetaConditionType.NavrouteEmpty: return ctx.TryModule<NavModule>()?.RouteDone ?? true;
            case MetaConditionType.CharacterDeath: return _died;
            case MetaConditionType.AnyVendorOpen: return host.MetaVendorOpen;
            case MetaConditionType.VendorClosed: return !host.MetaVendorOpen;
            case MetaConditionType.InventoryItemCountLE: return ItemCount(host, c.Name) <= c.Count;
            case MetaConditionType.InventoryItemCountGE: return ItemCount(host, c.Name) >= c.Count;
            case MetaConditionType.MonsterNameCountWithinDistance:
                return Regex(c.Name) is { } nameRegex && Monsters(ctx, c.Range).Count(o => nameRegex.IsMatch(o.Name)) >= c.Count;
            case MetaConditionType.MonsterPriorityCountWithinDistance:
            {
                var targets = ctx.TryModule<CombatModule>()?.Targets;
                return Monsters(ctx, c.Range).Count(o => (targets?.Priority(o) ?? 0) >= c.Priority) >= c.Count;
            }
            case MetaConditionType.NeedToBuff:
                return ctx.Engine.Modules.OfType<IRebuffTimer>().Any(t => t.NextRebuffIn is { } n && n <= TimeSpan.Zero);
            case MetaConditionType.NoMonstersWithinDistance: return !Monsters(ctx, c.Range).Any();
            case MetaConditionType.LandBlockE: return Cell(host) is { } lb && (lb & 0xFFFF0000u) == (unchecked((uint)c.Value) & 0xFFFF0000u);
            case MetaConditionType.LandCellE: return Cell(host) is { } cell && cell == unchecked((uint)c.Value);
            case MetaConditionType.PortalspaceEnter: return _portalEntered;
            case MetaConditionType.PortalspaceExit: return _portalExited;
            case MetaConditionType.TimeLeftOnSpellGE:
            {
                var left = host.Enchantments.Snapshot().Where(e => e.Spell.SpellId == c.SpellId).Select(e => e.Remaining).DefaultIfEmpty(0).Max();
                return left >= c.Seconds;
            }
            case MetaConditionType.BurdenPercentGE: return BurdenPercent(host) >= c.Value;
            case MetaConditionType.DistAnyRoutePtGE:
            {
                var route = ctx.TryModule<NavModule>()?.Route;
                if (route is null || route.Count == 0 || (host.NavPosition ?? host.Player?.Position) is not { } me) return true;
                return route.Waypoints.Min(w => NavGeometry.Distance2D(me, w.Position)) >= c.Distance;
            }
            case MetaConditionType.Expression:
                if (Expressions is not { } ex) { Warn("noexpr", "No expression engine: expression conditions are false."); return false; }
                try { return ex.IsTrue(ex.Evaluate(c.Expression)); }
                catch (Exception e) { Warn("expr:" + c.Expression, $"Expression \"{c.Expression}\" failed: {e.Message}"); return false; }
            case MetaConditionType.ClientDialogPopup: return DialogShown(c);
            default:
                Warn("c" + (int)c.Type, $"Unknown condition type {(int)c.Type} (false).");
                return false;
        }
    }

    /// <summary>
    /// Chat Message Capture: the first chat line since the last pass that matches (in the chosen
    /// colours) sets a variable capturegroup_&lt;name&gt; for each named group, as UtilityBelt does.
    /// </summary>
    private bool Capture(MetaCondition c)
    {
        if (Regex(c.Pattern) is not { } regex) return false;
        var colors = c.Colors.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, out int n) ? n : -1).Where(n => n >= 0).ToHashSet();
        foreach (var line in _chat)
        {
            if (colors.Count > 0 && !colors.Contains((int)line.Type)) continue;
            foreach (var text in ChatTexts(line, _ctx?.Host.Player?.Name))
            {
                var m = regex.Match(text);
                if (!m.Success) continue;
                foreach (var name in regex.GetGroupNames())
                    if (!int.TryParse(name, out _)) SetVariable("capturegroup_" + name, m.Groups[name].Value);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The texts a chat line is matched against: as the game's chat window shows it ("You say," for one's
    /// own lines, "You think," for a tell to oneself), as plugins get it (a player's name inside a
    /// &lt;Tell:IIDString&gt; link), then the bare text.
    /// </summary>
    public static IEnumerable<string> ChatTexts(ChatLine line, string? me = null)
    {
        bool tell = line.Type == ChatMessageType.Tell || line.Channel == "Tell";
        string channel = line.Channel is { } ch && ch != "Tell" ? $"[{ch}] " : "";
        bool mine = line.Sender == "You" || (line.Sender != "" && line.Sender == me);
        if (line.Type == ChatMessageType.Emote && line.Sender != "") yield return $"{line.Sender} {line.Text}";
        else if (mine || (line.Sender == "" && channel != "")) yield return channel + (tell ? "You think, " : "You say, ") + $"\"{line.Text}\"";
        else if (line.Sender != "")
        {
            string said = (tell ? " tells you, " : " says, ") + $"\"{line.Text}\"";
            yield return channel + line.Sender + said;
            if (channel != "" || (line.SenderGuid ?? 0) >> 28 == 5) // a player
                yield return $"{channel}<Tell:IIDString:{line.SenderGuid ?? 0}:{line.Sender}>{line.Sender}<\\Tell>{said}";
        }
        yield return line.Text;
    }

    private Regex? Regex(string pattern)
    {
        if (_regexes.TryGetValue(pattern, out var r)) return r;
        try { r = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)); }
        catch (ArgumentException e) { Warn("re:" + pattern, $"Bad pattern \"{pattern}\": {e.Message}"); r = null; }
        return _regexes[pattern] = r;
    }

    private static uint? Cell(IBotHost host) => (host.NavPosition ?? host.Player?.Position)?.Cell;

    private static IEnumerable<WorldObject> Monsters(BotContext ctx, double range)
    {
        var host = ctx.Host;
        if ((host.NavPosition ?? host.Player?.Position) is not { } me) return Enumerable.Empty<WorldObject>();
        return host.Objects.Where(o => Targeting.IsMonster(o, host.PlayerGuid) && o.Position is { } p && NavGeometry.Distance2D(me, p) <= range).ToList();
    }

    /// <summary>Items whose name is exactly <paramref name="name"/> (case ignored), stacks counted in full.</summary>
    public static int ItemCount(IBotHost host, string name) =>
        CarriedItems.All(host).Where(o => o.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).Sum(o => Math.Max(1, o.Details.StackSize ?? 1));

    /// <summary>Free slots in the main pack (102 when the pack's size isn't known).</summary>
    public static int MainPackSlots(IBotHost host)
    {
        if (host.PlayerGuid is not { } me) return 0;
        int capacity = host.Player?.Details.ItemsCapacity is { } cap and > 0 ? cap : 102;
        int used = host.Objects.Count(o => o.ContainerId == me && o.WielderId == 0 && (o.Details.ItemsCapacity ?? 0) == 0);
        return Math.Max(0, capacity - used);
    }

    /// <summary>Burden carried as a percent of what the character can carry.</summary>
    public static double BurdenPercent(IBotHost host)
    {
        double capacity = host.BurdenCapacity;
        if (capacity <= 0) return 0;
        return CarriedItems.All(host).Sum(o => o.Details.Burden ?? 0) * 100.0 / capacity;
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Does <paramref name="a"/>.</summary>
    public void Do(BotContext ctx, MetaAction a)
    {
        switch (a.Type)
        {
            case MetaActionType.None: break;
            case MetaActionType.SetState: SetState(a.State); break;
            case MetaActionType.ChatCommand: Command(ctx, a.Text); break;
            case MetaActionType.All: foreach (var child in a.Children) Do(ctx, child); break;
            case MetaActionType.EmbedNav:
                if (a.Nav is { } nav) LoadRoute(ctx, nav.Name, nav.Route);
                break;
            case MetaActionType.CallState:
                _calls.Push(a.ReturnState);
                SetState(a.State, "call");
                break;
            case MetaActionType.ReturnFromCall:
                if (_calls.Count == 0) { Warn("ret:" + CurrentState, "Return From Call with no call to return from."); break; }
                SetState(_calls.Pop(), "return");
                break;
            case MetaActionType.ExpressionAct:
                Evaluate(a.Expression);
                break;
            case MetaActionType.ChatWithExpression:
                if (Evaluate(a.Expression) is { } said && Text(said) is { Length: > 0 } line) Command(ctx, line);
                break;
            case MetaActionType.WatchdogSet:
                var w = (a.State, a.Range, a.Seconds);
                if (_watchdog != w)
                {
                    _watchdog = w;
                    _watchAnchor = null;
                    _watchSince = ctx.Now;
                }
                break;
            case MetaActionType.WatchdogClear: _watchdog = null; break;
            case MetaActionType.GetVTOption:
                SetVariable(a.Value, GetOption(ctx, a.Option) ?? "");
                break;
            case MetaActionType.SetVTOption: SetOption(ctx, a.Option, a.Value); break;
            case MetaActionType.CreateView: CreateView(a.ViewName, a.ViewXml); break;
            case MetaActionType.DestroyView:
                if (Views.Remove(a.ViewName)) Note($"Window \"{a.ViewName}\" closed");
                break;
            case MetaActionType.DestroyAllViews: Views.Clear(); break;
            default: Warn("a" + (int)a.Type, $"Unknown action type {(int)a.Type} (skipped)."); break;
        }
    }

    private void LoadRoute(BotContext ctx, string name, VTankNav route)
    {
        if (route.Type == VTankNavType.Follow)
        {
            ctx.TryModule<FollowNavModule>()?.SetFollow(ctx, route.FollowName);
            Note($"Route {name}: follow {route.FollowName}");
            return;
        }
        if (ctx.TryModule<NavModule>() is not { } nav) return;
        var navRoute = route.ToNavRoute(name, out var type);
        if (_replaying && navRoute.Count > 0 && nav.Route.Name == navRoute.Name && nav.Route.Count == navRoute.Count)
        {
            nav.SetEnableNav(true); // the macro was stopped on this route: walk on
            return;
        }
        bool had = nav.Route.Count > 0;
        nav.Settings.NavType = type;
        nav.SetRoute(navRoute);
        if (navRoute.Count == 0) { if (had) Note("Route cleared"); return; }
        nav.SetEnableNav(true);
        Note($"Route {name} loaded ({navRoute.Count} points, {type})");
    }

    private object? Evaluate(string expression)
    {
        if (Expressions is not { } ex) { Warn("noexpr", "No expression engine: expression actions are skipped."); return null; }
        try { return ex.Evaluate(expression); }
        catch (Exception e) { Warn("expr:" + expression, $"Expression \"{expression}\" failed: {e.Message}"); return null; }
    }

    private static string Text(object value) => value switch
    {
        string s => s,
        double d => d.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>Sets an expression variable (capture groups, Get VT Option).</summary>
    public void SetVariable(string name, object value)
    {
        if (name.Length == 0) return;
        if (Expressions is IMetaVariables vars) { vars.SetVariable(name, value); return; }
        if (Expressions is null) { Warn("novars", "No expression engine: variables aren't kept."); return; }
        string text = Text(value).Replace("`", "\\`");
        Evaluate($"setvar[{name},`{text}`]");
    }

    // ------------------------------------------------------------------ options

    /// <summary>A VTank option's value: LifeTank's setting where there is one, else what a meta last set.</summary>
    public string? GetOption(BotContext ctx, string name) =>
        MetaOptions.Get(ctx, name) ?? (_otherOptions.TryGetValue(name, out var v) ? v : null);

    public bool SetOption(BotContext ctx, string name, string value)
    {
        if (MetaOptions.Set(ctx, name, value)) return true;
        if (MetaOptions.IsSupported(name))
        {
            Warn("invalid:" + name.ToLowerInvariant(), $"Cannot apply VTank option {name} = {value}. Check value and module availability.");
            return false;
        }
        _otherOptions[name] = value;
        Warn("opt:" + name.ToLowerInvariant(), $"VTank option {name} isn't in LifeTank: kept, not used.");
        return true;
    }

    // ------------------------------------------------------------------ chat commands

    /// <summary>A chat line from the meta: "/vt" and "/ub" commands here, "/lt" to LifeTank, the rest sent as typed.</summary>
    public void Command(BotContext ctx, string line)
    {
        line = line.Trim();
        if (line.Length == 0) return;
        // "/ub use A on B", "/mt use", "/vt nav load", "/vt start|stop": the same handling as route chat waypoints.
        if (VTankChatCommands.TryRun(ctx, line, l => Note(l, BotLogLevel.Action))) return;
        if (Verb(line, "/vt", out var vt)) { Vt(ctx, vt); return; }
        if (Verb(line, "/ub", out var ub) || Verb(line, "/utilitybelt", out ub)) { Ub(ctx, ub); return; }
        if (Verb(line, "/lt", out var lt) || Verb(line, "/lifetank", out lt))
        {
            if (LifeTankCommand is { } run) run(lt); else Warn("lt", "No LifeTank command line to run \"/lt\" with.");
            return;
        }
        if (AcClient.Core.World.Quests.QuestStampFilter.IsRequest(line)) { RefreshQuests(ctx); return; }
        if (!ctx.Host.MetaChat(line)) Warn("chat:" + line.Split(' ')[0].ToLowerInvariant(), $"Can't send \"{line}\" from a meta.");
    }

    private static bool Verb(string line, string verb, out string rest)
    {
        rest = "";
        if (!line.StartsWith(verb, StringComparison.OrdinalIgnoreCase)) return false;
        if (line.Length > verb.Length && !char.IsWhiteSpace(line[verb.Length])) return false;
        rest = line[verb.Length..].Trim();
        return true;
    }

    private static (string Verb, string Tail) Split(string text)
    {
        int space = text.IndexOf(' ');
        return space < 0 ? (text.ToLowerInvariant(), "") : (text[..space].ToLowerInvariant(), text[(space + 1)..].Trim());
    }

    /// <summary>VirindiTank's chat commands ("/vt ...").</summary>
    public void Vt(BotContext ctx, string text)
    {
        var (verb, rest) = Split(text);
        var (sub, arg) = Split(rest);
        switch (verb)
        {
            case "opt" or "option":
            {
                var (name, value) = Split(arg);
                name = arg.Split(' ', 2)[0];
                if (sub == "list")
                {
                    var matches = MetaOptions.Supported.Where(k => k.Contains(arg, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(k => k).Select(k => $"{k}={MetaOptions.Get(ctx, k) ?? "unavailable"}").ToArray();
                    if (matches.Length == 0) Reply(ctx, "No matching options.");
                    foreach (var group in matches.Chunk(5)) Reply(ctx, string.Join(", ", group));
                }
                else if (sub == "set") SetOption(ctx, name, value);
                else if (sub == "get") Reply(ctx, $"{name} = {GetOption(ctx, name) ?? "(not set)"}");
                else if (sub == "toggle") SetOption(ctx, name, MetaOptions.ParseBool(GetOption(ctx, name) ?? "false") == true ? "false" : "true");
                else Warn("vt:opt:" + sub, $"Unknown \"/vt opt {sub}\".");
                break;
            }
            case "echo": Reply(ctx, rest); break;
            case "setmetastate": SetState(rest, "/vt setmetastate"); break;
            case "settings" when sub is "load" or "loadchar":
                try { Note(VTankCharacterProfile.Load(Resolve(arg, ".usd")).Apply(ctx).Summary); }
                catch (Exception e) { Note($"Couldn't load settings {arg}: {e.Message}", BotLogLevel.Warning); }
                break;
            case "meta" when sub == "load":
                try { LoadFile(arg); }
                catch (Exception e) { Note($"Couldn't load meta {arg}: {e.Message}", BotLogLevel.Warning); }
                break;
            case "nav" when sub == "load":
                try
                {
                    string path = Resolve(arg, ".nav");
                    LoadRoute(ctx, Path.GetFileNameWithoutExtension(path), VTankNav.Parse(File.ReadAllBytes(path)));
                }
                catch (Exception e) { Note($"Couldn't load route {arg}: {e.Message}", BotLogLevel.Warning); }
                break;
            case "nav" when sub == "clear":
                ctx.TryModule<NavModule>()?.ClearRoute();
                break;
            case "loot" or "looting" when sub == "load":
                if (LoadLootProfile is null) Warn("vt:loot", "No loot profile loader: \"/vt loot load\" is skipped.");
                else if (!LoadLootProfile(arg)) Note($"Couldn't load loot profile {arg}", BotLogLevel.Warning);
                break;
            case "forcebuff": ctx.TryModule<RebuffModule>()?.ForceRebuff(); break;
            case "cancelforcebuff" or "cancelbuff": ctx.TryModule<RebuffModule>()?.CancelForce(); break;
            case "setattackbar":
                if (double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out double power) && ctx.TryModule<CombatModule>()?.Settings is { } combat)
                {
                    combat.AutoAttackPower = false;
                    combat.AttackPower = (float)Math.Clamp(power, 0, 1);
                }
                else Note($"/vt setattackbar needs a number from 0 to 1, not \"{rest}\".", BotLogLevel.Warning);
                break;
            case "addnavpt":
                AddNavPoint(ctx, verb, rest, NavWaypointKind.Point);
                break;
            case "start": ctx.Engine.Start(); break;
            case "stop": ctx.Engine.Stop(); break;
            case "mexec": Evaluate(rest); break;
            // "/vt jump 330 false 500": as a route's jump waypoint does it, forward unless shift is held.
            case "jump" or "jumps" when VTankChatCommands.TryParseJump($"/vt {verb} {rest}", out var vt):
                ctx.TryModule<JumpModule>()?.Jump(ctx, new JumpOrder(vt.Heading, Math.Clamp(vt.Milliseconds, 0, 1000), vt.Shift ? 0 : 1));
                break;
            case var _ when verb.StartsWith("jump"): Jump(ctx, verb, rest); break;
            default:
                if (!MoreVt(ctx, verb, rest)) Warn("vt:" + verb, $"\"/vt {verb}\" isn't supported (skipped)."); break;
        }
    }

    private void Jump(BotContext ctx, string verb, string rest)
    {
        if (JumpOrder.Parse(verb, rest, out string error) is { } order) ctx.TryModule<JumpModule>()?.Jump(ctx, order);
        else Note($"\"{verb} {rest}\": {error}", BotLogLevel.Warning);
    }

    /// <summary>UtilityBelt's chat commands ("/ub ...") that metas use most.</summary>
    public void Ub(BotContext ctx, string text)
    {
        var (verb, rest) = Split(text);
        if (VTankChatCommands.TryUtilityUse(ctx, verb, rest, l => Note(l, BotLogLevel.Action))) return;
        switch (verb)
        {
            case "mexec": Evaluate(rest); break;
            case "opt":
            {
                var (sub, arg) = Split(rest);
                var (_, value) = Split(arg);
                string name = arg.Split(' ', 2)[0];
                if (sub == "set") SetUbOption(ctx, name, value);
                else if (sub == "get") Reply(ctx, $"{name} = {GetUbOption(name) ?? "(not set)"}");
                else if (sub == "toggle" && name.Length > 0) SetUbOption(ctx, name, MetaOptions.ParseBool(GetUbOption(name) ?? "false") == true ? "False" : "True");
                else if (sub == "list") ListUbOptions(ctx);
                break;
            }
            case "select" or "selectp" or "selecti" or "selectip" or "selectl" or "selectlp":
            {
                var item = VTankChatCommands.Find(ctx.Host, rest, !verb.StartsWith("selectl"), !verb.StartsWith("selecti"), verb.EndsWith('p'));
                if (item is null || !ctx.Host.ExprSelect(item.Guid))
                    Note($"Couldn't select \"{rest}\".", BotLogLevel.Warning);
                break;
            }
            case "give" or "givep" or "givepp" or "givei" or "giveip":
                Give(ctx, rest, text.TrimStart().Split(' ', 2)[0][4..]); // p and P differ
                break;
            case "portal": UsePortal(ctx, rest); break;
            case "myquests": RefreshQuests(ctx); break;
            case "vendor": Vendor(ctx, rest); break;
            case "prepclick": PrepareClick(ctx, rest); break;
            case "autosalvage" or "ig" or "igp" or "autovendor":
                if (ctx.TryModule<UtilityItemsModule>() is { } items) items.Command(ctx, verb, rest);
                else Warn("items:" + verb, $"/ub {verb} needs the item commands module.");
                break;
            case "bc": Broadcast(ctx, rest); break;
            case "listpvars": ListKeptVariables(ctx); break;
            case "clearbugged":
                // Nothing to clear: Virindi drops an object as soon as the server removes it.
                Warn("clearbugged", "/ub clearbugged isn't needed in Virindi (skipped).");
                break;
            case "loot" when Split(rest) is ("load", var profile): Vt(ctx, "loot load " + profile); break;
            case "follow": Follow(ctx, rest); break;
            case "playeroption":
            {
                var (option, on) = Split(rest);
                if (MetaOptions.ParseBool(on) is not { } flag || !ctx.Host.MetaPlayerOption(option, flag))
                    Warn("playeroption:" + option, $"/ub playeroption {option} isn't available here (skipped).");
                break;
            }
            case "fellow" when rest.Equals("quit", StringComparison.OrdinalIgnoreCase):
                ctx.Host.MagFellowQuit(disband: false);
                break;
            case "face" or "combatstate" or "fellow" or "logout" or "quit" or "autostack":
                if (ctx.TryModule<MagTools.Commands.MagCommandsModule>() is { } mag)
                    mag.Run(ctx, verb == "autostack" ? "autopack stack" : text, line => Note(line));
                else Warn("mag:" + verb, $"/ub {verb} needs the Mag-Tools commands module.");
                break;
            case var _ when verb.StartsWith("jump"): Jump(ctx, verb, rest); break;
            default:
                if (!MoreUb(ctx, verb, rest)) Warn("ub:" + verb, $"\"/ub {verb}\" isn't supported (skipped)."); break;
        }
    }

    /// <summary>"/ub follow &lt;name&gt;": run after a player; with no name, the one selected.</summary>
    private void Follow(BotContext ctx, string name)
    {
        if (name.Length == 0 && ctx.Host.ExprSelected is { } id && ctx.Host.Find(id) is { } chosen) name = chosen.Name;
        if (name.Length == 0) { Note("/ub follow: nobody to follow.", BotLogLevel.Warning); return; }
        ctx.TryModule<FollowNavModule>()?.SetFollow(ctx, name);
    }

    public string? GetUbOption(string name) => _otherOptions.TryGetValue("ub:" + name, out var v) ? v : null;

    /// <summary>
    /// A UtilityBelt option: its looter's switches are LifeTank's looting, chest looting and salvaging;
    /// fixes to VirindiTank itself and what LifeTank always does need nothing here.
    /// </summary>
    public bool SetUbOption(BotContext ctx, string name, string value)
    {
        _otherOptions["ub:" + name] = value;
        bool on = MetaOptions.ParseBool(value) == true;
        switch (name.ToLowerInvariant())
        {
            case "looter.enablechests":
                if (ctx.TryModule<MagTools.Items.ContainerLooterModule>() is { } chests) chests.ChestsForMeta = on;
                break;
            case "looter.autosalvageafterlooting":
                if (ctx.TryModule<AcClient.Core.Automation.Loot.SalvageModule>() is { } salvage) salvage.Settings.EnableSalvage = on;
                break;
            case "looter.enabled" or "vtank.fixportalloops" or "vtank.patchexpressionengine" or "vtank.vitalsharing"
                or "autovendor.enabled" or "autovendor.think": break;
            case "inventorymanager.treatstackassingleitem" when !on: break;
            default: Warn("ubopt:" + name.ToLowerInvariant(), $"UtilityBelt option {name}: kept, not used."); break;
        }
        return true;
    }

    /// <summary>The nearest object called <paramref name="name"/>: in the world, carried, or either.</summary>
    public static WorldObject? FindByName(IBotHost host, string name, bool partial, bool? inventory)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        var me = host.NavPosition ?? host.Player?.Position;
        var carried = inventory == false ? new HashSet<uint>() : CarriedItems.All(host).Select(o => o.Guid).ToHashSet();
        bool Named(WorldObject o) => partial ? o.Name.Contains(name, StringComparison.OrdinalIgnoreCase) : o.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        return host.Objects
            .Where(o => o.Guid != host.PlayerGuid && Named(o) && (inventory == true ? carried.Contains(o.Guid) : inventory == false ? o.IsInWorld : o.IsInWorld || carried.Contains(o.Guid)))
            .OrderBy(o => carried.Contains(o.Guid) ? 0 : me is { } m && o.Position is { } p ? NavGeometry.Distance2D(m, p) : float.MaxValue)
            .FirstOrDefault();
    }

    private void Reply(BotContext ctx, string text) => ctx.Host.Notify("[Meta] " + text);

    // ------------------------------------------------------------------ "/lt meta"

    public IEnumerable<string> CommandHelp => new[]
    {
        "meta load <name> | start | stop | state <name> | status : the VirindiTank meta",
        "vt <command> : a VirindiTank command (opt set|get, setmetastate, nav load, meta load, echo)",
    };

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        string rest = string.Join(' ', args);
        switch (verb)
        {
            case "vt": Vt(ctx, rest); return true;
            case "ub": Ub(ctx, rest); return true;
            case "meta":
            {
                var (sub, arg) = Split(rest);
                switch (sub)
                {
                    case "load":
                        try { var m = LoadFile(arg); reply($"Loaded meta {m.Name}."); }
                        catch (Exception e) { reply($"Couldn't load meta {arg}: {e.Message}"); }
                        break;
                    case "start" or "on": Settings.Enabled = true; reply("Meta on."); Changed?.Invoke(); break;
                    case "stop" or "off": Settings.Enabled = false; reply("Meta off."); Changed?.Invoke(); break;
                    case "state" when arg.Length > 0: SetState(arg, "/lt meta state"); break;
                    default:
                        reply(Meta is null ? "No meta loaded." : $"Meta {Meta.Name}: state {CurrentState}{(Settings.Enabled ? "" : " (off)")}");
                        break;
                }
                return true;
            }
            default: return false;
        }
    }

    // ------------------------------------------------------------------ log

    private void Note(string text, BotLogLevel level = BotLogLevel.Info)
    {
        _log.Add($"{(_ctx?.Now ?? DateTime.UtcNow):HH:mm:ss} {text}");
        if (_log.Count > MaxLog) _log.RemoveRange(0, _log.Count - MaxLog);
        _ctx?.Log(this, text, level);
        Changed?.Invoke();
    }

    private void Warn(string key, string text)
    {
        if (_warned.Add(key)) Note(text, BotLogLevel.Warning);
    }
}
