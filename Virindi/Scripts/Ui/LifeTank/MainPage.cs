using AcClient.Core.Automation;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>LifeTank's main page: start, stop, pause; how the macro runs; what it is doing; the log.</summary>
public partial class MainPage : LifeTankPage
{
    public override string Title => "Main";
    public override int Order => 0;

    private Label _state = null!;
    private CheckBox _mini = null!;
    private AcClient.Core.Automation.Options.OptionsSettings? Options => Engine.TryModule<AcClient.Core.Automation.Options.OptionsModule>()?.Settings;
    private Button _start = null!, _pause = null!;
    private RichTextLabel _log = null!;
    private int _shownLines;

    protected override void Build(Control content)
    {
        _shownLines = 0; // a rebuild starts with an empty log view
        var column = new VBoxContainer();
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 10);
        content.AddChild(column);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 12);
        buttons.AddChild(_start = MenuKit.Button("Start", () => { if (Engine.Running) Engine.Stop(); else Engine.Start(); Refresh(); }));
        buttons.AddChild(_pause = MenuKit.Button("Pause", () => { if (Engine.Paused) Engine.Resume(); else Engine.Pause(); Refresh(); }));
        buttons.AddChild(_state = MenuKit.Text("Idle", MenuKit.Gold, bold: true));
        _state.CustomMinimumSize = new Vector2(90, 0); // the switch beside it stays put as the state changes
        buttons.AddChild(_mini = MenuKit.Check("Mini remote", Options?.EnableMiniRemote ?? true, on =>
        {
            if (Options is { } o) { o.EnableMiniRemote = on; Changed(); }
        }));
        _mini.TooltipText = "Show the mini remote: switches for on, buff, combat, navigate, loot and meta (also \"/lt mini\")";
        column.AddChild(buttons);

        column.AddChild(MenuKit.Heading("Macro"));
        column.AddChild(Choice("Mode", Enum.GetNames<MacroMode>(), (int)Engine.Macro.Mode, i => Engine.Macro.Mode = (MacroMode)i));
        column.AddChild(Choice("Combat type", Enum.GetNames<CombatType>(), (int)Engine.Macro.CombatType, i => Engine.Macro.CombatType = (CombatType)i));
        column.AddChild(MenuKit.Check("Stop when I die", Engine.Macro.StopOnDeath, on => { Engine.Macro.StopOnDeath = on; Changed(); }));

        column.AddChild(MenuKit.Heading("Log"));
        var (box, scroll) = MenuKit.ScrollBox(dark: true);
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        _log = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollFollowing = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(_log);
        column.AddChild(box);
        Refresh();
    }

    private Control Choice(string label, string[] items, int selected, Action<int> chosen)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(MenuKit.Text(label, MenuKit.Ink));
        var pick = new OptionButton { CustomMinimumSize = new Vector2(200, 0) };
        foreach (var item in items) pick.AddItem(item);
        pick.Selected = selected;
        pick.ItemSelected += i => { chosen((int)i); Changed(); };
        row.AddChild(pick);
        return row;
    }

    public override void Refresh()
    {
        _start.Text = Engine.Running ? "Stop" : "Start";
        _pause.Text = Engine.Paused ? "Resume" : "Pause";
        _pause.Disabled = !Engine.Running;
        _state.Text = !Engine.Running ? "Stopped" : Engine.Paused ? "Paused" : Engine.State.ToString();
        if (Options is { } options && _mini.ButtonPressed != options.EnableMiniRemote) _mini.SetPressedNoSignal(options.EnableMiniRemote);

        var lines = Engine.LogLines;
        if (lines.Count < _shownLines) { _log.Clear(); _shownLines = 0; }
        for (; _shownLines < lines.Count; _shownLines++)
        {
            var l = lines[_shownLines];
            string colour = l.Level switch { BotLogLevel.Error => "#E06050", BotLogLevel.Warning => "#E6C85A", BotLogLevel.Action => "#79D279", _ => "#C8C4B8" };
            _log.AppendText($"[color=#7D7A73]{l.Time.ToLocalTime():HH:mm:ss}[/color] [color=#CAB06D]{l.Module}[/color] [color={colour}]{EscapeBb(l.Text)}[/color]\n");
        }
    }

    private static string EscapeBb(string s) => s.Replace("[", "[lb]");
}
