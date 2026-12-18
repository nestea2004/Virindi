using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Meta;
using Godot;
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
        AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.03f, 0.03f, 0.035f, 0.82f),
            BorderColor = MenuKit.Line, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 4, ContentMarginBottom = 5,
            CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3,
        });

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 1);
        AddChild(column);

        var title = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        title.AddChild(MenuKit.Shadow(MenuKit.Text("LifeTank", MenuKit.Gold, bold: true, size: 12)).Also(l => l.SizeFlagsHorizontal = SizeFlags.ExpandFill));
        var open = new Button { Text = "≡", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Open the LifeTank window", CustomMinimumSize = new Vector2(18, 16) };
        open.AddThemeFontSizeOverride("font_size", 12);
        open.AddThemeColorOverride("font_color", MenuKit.Ink);
        open.Pressed += () => _window.Toggle();
        title.AddChild(open);
        column.AddChild(title);

        Row(column, "On", () => Engine.Running && !Engine.Paused, () =>
        {
            if (Engine.Running) Engine.Stop(); else Engine.Start();
        });
        Row(column, "Buff", () => Engine.TryModule<RebuffModule>()?.Settings.EnableBuffing == true,
            () => { if (Engine.TryModule<RebuffModule>() is { } m) m.Settings.EnableBuffing = !m.Settings.EnableBuffing; });
        Row(column, "Combat", () => Engine.TryModule<CombatModule>()?.Settings.Enabled == true,
            () => { if (Engine.TryModule<CombatModule>() is { } m) m.Settings.Enabled = !m.Settings.Enabled; });
        Row(column, "Navigate", () => Engine.TryModule<NavModule>()?.Settings.EnableNav == true,
            () => { if (Engine.TryModule<NavModule>() is { } m) m.Settings.EnableNav = !m.Settings.EnableNav; });
        Row(column, "Loot", () => Engine.TryModule<LootModule>()?.Settings.EnableLooting == true,
            () => { if (Engine.TryModule<LootModule>() is { } m) m.Settings.EnableLooting = !m.Settings.EnableLooting; });
        Row(column, "Meta", () => Engine.TryModule<MetaModule>()?.Settings.Enabled == true,
            () => { if (Engine.TryModule<MetaModule>() is { } m) m.Settings.Enabled = !m.Settings.Enabled; });
    }

    /// <summary>One switch: a light and a name; a click flips it and saves the profile.</summary>
    private void Row(VBoxContainer column, string name, Func<bool> isOn, Action flip)
    {
        var row = new Button { Flat = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(96, 18), TooltipText = $"Turn {name.ToLowerInvariant()} on or off" };
        var inside = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        inside.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        inside.AddThemeConstantOverride("separation", 6);
        var light = new Light { CustomMinimumSize = new Vector2(11, 11), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        inside.AddChild(light);
        inside.AddChild(MenuKit.Shadow(MenuKit.Text(name, MenuKit.Ink, size: 12)));
        row.AddChild(inside);
        row.Pressed += () =>
        {
            flip();
            _driver.Save();
            Refresh();
        };
        column.AddChild(row);
        _rows.Add((light, isOn));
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
        Position = new Vector2(16, 230);
        Refresh();
    }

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
        else if (e is InputEventMouseMotion m && _dragging)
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
        Visible = Settings?.EnableMiniRemote ?? false;
        if (!Visible) return;
        foreach (var (light, isOn) in _rows) light.On = isOn();
    }

    /// <summary>The round light: green when on, dark grey when off.</summary>
    private partial class Light : Control
    {
        private bool _on;
        public bool On { get => _on; set { if (_on == value) return; _on = value; QueueRedraw(); } }

        public override void _Draw()
        {
            var centre = Size / 2;
            float r = Math.Min(Size.X, Size.Y) / 2;
            DrawCircle(centre, r, new Color(0, 0, 0, 0.8f));
            DrawCircle(centre, r - 1.5f, _on ? new Color(0.25f, 0.85f, 0.3f) : new Color(0.32f, 0.32f, 0.3f));
            DrawCircle(centre - new Vector2(r * 0.3f, r * 0.3f), r * 0.3f, new Color(1, 1, 1, _on ? 0.45f : 0.15f)); // shine
        }
    }
}
