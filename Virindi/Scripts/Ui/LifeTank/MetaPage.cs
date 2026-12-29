using System.Text;
using AcClient.Core.Automation.VTank.Meta;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The Meta page: VirindiTank metas (.met). Pick a folder and a meta, load it, turn it on or
/// off, and watch it run: its current state, that state's rules (condition → action) and a log
/// of state changes and what the meta did.
/// </summary>
public partial class MetaPage : LifeTankPage
{
    public override string Title => "Meta";
    public override int Order => 55;

    private MetaModule _meta = null!;
    private LineEdit _folder = null!, _filter = null!;
    private MenuTable _files = null!, _rules = null!, _log = null!;
    private CheckBox _enabled = null!;
    private Label _status = null!, _rulesTitle = null!;
    private MenuChoice _states = null!;
    private List<string> _paths = new();
    private string _shownState = "", _shownMeta = "";
    private int _shownLog = -1;
    private string _shownLast = "";
    private VTankMeta? _shownFor;

    protected override void Build(Control content)
    {
        _meta = Engine.Module<MetaModule>();
        if (_meta.Meta is null && OS.GetCmdlineUserArgs().Contains("--lifetank-preview")) _meta.Load(SampleMeta(), "");

        var columns = new HBoxContainer();
        columns.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        columns.AddThemeConstantOverride("separation", 24);
        content.AddChild(columns);

        // ---------------------------------------------------------------- left: files and control
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(300, 0) };
        left.AddThemeConstantOverride("separation", 8);
        columns.AddChild(left);

        left.AddChild(MenuKit.Heading("Metas"));
        left.AddChild(_folder = MenuKit.Field("VirindiTank folder"));
        _folder.Text = _meta.Settings.Folder;
        _folder.TooltipText = "Where .met and .nav files are found (press Enter to look again)";
        _folder.TextSubmitted += t => { _meta.Settings.Folder = t.Trim(); Changed(); RefreshFiles(); };
        left.AddChild(_filter = MenuKit.Field("Filter"));
        _filter.TextChanged += _ => RefreshFiles();
        _files = new MenuTable(false, ("File", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill };
        left.AddChild(_files);
        var load = Row(left);
        load.AddChild(MenuKit.Button("Load", LoadSelected, min: 90));
        load.AddChild(MenuKit.Button("Reload", Reload, min: 90));
        load.AddChild(MenuKit.Button("Unload", () => { _meta.Unload(); Changed(); Refresh(); }, min: 90));

        left.AddChild(MenuKit.Heading("Run"));
        left.AddChild(_enabled = MenuKit.Check("Run the meta while the macro runs", _meta.Settings.Enabled, on => { _meta.Settings.Enabled = on; Changed(); }));
        var legacy = MenuKit.Check("Legacy quest status", _meta.Settings.LegacyQuestStatus,
            on => { _meta.Settings.LegacyQuestStatus = on; Changed(); });
        legacy.TooltipText = "Off: getqueststatus returns 1 when ready. On: use older LifeTank rules where 1 means on cooldown or flagged.";
        left.AddChild(legacy);
        var linked = MenuKit.Check("Take /ub bc from my other clients", _meta.Settings.TakeBroadcasts,
            on => { _meta.Settings.TakeBroadcasts = on; Changed(); });
        linked.TooltipText = "Type /ub bc /command on one client and your other Virindi clients on this PC do it too. Off: this character ignores them.";
        left.AddChild(linked);
        var run = Row(left);
        run.AddChild(MenuKit.Button("Start", Start, min: 90));
        run.AddChild(MenuKit.Button("Stop", () => { _meta.Settings.Enabled = false; Changed(); Refresh(); }, min: 90));
        run.AddChild(MenuKit.Button("Step", () => { _meta.Pass(Engine.Context); Refresh(); }, min: 90));
        left.AddChild(_status = MenuKit.Text("", MenuKit.Gold));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(300, 0);

        // ---------------------------------------------------------------- right: rules and log
        var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 8);
        columns.AddChild(right);
        right.AddChild(MenuKit.Heading("State"));
        var stateRow = Row(right);
        _states = new MenuChoice("Current state", [], 0, 240);
        _states.Drop.ItemSelected += i =>
        {
            if (_meta.Meta is { } m && i >= 0 && i < m.States.Count) { _meta.SetState(m.States[(int)i], "set by hand"); Refresh(); }
        };
        _states.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        stateRow.AddChild(_states);
        right.AddChild(_rulesTitle = MenuKit.Text("", MenuKit.Muted));
        _rules = new MenuTable(("Condition", 250), ("Action", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.4f };
        right.AddChild(_rules);
        right.AddChild(MenuKit.Heading("Log"));
        _log = new MenuTable(false, ("Line", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill };
        right.AddChild(_log);

        _shownFor = null;
        _shownLog = -1;
        RefreshFiles();
        Refresh();
    }

    // ------------------------------------------------------------------ actions

    private void LoadSelected()
    {
        if (_files.SelectedTag is not int i || i < 0 || i >= _paths.Count) { Driver.Host.Notify("Pick a meta first."); return; }
        Load(_paths[i]);
    }

    private void Reload()
    {
        if (_meta.MetaPath.Length > 0) Load(_meta.MetaPath);
        RefreshFiles();
    }

    private void Load(string path)
    {
        try { _meta.LoadFile(path); }
        catch (Exception e) { Engine.Log("Meta", $"Couldn't load {System.IO.Path.GetFileName(path)}: {e.Message}", AcClient.Core.Automation.BotLogLevel.Warning); }
        Changed();
        Refresh();
    }

    private void Start()
    {
        _meta.Settings.Enabled = true;
        if (!Engine.Running) Engine.Start(); else if (Engine.Paused) Engine.Resume();
        Changed();
        Refresh();
    }

    // ------------------------------------------------------------------ refresh

    private void RefreshFiles()
    {
        _files.Clear();
        _paths = new();
        string folder = _meta.Settings.Folder;
        try
        {
            if (System.IO.Directory.Exists(folder))
                _paths = System.IO.Directory.EnumerateFiles(folder, "*.met")
                    .Where(p => _filter.Text.Trim() is var f && (f.Length == 0 || System.IO.Path.GetFileName(p).Contains(f, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(p => System.IO.Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception) { _paths = new(); }
        for (int i = 0; i < _paths.Count; i++)
        {
            bool loaded = _paths[i].Equals(_meta.MetaPath, StringComparison.OrdinalIgnoreCase);
            _files.Add(i, (System.IO.Path.GetFileNameWithoutExtension(_paths[i]), loaded ? MenuKit.Value : null));
        }
        if (_paths.Count == 0) _files.Add(null, (System.IO.Directory.Exists(folder) ? "No .met files here" : "Folder not found", MenuKit.Muted));
    }

    public override void Refresh()
    {
        _enabled.SetPressedNoSignal(_meta.Settings.Enabled);
        _status.Text = Status();
        var meta = _meta.Meta;

        if (meta != _shownFor)
        {
            _shownFor = meta;
            var drop = _states.Drop;
            drop.Clear();
            if (meta is not null) foreach (var s in meta.States) drop.AddItem($"{s} ({meta.RulesFor(s).Count()})");
            drop.Disabled = meta is null;
            _shownState = "";
            _shownMeta = meta?.Name ?? "";
            RefreshFiles();
        }
        if (meta is not null && _shownState != _meta.CurrentState)
        {
            _shownState = _meta.CurrentState;
            var states = meta.States;
            int at = -1;
            for (int i = 0; i < states.Count; i++) if (states[i] == _shownState) at = i;
            _states.Drop.Selected = at;
            if (at < 0) _states.Drop.Text = _shownState + " (no rules)";
            _rules.Clear();
            var rules = meta.RulesFor(_shownState).ToList();
            _rulesTitle.Text = $"{rules.Count} rule{(rules.Count == 1 ? "" : "s")} in \"{_shownState}\": the first whose condition holds is done";
            foreach (var r in rules) _rules.Add(r.Index, (r.Condition.ToString(), null), (r.Action.ToString(), MenuKit.Muted));
        }
        else if (meta is null && _shownState != "-")
        {
            _shownState = "-";
            _rules.Clear();
            _rulesTitle.Text = "No meta loaded";
        }

        var log = _meta.Log;
        string last = log.Count > 0 ? log[^1] : "";
        if (log.Count != _shownLog || last != _shownLast)
        {
            _shownLog = log.Count;
            _shownLast = last;
            _log.Clear();
            foreach (var line in log.Skip(Math.Max(0, log.Count - 60))) _log.Add(null, (line, line.Contains("→") ? MenuKit.Gold : null));
            _log.Scroll.ScrollVertical = int.MaxValue;
        }
    }

    private string Status()
    {
        if (_meta.Meta is not { } m) return "No meta loaded. Pick one and press Load.";
        var sb = new StringBuilder();
        sb.Append($"{m.Name}: {m.Rules.Count} rules, {m.States.Count} states. ");
        if (!_meta.Settings.Enabled) sb.Append("Meta off.");
        else if (!Engine.Running) sb.Append("Start the macro to run it.");
        else if (Engine.Paused) sb.Append("Macro paused.");
        else sb.Append($"In \"{_meta.CurrentState}\" for {_meta.SecondsInState:0} s.");
        if (_meta.CallDepth > 0) sb.Append($" Calls: {_meta.CallDepth}.");
        if (_meta.WatchdogText is { } w) sb.Append($" Watchdog: {w}.");
        if (_meta.Views.Count > 0) sb.Append($" Views: {_meta.Views.Count}.");
        if (_meta.Expressions is null) sb.Append(" No expression engine: expressions are false.");
        return sb.ToString();
    }

    private static HBoxContainer Row(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        parent.AddChild(row);
        return row;
    }

    /// <summary>A meta to look at in the preview.</summary>
    private static VTankMeta SampleMeta()
    {
        var sb = new StringBuilder("1\r\nCondAct\r\n5\r\nCType\r\nAType\r\nCData\r\nAData\r\nState\r\nn\r\nn\r\nn\r\nn\r\nn\r\n");
        var rows = new List<string>
        {
            Rule("Default", "i\r\n7\r\ni\r\n0\r\n", "i\r\n4\r\n" + Ba("Hunt.nav\r\n2\r\nuTank2 NAV 1.2\r\n1\r\n2\r\n0\r\n42.1\r\n33.6\r\n0\r\n0\r\n0\r\n42.2\r\n33.7\r\n0\r\n0\r\n")),
            Rule("Default", "i\r\n11\r\n" + Kv(("n", "s\r\nMana Stone\r\n"), ("c", "i\r\n0\r\n")), "i\r\n1\r\ns\r\nBuy stones\r\n"),
            Rule("Default", "i\r\n24\r\ni\r\n95\r\n", "i\r\n5\r\n" + Kv(("st", "s\r\nSell\r\n"), ("ret", "s\r\nDefault\r\n"))),
            Rule("Default", "i\r\n1\r\ni\r\n0\r\n", "i\r\n9\r\n" + Kv(("s", "s\r\nStuck\r\n"), ("r", "d\r\n2\r\n"), ("t", "d\r\n120\r\n"))),
            Rule("Buy stones", "i\r\n26\r\n" + Kv(("e", "s\r\ngetvar[bought]==1\r\n")), "i\r\n1\r\ns\r\nDefault\r\n"),
            Rule("Buy stones", "i\r\n9\r\ni\r\n0\r\n", "i\r\n2\r\ns\r\n/ub vendor buyall\r\n"),
            Rule("Sell", "i\r\n10\r\ni\r\n0\r\n", "i\r\n6\r\ni\r\n0\r\n"),
            Rule("Stuck", "i\r\n6\r\ni\r\n5\r\n", "i\r\n1\r\ns\r\nDefault\r\n"),
        };
        sb.Append(rows.Count).Append("\r\n");
        foreach (var r in rows) sb.Append(r);
        return VTankMeta.Parse(Encoding.UTF8.GetBytes(sb.ToString()), "Sample hunt");

        static string Rule(string state, string condition, string action)
        {
            // Columns: CType, AType, CData, AData, State. Condition and action are "type code + data".
            var c = condition.Split("\r\n", 3);
            var a = action.Split("\r\n", 3);
            return $"{c[0]}\r\n{c[1]}\r\n{a[0]}\r\n{a[1]}\r\n{c[2]}{a[2]}s\r\n{state}\r\n";
        }
        static string Kv(params (string K, string V)[] rows)
        {
            var t = new StringBuilder("TABLE\r\n2\r\nk\r\nv\r\nn\r\nn\r\n").Append(rows.Length).Append("\r\n");
            foreach (var (k, v) in rows) t.Append($"s\r\n{k}\r\n{v}");
            return t.ToString();
        }
        static string Ba(string text) => $"ba\r\n{Encoding.UTF8.GetByteCount(text)}\r\n{text}";
    }
}
