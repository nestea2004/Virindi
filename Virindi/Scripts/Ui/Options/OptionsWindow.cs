using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// The options window: Video, Audio, Interface and Keybindings tabs. Every change applies at
/// once through <see cref="GameSettings.Current"/> (or <see cref="Keybinds"/>); closing the
/// window writes settings.cfg. "Defaults" restores the visible tab only.
/// </summary>
public partial class OptionsWindow : PanelContainer
{
    public enum Page { Video, Audio, Interface, Keybindings }

    private static readonly string[] Groups = { "video", "audio", "interface" };

    private readonly TabContainer _tabs = new();
    private KeybindingsTab _keys = null!;

    /// <summary>Raised after <see cref="Close"/> (settings already saved).</summary>
    public event Action? Closed;

    public OptionsWindow()
    {
        Name = "Options";
        Theme = OptionsTheme.Create();
        CustomMinimumSize = new Vector2(780, 580);
        AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 16, bottom: 16));
        MouseFilter = MouseFilterEnum.Stop;

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 10);
        AddChild(stack);
        var title = Palette.TitleRow("Options", out _);
        title.MouseFilter = MouseFilterEnum.Ignore;
        var closeButton = AcuiArt.CloseButton("Close (Esc)");
        closeButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        closeButton.Pressed += Close;
        title.AddChild(closeButton);
        stack.AddChild(title);

        _tabs.SizeFlagsVertical = SizeFlags.ExpandFill;
        stack.AddChild(_tabs);
        for (int i = 0; i < 3; i++) _tabs.AddChild(BuildPage((Page)i));
        _keys = new KeybindingsTab { Name = "Keybindings" };
        _tabs.AddChild(_keys);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 10);
        stack.AddChild(buttons);
        var defaults = new Button { Text = "Defaults", TooltipText = "Restore this tab's defaults", CustomMinimumSize = new Vector2(120, 34) };
        defaults.Pressed += ResetCurrentTab;
        buttons.AddChild(defaults);
        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var close = new Button { Text = "Close", CustomMinimumSize = new Vector2(120, 34) };
        close.Pressed += Close;
        buttons.AddChild(close);
    }

    /// <summary>True while the Keybindings tab waits for a key (Escape then cancels it, not the window).</summary>
    public bool IsCapturingKey => _keys.IsCapturing;

    public void ShowPage(Page page) => _tabs.CurrentTab = (int)page;

    public void Close()
    {
        _keys.CancelCapture();
        GameSettings.Current.Save();
        Visible = false;
        Closed?.Invoke();
    }

    private void ResetCurrentTab()
    {
        int index = _tabs.CurrentTab;
        if (index == (int)Page.Keybindings)
        {
            Keybinds.ResetToDefaults();
            return;
        }
        GameSettings.Current.ResetToDefaults(Groups[index]);
        var old = _tabs.GetChild(index);
        var fresh = BuildPage((Page)index);
        _tabs.RemoveChild(old);
        old.QueueFree();
        _tabs.AddChild(fresh);
        _tabs.MoveChild(fresh, index);
        _tabs.CurrentTab = index;
    }

    // ------------------------------------------------------------------ pages

    private Control BuildPage(Page page)
    {
        var scroll = new ScrollContainer { Name = page.ToString(), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 24);
        grid.AddThemeConstantOverride("v_separation", 10);
        scroll.AddChild(grid);
        var s = GameSettings.Current;
        switch (page)
        {
            case Page.Video: BuildVideo(grid, s); break;
            case Page.Audio: BuildAudio(grid, s); break;
            case Page.Interface: BuildInterface(grid, s); break;
        }
        return scroll;
    }

    private static void BuildVideo(GridContainer grid, GameSettings s)
    {
        OptionButton? resolution = null;
        Choice(grid, "Window mode", new[] { "Windowed", "Borderless fullscreen", "Fullscreen" }, (int)s.WindowMode, i =>
        {
            s.WindowMode = (WindowModeSetting)i;
            if (resolution is not null) resolution.Disabled = s.WindowMode != WindowModeSetting.Windowed;
        });

        var sizes = AvailableResolutions(s.Resolution);
        resolution = Choice(grid, "Resolution", sizes.Select(r => $"{r.X} x {r.Y}").ToArray(), Math.Max(0, sizes.IndexOf(s.Resolution)),
            i => s.Resolution = sizes[i]);
        resolution.Disabled = s.WindowMode != WindowModeSetting.Windowed;
        resolution.TooltipText = "Window size (windowed mode only)";

        Choice(grid, "Vertical sync", new[] { "Off", "On", "Adaptive" }, (int)s.VSync, i => s.VSync = (VSyncSetting)i);
        var limits = GameSettings.FpsLimits;
        int fpsIndex = Array.IndexOf(limits, s.MaxFps);
        Choice(grid, "Frame rate limit", limits.Select(f => f == 0 ? "Unlimited" : $"{f} fps").ToArray(), fpsIndex < 0 ? 0 : fpsIndex,
            i => s.MaxFps = limits[i]);
        Slider(grid, "Render scale", 50, 100, 5, s.RenderScale * 100, v => $"{v:0}%", v => s.RenderScale = (float)v / 100f);
        Choice(grid, "Anti-aliasing (MSAA)", new[] { "Off", "2x", "4x", "8x" }, (int)s.Msaa, i => s.Msaa = (MsaaSetting)i);
        Check(grid, "Smooth edges (FXAA)", s.Fxaa, v => s.Fxaa = v);
        Choice(grid, "Shadows", new[] { "Off", "Low", "Medium", "High" }, (int)s.Shadows, i => s.Shadows = (ShadowSetting)i);
        Slider(grid, "View distance", 1, 6, 1, s.ViewDistance, v =>
        {
            int n = (int)v * 2 + 1;
            return $"{v:0} landblock{(v > 1 ? "s" : "")} ({n}x{n})";
        }, v => s.ViewDistance = (int)v);
        Slider(grid, "Field of view", 45, 100, 1, s.Fov, v => $"{v:0}°", v => s.Fov = (float)v);
    }

    private static void BuildAudio(GridContainer grid, GameSettings s)
    {
        static string Percent(double v) => v <= 0 ? "Muted" : $"{v:0}%";
        Slider(grid, "Master volume", 0, 100, 1, s.MasterVolume * 100, Percent, v => s.MasterVolume = (float)v / 100f);
        Slider(grid, "Music", 0, 100, 1, s.MusicVolume * 100, Percent, v => s.MusicVolume = (float)v / 100f);
        Slider(grid, "Effects", 0, 100, 1, s.EffectsVolume * 100, Percent, v => s.EffectsVolume = (float)v / 100f);
        Slider(grid, "Ambient", 0, 100, 1, s.AmbientVolume * 100, Percent, v => s.AmbientVolume = (float)v / 100f);
        Slider(grid, "Interface sounds", 0, 100, 1, s.UiVolume * 100, Percent, v => s.UiVolume = (float)v / 100f);
    }

    private static void BuildInterface(GridContainer grid, GameSettings s)
    {
        // The UI scale resizes this window too, so it applies when the slider is let go.
        Slider(grid, "Interface scale", 75, 150, 5, s.UiScale * 100, v => $"{v:0}%", v => s.UiScale = (float)v / 100f, onRelease: true);
        Check(grid, "Chat timestamps", s.ChatTimestamps, v => s.ChatTimestamps = v);
        Check(grid, "Show names over heads", s.ShowNames, v => s.ShowNames = v);
        Check(grid, "Show NPC and creature names", s.ShowNpcNames, v => s.ShowNpcNames = v);
        Slider(grid, "Mouse-look sensitivity", 0.1, 3, 0.05, s.MouseSensitivity, v => $"{v:0.00}x", v => s.MouseSensitivity = (float)v);
        Check(grid, "Invert mouse Y", s.InvertY, v => s.InvertY = v);
        Slider(grid, "Camera distance", 3, 60, 1, s.CameraDistance, v => $"{v:0} m", v => s.CameraDistance = (float)v);

        // Unit frames and the buff bar (top-left and top-right of the HUD).
        grid.AddChild(OptionsTheme.Heading("Unit frames and buffs"));
        grid.AddChild(new Control());
        var barText = Choice(grid, "Health, stamina and mana text", new[] { "Value (812 / 1000)", "Percent (81%)", "Both", "None" }, (int)s.BarText,
            i => s.BarText = (BarTextSetting)i);
        barText.TooltipText = "What the player and target frames print on their bars. A target's health is only ever known as a percentage.";
        var pulse = Check(grid, "Low-health warning", s.LowHealthWarning, v => s.LowHealthWarning = v);
        pulse.TooltipText = "The player frame pulses red while health is below a quarter.";
        // The bar itself condenses in place too: wheel over its icons resizes, Ctrl+wheel changes
        // icons per row, and its arrow tabs collapse each half; those land in these same settings.
        int minSize = GameSettings.MinBuffIconSize, maxSize = GameSettings.MaxBuffIconSize;
        int minRow = GameSettings.MinBuffsPerRow, maxRow = GameSettings.MaxBuffsPerRow;
        const string wheel = "\nOver the buff bar: mouse wheel resizes the icons, Ctrl+wheel changes icons per row, the arrow tab collapses.";
        Slider(grid, "Buff icon size", minSize, maxSize, 2, s.BuffIconSize, v => $"{v:0} px", v => s.BuffIconSize = (int)v).TooltipText = "Size of the buff icons." + wheel;
        Slider(grid, "Debuff icon size", minSize, maxSize, 2, s.DebuffIconSize, v => $"{v:0} px", v => s.DebuffIconSize = (int)v).TooltipText = "Size of the debuff icons (red edges)." + wheel;
        Slider(grid, "Buffs per row", minRow, maxRow, 1, s.BuffsPerRow, v => $"{v:0} icons", v => s.BuffsPerRow = (int)v).TooltipText = "How many buffs fit in a row before the next row starts." + wheel;
        Slider(grid, "Debuffs per row", minRow, maxRow, 1, s.DebuffsPerRow, v => $"{v:0} icons", v => s.DebuffsPerRow = (int)v).TooltipText = "How many debuffs fit in a row before the next row starts." + wheel;
        Check(grid, "Compact buff timers", s.BuffCompactTimers, v => s.BuffCompactTimers = v).TooltipText = "Small time text on the buff icons instead of a line underneath: shorter rows.";
        Check(grid, "Compact debuff timers", s.DebuffCompactTimers, v => s.DebuffCompactTimers = v).TooltipText = "Small time text on the debuff icons instead of a line underneath.";
        Check(grid, "Collapse buffs to one row", s.BuffsCollapsed, v => s.BuffsCollapsed = v).TooltipText =
            "One row of the buffs that run out soonest; item spells and the rest fold into a \"+N\" icon that lists them on hover. The arrow tab at the bar's right end toggles this.";
        Check(grid, "Collapse debuffs to one row", s.DebuffsCollapsed, v => s.DebuffsCollapsed = v).TooltipText =
            "One row of debuffs, the rest folded into a \"+N\" icon. The arrow tab beside the debuffs toggles this.";
        var items = Check(grid, "Show item spells on the buff bar", s.ShowItemSpells, v => s.ShowItemSpells = v);
        items.TooltipText = "Spells cast by worn items never wear off; turn this off to show only timed buffs, debuffs and vitae.";
    }

    private static List<Vector2I> AvailableResolutions(Vector2I current)
    {
        var screen = new Vector2I(int.MaxValue, int.MaxValue);
        try
        {
            if (DisplayServer.GetName() != "headless") screen = DisplayServer.ScreenGetSize();
        }
        catch (Exception) { /* keep the full list */ }
        var list = GameSettings.Resolutions.Where(r => r.X <= screen.X && r.Y <= screen.Y).ToList();
        if (!list.Contains(current)) list.Add(current);
        return list.OrderBy(r => r.X * r.Y).ToList();
    }

    // ------------------------------------------------------------------ rows

    private static Label RowLabel(GridContainer grid, string text)
    {
        var label = new Label { Text = text, CustomMinimumSize = new Vector2(230, 0), VerticalAlignment = VerticalAlignment.Center };
        grid.AddChild(label);
        return label;
    }

    private static OptionButton Choice(GridContainer grid, string label, string[] items, int selected, Action<int> changed)
    {
        RowLabel(grid, label);
        var button = new OptionButton { CustomMinimumSize = new Vector2(300, 32), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        foreach (var item in items) button.AddItem(item);
        button.Selected = Math.Clamp(selected, 0, items.Length - 1);
        button.ItemSelected += i => changed((int)i);
        grid.AddChild(button);
        return button;
    }

    private static CheckBox Check(GridContainer grid, string label, bool value, Action<bool> changed)
    {
        RowLabel(grid, label);
        var box = new CheckBox { ButtonPressed = value, Text = value ? "On" : "Off" };
        box.Toggled += on =>
        {
            box.Text = on ? "On" : "Off";
            changed(on);
        };
        grid.AddChild(box);
        return box;
    }

    private static HSlider Slider(GridContainer grid, string label, double min, double max, double step, double value,
        Func<double, string> format, Action<double> changed, bool onRelease = false)
    {
        RowLabel(grid, label);
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 12);
        var slider = new HSlider
        {
            MinValue = min, MaxValue = max, Step = step, Value = value,
            CustomMinimumSize = new Vector2(300, 24), SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        var readout = new Label { Text = format(slider.Value), CustomMinimumSize = new Vector2(150, 0) };
        readout.AddThemeColorOverride("font_color", Palette.TextDim);
        bool dragging = false;
        slider.DragStarted += () => dragging = true;
        slider.DragEnded += moved =>
        {
            dragging = false;
            if (onRelease && moved) changed(slider.Value);
        };
        slider.ValueChanged += v =>
        {
            readout.Text = format(v);
            if (!onRelease || !dragging) changed(v);
        };
        row.AddChild(slider);
        row.AddChild(readout);
        grid.AddChild(row);
        return slider;
    }
}
