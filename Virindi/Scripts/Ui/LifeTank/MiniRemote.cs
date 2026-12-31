using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Meta;
using Godot;
using Virindi.Ui.Hud;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's mini remote, after VTank's: a small panel of switches, each with a light (green on,
/// grey off), for the macro itself and its parts (buffing, combat, navigation, looting, the meta),
/// so they can be flipped without opening the LifeTank window. The icon at the top right opens the
/// window. Drag it anywhere; the place is saved in the profile. "/lt mini" shows or hides it.
/// </summary>
public partial class MiniRemote : PanelContainer
{
    private readonly Automation.BotDriver _driver;
    private readonly LifeTankWindow _window;
    private readonly List<(Light Light, Func<bool> IsOn)> _rows = new();
    private bool _dragging, _moved;
    private Vector2 _grab;
    private double _refreshIn;
    private OptionsSettings? _placedFor;

    private BotEngine Engine => _driver.Engine;
    private OptionsSettings? Settings => Engine.TryModule<OptionsModule>()?.Settings;

    public MiniRemote(Automation.BotDriver driver, LifeTankWindow window)
    {
        _driver = driver;
        _window = window;
        Name = "MiniRemote";
        MouseFilter = MouseFilterEnum.Stop;
        TooltipText = "LifeTank mini remote: click a switch; drag to move";
        // The Quick bar's look: ACUI's thin-border panel on the stone ground.
        AddThemeStyleboxOverride("panel", HudArt.ThinPanel(margin: 5));

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 0);
        AddChild(column);

        var title = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        title.AddChild(new BarTitle("LifeTank", HudArt.Gold) { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var open = new AcuiButton("winbtn_expand", 18) { TooltipText = "Open the LifeTank window" };
        open.Pressed += () => _window.Toggle();
        title.AddChild(open);
        column.AddChild(title);

        Row(column, "On", () => Engine.Running && !Engine.Paused, () =>
        {
            if (Engine.Running) Engine.Stop(); else Engine.Start();
        });
        Row(column, "Buff", () => Engine.TryModule<RebuffModule>()?.Settings.EnableBuffing == true,
            () => { if (Engine.TryModule<RebuffModule>() is { } m) m.Settings.EnableBuffing = !m.Settings.EnableBuffing; },
            ("F", "Force buff: cast every buff in the list now, whatever its time left", () => Engine.TryModule<RebuffModule>()?.ForceRebuff()));
        Row(column, "Combat", () => Engine.TryModule<CombatModule>()?.Settings.Enabled == true,
            () => { if (Engine.TryModule<CombatModule>() is { } m) m.Settings.Enabled = !m.Settings.Enabled; },
            ("CF", "Cancel force buff: stop a forced rebuff", () => Engine.TryModule<RebuffModule>()?.CancelForce()));
        Row(column, "Navigate", () => Engine.TryModule<NavModule>()?.Settings.EnableNav == true,
            () => { if (Engine.TryModule<NavModule>() is { } m) if (m.Settings.EnableNav) m.SetEnableNav(false); else m.StartWalking(); });
        Row(column, "Loot", () => Engine.TryModule<LootModule>()?.Settings.EnableLooting == true,
            () => { if (Engine.TryModule<LootModule>() is { } m) m.Settings.EnableLooting = !m.Settings.EnableLooting; },
            ("FC", "Follow character: follow whoever you have selected", FollowSelected));
        Row(column, "Meta", () => Engine.TryModule<MetaModule>()?.Settings.Enabled == true,
            () => { if (Engine.TryModule<MetaModule>() is { } m) m.Settings.Enabled = !m.Settings.Enabled; },
            ("C", "Cancel follow: stop following", () => Engine.TryModule<FollowNavModule>()?.SetFollowOff(Engine.Context)));
    }

    /// <summary>One switch: a gem and a name on a menu row; a click flips it and saves the profile.</summary>
    private void Row(VBoxContainer column, string name, Func<bool> isOn, Action flip, (string Text, string Tip, Action Act)? extra = null)
    {
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 4);
        var row = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(104, 20), TooltipText = $"Turn {name.ToLowerInvariant()} on or off" };
        row.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        row.AddThemeStyleboxOverride("hover", AcuiArt.Nine("menu_row_hover", 0));
        row.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("menu_row_held", 0));
        row.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("menu_row_held", 0));
        row.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        var inside = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        inside.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        inside.OffsetLeft = 3;
        inside.AddThemeConstantOverride("separation", 5);
        var light = new Light(row) { CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        inside.AddChild(light);
        var label = MenuKit.Shadow(MenuKit.Text(name, MenuKit.Ink, size: 12));
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        inside.AddChild(label);
        row.AddChild(inside);
        row.Pressed += () =>
        {
            flip();
            _driver.Save();
            Refresh();
        };
        row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(row);
        // VTank's small buttons beside the rows (F, CF, FC, C); an empty box keeps the others in line.
        Control side = extra is { } x ? Small(x.Text, x.Tip, x.Act) : new Control();
        side.CustomMinimumSize = new Vector2(28, 18);
        side.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(side);
        column.AddChild(line);
        _rows.Add((light, isOn));
    }

    /// <summary>A small ACUI grey button: what it does happens now, then the profile is saved.</summary>
    private Button Small(string text, string tip, Action act)
    {
        var button = new Button { Text = text, TooltipText = tip, FocusMode = FocusModeEnum.None };
        button.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_grey", 2, 0, 2, 0));
        button.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_grey_hover", 2, 0, 2, 0));
        button.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_grey_pressed", 2, 0, 2, 0));
        button.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("button_grey_pressed", 2, 0, 2, 0));
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.AddThemeFontOverride("font", Palette.TitleFont);
        button.AddThemeFontSizeOverride("font_size", 10);
        button.AddThemeColorOverride("font_color", MenuKit.Ink);
        button.AddThemeColorOverride("font_hover_color", HudArt.Gold);
        button.Pressed += () =>
        {
            act();
            _driver.Save();
            Refresh();
        };
        return button;
    }

    /// <summary>FC: follows the selected player or creature by name (as the Nav page's Follow does).</summary>
    private void FollowSelected()
    {
        var host = _driver.Host;
        if (host.ExprSelected is not { } guid || host.Find(guid) is not { } target || string.IsNullOrWhiteSpace(target.Name))
        {
            Engine.Log("FollowNav", "Select someone to follow first", BotLogLevel.Warning);
            return;
        }
        Engine.TryModule<FollowNavModule>()?.SetFollow(Engine.Context, target.Name);
    }

    /// <summary>Puts the remote on <paramref name="root"/> beside the macro HUD.</summary>
    public static MiniRemote Attach(Control root, Automation.BotDriver driver, LifeTankWindow window)
    {
        var remote = new MiniRemote(driver, window);
        root.AddChild(remote);
        return remote;
    }

    public void Toggle()
    {
        if (Settings is not { } s) return;
        s.EnableMiniRemote = !s.EnableMiniRemote;
        _driver.Save();
        Refresh();
    }

    public override void _Ready()
    {
        Position = FirstPlace;
        Refresh();
    }

    private static readonly Vector2 FirstPlace = new(290, 300); // beside the macro HUD's first place

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            _dragging = b.Pressed;
            _grab = b.Position;
            if (b.Pressed) _moved = false;
            else if (_moved && Settings is { } s)
            {
                s.MiniRemoteX = Position.X;
                s.MiniRemoteY = Position.Y;
                _driver.Save();
            }
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
        {
            _moved = true;
            var parent = GetParentAreaSize();
            Position = (Position + m.Position - _grab).Clamp(Vector2.Zero, (parent - Size).Max(Vector2.Zero));
            AcceptEvent();
        }
    }

    public override void _Process(double delta)
    {
        if ((_refreshIn -= delta) > 0) return;
        _refreshIn = 0.25;
        Refresh();
    }

    private void Refresh()
    {
        if (Settings is { } s && !ReferenceEquals(s, _placedFor))
        {
            _placedFor = s;
            if (s is { MiniRemoteX: >= 0, MiniRemoteY: >= 0 }) Position = new Vector2(s.MiniRemoteX, s.MiniRemoteY);
        }
        // "Reset positions" (Options page) clears the saved place: go back to the first one now.
        else if (!_dragging && Settings is { MiniRemoteX: < 0 } && Position != FirstPlace) Position = FirstPlace;
        Visible = Settings?.EnableMiniRemote ?? false;
        if (!Visible) return;
        foreach (var (light, isOn) in _rows) light.On = isOn();
    }

    /// <summary>The light: ACUI's small gem, green when on and gold when off, brighter under the mouse and pressed in while held.</summary>
    private partial class Light : Control
    {
        private const int GemPad = 14; // gem_xs: a 26 pixel gem in 54 with its glow
        private readonly BaseButton _row;
        private bool _on;

        public Light(BaseButton row)
        {
            _row = row;
            row.MouseEntered += QueueRedraw;
            row.MouseExited += QueueRedraw;
            row.ButtonDown += QueueRedraw;
            row.ButtonUp += QueueRedraw;
        }

        public bool On { get => _on; set { if (_on == value) return; _on = value; QueueRedraw(); } }

        public override void _Draw()
        {
            var mode = _row.GetDrawMode();
            string look = mode is BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed ? (_on ? "gem_xs_on_held" : "gem_xs_held")
                : mode == BaseButton.DrawMode.Hover ? (_on ? "gem_xs_on_hover" : "gem_xs_off_hover")
                : _on ? "gem_xs_on" : "gem_xs_off";
            HudArt.DrawWhole(this, look, new Rect2(Vector2.Zero, Size), GemPad);
        }
    }
}
