using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// The in-game menu: Resume, Options, Key Bindings, Chess, Log out, Quit, over a dimmed screen. Opening it is the
/// owner's job (Escape when nothing else wants it); once open it handles Escape itself:
/// Escape in Options goes back to the menu, Escape in the menu resumes.
/// </summary>
public partial class EscapeMenu : Control
{
    private readonly Main? _main;
    private readonly Control _menu;
    private readonly OptionsWindow _options;

    /// <summary>What "Log out" does. Defaults to disconnecting and showing the login screen.</summary>
    public Func<Task>? Logout { get; set; }

    /// <summary>"Character select": log the character out but stay connected (the world screen sets it).</summary>
    public Action? CharacterSelect { get; set; }

    /// <summary>"Chess": show the chess window (the world screen sets it).</summary>
    public Action? Chess { get; set; }

    /// <summary>Raised when the menu closes (resume), so the owner can give focus back to the game.</summary>
    public event Action? Resumed;

    /// <param name="optionsOnly">
    /// For character select: only the Settings window, without the menu (closing it closes everything)
    /// and without the options that belong to a character.
    /// </param>
    public EscapeMenu(Main? main, bool optionsOnly = false)
    {
        _main = main;
        _options = new OptionsWindow(characterPage: !optionsOnly) { Visible = false };
        Name = "EscapeMenu";
        Visible = false;
        Theme = MenuKit.Theme;
        MouseFilter = MouseFilterEnum.Stop; // the world under it takes no clicks
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.45f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);

        _menu = BuildMenu();
        AddChild(_menu);

        // The Settings window opens centred on the screen, then keeps the place it is dragged to.
        AddChild(_options);
        _options.Closed += () =>
        {
            if (!optionsOnly) { _menu.Visible = true; return; }
            Visible = false;
            Resumed?.Invoke();
        };
    }

    private bool _placed;

    public bool IsOpen => Visible;
    public bool IsOptionsOpen => Visible && _options.Visible;

    public void Open()
    {
        Visible = true;
        _menu.Visible = true;
        _options.Visible = false;
    }

    public void Close()
    {
        if (_options.Visible) _options.Close();
        Visible = false;
        Resumed?.Invoke();
    }

    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    /// <summary>Opens straight to Options (the Options key), optionally on one page.</summary>
    public void OpenOptions(OptionsWindow.Page? page = null)
    {
        Visible = true;
        _menu.Visible = false;
        if (!_placed)
        {
            _placed = true;
            var view = GetViewportRect().Size;
            _options.Position = ((view - _options.Size) / 2).Round();
        }
        _options.Visible = true;
        if (page is { } p) _options.ShowPage(p);
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || _options.IsCapturingKey) return;
        if (e is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            if (_options.Visible) _options.Close();
            else Close();
            GetViewport().SetInputAsHandled();
        }
    }

    private Control BuildMenu()
    {
        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // A small framed window with a title bar, its buttons the Game Play page's menu buttons:
        // 276 by 32, 42 apart, the window 16 round them.
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(276 + 2 * 20, 0) };
        panel.AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 20, bottom: 20));
        centre.AddChild(panel);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 10);
        panel.AddChild(stack);

        var title = MenuKit.Shadow(MenuKit.Text("Menu", MenuKit.Gold, bold: true, size: 17));
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.CustomMinimumSize = new Vector2(0, AcuiWindowBox.TitleBarHeight - 1);
        stack.AddChild(title);
        stack.AddChild(new Control { CustomMinimumSize = new Vector2(0, 2) });
        stack.AddChild(MenuButton("Resume", Close));
        stack.AddChild(MenuButton("Options", () => OpenOptions()));
        stack.AddChild(MenuButton("Key Bindings", () => OpenOptions(OptionsWindow.Page.Keybindings)));
        stack.AddChild(MenuButton("Chess", () =>
        {
            Close();
            Chess?.Invoke();
        }));
        stack.AddChild(MenuButton("Character Select", () =>
        {
            Visible = false;
            CharacterSelect?.Invoke();
        }));
        stack.AddChild(MenuButton("Log out", async () =>
        {
            Visible = false;
            if (Logout is not null) await Logout();
            else if (_main is not null)
            {
                await _main.DisconnectAsync();
                _main.ShowLogin();
            }
        }));
        stack.AddChild(MenuButton("Quit Virindi", async () =>
        {
            GameSettings.Current.Save();
            if (_main is not null) await _main.DisconnectAsync();
            GetTree().Quit();
        }));
        return centre;
    }

    private static Button MenuButton(string text, Action pressed)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(276, 32), FocusMode = FocusModeEnum.None };
        // ACUI's menu buttons (the Game Play page's Leave World, Quit, Help...).
        button.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_menu", 12, 4, 12, 4));
        button.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_menu_hover", 12, 4, 12, 4));
        button.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_menu_pressed", 12, 5, 12, 3));
        button.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("button_menu_pressed", 12, 5, 12, 3));
        button.AddThemeFontOverride("font", Palette.Serif);
        button.AddThemeFontSizeOverride("font_size", MenuKit.BodySize);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(c, MenuKit.Ink);
        button.AddThemeConstantOverride("outline_size", 0);
        MenuKit.Shadow(button);
        button.Pressed += pressed;
        return button;
    }
}
