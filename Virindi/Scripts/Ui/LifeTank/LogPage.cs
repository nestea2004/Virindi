using AcClient.Core.Automation;
using AcClient.Core.Automation.Options;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The macro's log with filters (by level, by module, by text), and LifeTank's message log
/// (clsUIMsgLog): tells, public chat and fellowship chat heard while macroing.
/// </summary>
public partial class LogPage : LifeTankPage
{
    public override string Title => "Log";
    public override int Order => 90;

    private OptionsModule Opts => Engine.Module<OptionsModule>();

    private readonly HashSet<BotLogLevel> _levels = new(Enum.GetValues<BotLogLevel>());
    private string _module = "";
    private string _text = "";
    private RichTextLabel _log = null!, _messages = null!;
    private OptionButton _modules = null!;
    private int _shownLog = -1, _shownMessages = -1;
    private BotLogLine? _lastLog;
    private MessageLogLine? _lastMessage;

    protected override void Build(Control content)
    {
        _shownLog = _shownMessages = -1; // a rebuild starts with empty views
        var column = new VBoxContainer();
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 8);
        content.AddChild(column);

        column.AddChild(MenuKit.Heading("Macro log"));
        var filters = SocialPageKit.Row(14);
        foreach (var level in Enum.GetValues<BotLogLevel>())
            filters.AddChild(MenuKit.Check(level.ToString(), true, on => { if (on) _levels.Add(level); else _levels.Remove(level); RefilterLog(); }));
        _modules = new OptionButton { CustomMinimumSize = new Vector2(170, 0) };
        _modules.AddItem("All modules");
        _modules.ItemSelected += i => { _module = i == 0 ? "" : _modules.GetItemText((int)i); RefilterLog(); };
        filters.AddChild(_modules);
        var search = MenuKit.Field("Find", 170);
        search.TextChanged += t => { _text = t.Trim(); RefilterLog(); };
        filters.AddChild(search);
        column.AddChild(filters);
        column.AddChild(Box(out _log, 1.4f));

        column.AddChild(MenuKit.Heading("Messages"));
        var monitor = SocialPageKit.Row(14);
        monitor.AddChild(MenuKit.Check("Tells", Opts.Settings.MonitorTells, on => { Opts.Settings.MonitorTells = on; Changed(); }));
        monitor.AddChild(MenuKit.Check("Public chat", Opts.Settings.MonitorPublic, on => { Opts.Settings.MonitorPublic = on; Changed(); }));
        monitor.AddChild(MenuKit.Check("Fellowship", Opts.Settings.MonitorFellowship, on => { Opts.Settings.MonitorFellowship = on; Changed(); }));
        monitor.AddChild(MenuKit.Button("Clear", () => { Opts.ClearMessages(); _shownMessages = -1; Refresh(); }, 80, low: true));
        column.AddChild(monitor);
        column.AddChild(Box(out _messages, 1));
        Refresh();
    }

    private static Control Box(out RichTextLabel label, float stretch)
    {
        var (box, scroll) = MenuKit.ScrollBox(dark: true);
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.SizeFlagsStretchRatio = stretch;
        label = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollFollowing = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(label);
        return box;
    }

    private void RefilterLog() { _shownLog = -1; Refresh(); }

    private bool Shows(BotLogLine l) =>
        _levels.Contains(l.Level) && (_module == "" || l.Module == _module)
        && (_text == "" || l.Text.Contains(_text, StringComparison.OrdinalIgnoreCase) || l.Module.Contains(_text, StringComparison.OrdinalIgnoreCase));

    public override void Refresh()
    {
        var lines = Engine.LogLines;
        // The log is a capped list (old lines drop off the front): carry on after the last line shown.
        if (_shownLog >= 0) _shownLog = After(lines, _lastLog);
        if (_shownLog < 0) { _log.Clear(); _shownLog = 0; }
        for (; _shownLog < lines.Count; _shownLog++)
        {
            var l = lines[_shownLog];
            AddModule(l.Module);
            if (!Shows(l)) continue;
            string colour = l.Level switch { BotLogLevel.Error => "#E06050", BotLogLevel.Warning => "#E6C85A", BotLogLevel.Action => "#79D279", _ => "#C8C4B8" };
            _log.AppendText($"[color=#7D7A73]{l.Time.ToLocalTime():HH:mm:ss}[/color] [color=#CAB06D]{Esc(l.Module)}[/color] [color={colour}]{Esc(l.Text)}[/color]\n");
        }
        _lastLog = lines.Count > 0 ? lines[^1] : null;

        var messages = Opts.Messages;
        if (_shownMessages >= 0) _shownMessages = After(messages, _lastMessage);
        if (_shownMessages < 0) { _messages.Clear(); _shownMessages = 0; }
        for (; _shownMessages < messages.Count; _shownMessages++)
        {
            var m = messages[_shownMessages];
            var (tag, colour) = m.Kind switch
            {
                MessageLogKind.Tell => ("T", "#F0E060"),
                MessageLogKind.Fellowship => ("F", "#79D279"),
                _ => ("P", "#F9F9F3"),
            };
            _messages.AppendText($"[color=#7D7A73]{m.Time.ToLocalTime():HH:mm:ss}[/color] [color={colour}]{tag}  {Esc(m.Sender)}: {Esc(m.Text)}[/color]\n");
        }
        _lastMessage = messages.Count > 0 ? messages[^1] : null;
    }

    /// <summary>The index just after <paramref name="last"/> in <paramref name="list"/>; 0 for none shown yet, -1 when it is gone.</summary>
    private static int After<T>(IReadOnlyList<T> list, T? last) where T : class
    {
        if (last is null) return list.Count == 0 ? 0 : -1;
        for (int i = list.Count - 1; i >= 0; i--) if (ReferenceEquals(list[i], last)) return i + 1;
        return -1;
    }

    private void AddModule(string module)
    {
        for (int i = 1; i < _modules.ItemCount; i++) if (_modules.GetItemText(i) == module) return;
        _modules.AddItem(module);
    }

    private static string Esc(string s) => s.Replace("[", "[lb]");
}
