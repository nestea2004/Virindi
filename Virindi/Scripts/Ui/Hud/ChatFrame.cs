using Godot;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Social;
using Virindi.Ui.Social;

namespace Virindi.Ui.Hud;

/// <summary>
/// The chat box: filter tabs (General, Combat, Tells and the player's own), scrolling history with
/// clickable names, and an input line that understands the slash commands in
/// <see cref="ChatCommands"/>. Enter (or /) opens the input, Enter sends, Escape closes; Up/Down
/// recall sent lines, PageUp/PageDown scroll. Drag the grip on the left of the tab bar to move the
/// frame and the corner on the right to resize it. Layout, tabs and the timestamp setting are kept
/// in user://chat.cfg, and where each character put it with that character's window places. Up to four
/// more windows (<see cref="ChatPopup"/>) open from the Windows button. Main thread only.
/// </summary>
public partial class ChatFrame : VBoxContainer, IResizableWindow
{
    private const string ConfigPath = "user://chat.cfg";
    private static readonly Vector2 MinSize = new(320, 120);

    /// <summary>An item's name was clicked in a summary line (its guid).</summary>
    public event Action<uint>? ItemClicked;
    private sealed class TabDef(string name, ChatCategory mask, bool removable)
    {
        public string Name { get; } = name;
        public ChatCategory Mask { get; } = mask;
        public bool Removable { get; } = removable;
        public Button Button = null!;
    }

    private readonly Queue<ChatEntry> _history = new();
    private readonly List<TabDef> _tabs = new();
    private readonly HBoxContainer _tabBar;
    private readonly ButtonGroup _tabGroup = new();
    private readonly PanelContainer _panel;
    private readonly ChatLog _log;
    private readonly ChatInput _input;
    private readonly List<ChatPopup> _windows = new();
    private float _expandedBy;
    private readonly Button _timeButton;
    private TabDef _active = null!;
    private bool _timestamps;
    private Vector2 _size = new(460, 220);
    private Vector2? _savedPosition;
    private bool _dragged;
    private readonly bool _persist;

    public ChatFrame(GameClient client, bool persist = true)
    {
        _persist = persist;
        Commands = new ChatCommands(client);
        Commands.Notice += Append;
        Commands.ClearRequested += () => { _history.Clear(); _log.Rebuild(); foreach (var w in _windows) w.Log.Rebuild(); };
        Commands.TimestampsToggled += () => SetTimestamps(!_timestamps);
        Commands.TitleRequested += title => { if (_titled is { } window) { window.Title = title; SaveConfig(); } else if (_active is { } tab) tab.Button.Text = title; };

        AddThemeConstantOverride("separation", 0);

        _tabBar = new HBoxContainer();
        _tabBar.AddThemeConstantOverride("separation", 2);
        AddChild(_tabBar);

        _tabBar.AddChild(new Grip(Grip.Kind.Move, MoveBy) { TooltipText = "Drag to move the chat" });

        var add = SmallButton("+", "New filter tab");
        add.Pressed += ShowFilterEditor;
        _tabBar.AddChild(add);
        var windows = SmallButton("Windows", "Open up to four more chat windows, each showing what you choose");
        windows.Pressed += () => ShowWindowMenu(windows);
        _tabBar.AddChild(windows);
        _tabBar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _timeButton = SmallButton("Time", "Show timestamps (/timestamps)");
        _timeButton.ToggleMode = true;
        _timeButton.Toggled += on => SetTimestamps(on);
        _tabBar.AddChild(_timeButton);
        _tabBar.AddChild(new Grip(Grip.Kind.Resize, ResizeBy) { TooltipText = "Drag to resize the chat" });

        // AC++'s chat window (ACUI layouts/windows/chat): the thin border round a ground of #0B0A09,
        // the lines 4 in from the sides and 2 from the top in the chat font on 21-pixel lines, the
        // chain scrollbar at the right, Minimize and Expand at the lines' top right, and the input
        // row (32 high, 2 from the frame, 2 between its parts): the Chat box, the input, Send.
        _panel = new PanelContainer();
        _panel.AddThemeStyleboxOverride("panel", new ChatBox());
        AddChild(_panel);

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 2);
        _panel.AddChild(stack);

        var lines = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
        stack.AddChild(lines);
        _log = new ChatLog(_history);
        _log.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _log.ItemClicked += item => ItemClicked?.Invoke(item);
        _log.NameClicked += StartTell;
        lines.AddChild(_log);

        // Expand at the lines' top right, 2 in; Minimize 4 to its left.
        var expand = new AcuiButton("winbtn_expand") { TooltipText = "Expand" };
        expand.AnchorLeft = expand.AnchorRight = 1;
        expand.OffsetLeft = -2 - 24 - 14;
        expand.OffsetTop = 2;
        expand.Pressed += Expand;
        lines.AddChild(expand);
        var minimize = new AcuiButton("winbtn_minimize") { TooltipText = "Minimize (Enter brings it back)" };
        minimize.AnchorLeft = minimize.AnchorRight = 1;
        minimize.OffsetLeft = expand.OffsetLeft - 4 - 24;
        minimize.OffsetTop = 2;
        minimize.Pressed += () => SetMinimized(true);
        lines.AddChild(minimize);

        var inputRow = new MarginContainer();
        foreach (var side in new[] { "margin_left", "margin_right", "margin_bottom" })
            inputRow.AddThemeConstantOverride(side, 2);
        stack.AddChild(inputRow);
        _input = new ChatInput("Press Enter to chat, /help for commands");
        _input.Sent += Send;
        _input.Paged += _log.Scroll;
        inputRow.AddChild(_input);

        for (int i = 1; i <= ChatPopup.Count; i++)
        {
            var window = new ChatPopup(i, _history, new ChatBox());
            window.Log.ItemClicked += item => ItemClicked?.Invoke(item);
            window.Log.NameClicked += StartTell;
            window.Input.Sent += text =>
            {
                _titled = window; // @title typed here names this window
                Send(text);
                _titled = null;
            };
            _windows.Add(window);
        }
        WindowPlaces.Keep(this, "Chat");
        LoadConfig();
        foreach (var window in _windows) window.Changed += SaveConfig;
        ApplySize();
    }

    /// <summary>The extra window whose own line is being sent.</summary>
    private ChatPopup? _titled;

    /// <summary>The slash-command handler behind the input line (also usable by the world screen).</summary>
    public ChatCommands Commands { get; }

    /// <summary>True while the input line has focus, so the world should ignore the keyboard.</summary>
    public bool IsTyping => _input.IsTyping;

    public override void _EnterTree() => GameSettings.Changed += OnSettingChanged;

    public override void _Ready()
    {
        foreach (var window in _windows)
        {
            // Beside the chat, not inside it, and under the other windows.
            Callable.From(() =>
            {
                if (!IsInstanceValid(this) || !IsInsideTree()) { window.QueueFree(); return; }
                GetParent().AddChild(window);
                GetParent().MoveChild(window, GetIndex() + 1);
                window.Refresh();
            }).CallDeferred();
        }
        VisibilityChanged += () => { foreach (var window in _windows) { window.Allowed = Visible; window.Refresh(); } };
        // Hud pins the frame first; a saved position then overrides it.
        if (_savedPosition is { } saved) CallDeferred(MethodName.RestorePosition, saved);
    }

    private void RestorePosition(Vector2 saved)
    {
        if (WindowPlaces.Has(this)) return;
        var view = GetViewportRect().Size;
        Position = new Vector2(Mathf.Clamp(saved.X, 0, Mathf.Max(0, view.X - Size.X)), Mathf.Clamp(saved.Y, 0, Mathf.Max(0, view.Y - Size.Y)));
    }

    public void Append(ChatLine line)
    {
        Commands.NoteIncoming(line);
        if (Commands.Hides(line)) return;
        Commands.Log(line);

        var entry = new ChatEntry(line, DateTime.Now, ChatCategories.Of(line));
        _history.Enqueue(entry);
        if (_history.Count > ChatLog.HistoryLimit) _history.Dequeue();

        foreach (var window in _windows)
            if (window.IsOpen) window.Log.Append(entry);
        if (_log.Append(entry)) return;
        foreach (var tab in _tabs)
            if (tab != _active && (tab.Mask & entry.Category) != 0) tab.Button.Modulate = new Color(1.25f, 1.15f, 0.8f);
    }

    /// <summary>Opens the input line with "/t name, " so the player can type a tell.</summary>
    public void StartTell(string name)
    {
        if (name == "") return;
        OpenInput(ChatCommands.TellPrefix(name));
    }

    /// <summary>Starts a tell to whoever sent you the last one, or says that nobody has.</summary>
    private void ReplyToLast()
    {
        if (Commands.ReplyTarget is { Length: > 0 } name) StartTell(name);
        else Append(new ChatLine(ChatMessageType.System, "", "No one has sent you a tell."));
    }

    /// <summary>Opens the input line with <paramref name="text"/> in it, for the player to finish and send. What they are typing is left alone.</summary>
    public void Paste(string text)
    {
        if (!IsTyping || _input.IsEmpty) OpenInput(text.ReplaceLineEndings(" "));
    }

    public override void _Input(InputEvent e)
    {
        // "Open chat" from its keybinding; "/" opens it with a slash typed, unless "/" is bound to something.
        if (e is InputEventKey { Pressed: true, Echo: false } key && GetViewport().GuiGetFocusOwner() is null
            && (Keybinds.Matches(e, GameAction.ChatFocus)
                || (key.Keycode == Key.Slash && !Keybinds.Actions.Any(a => Keybinds.Matches(e, a.Id)))))
        {
            OpenInput(key.Keycode == Key.Slash && !Keybinds.Matches(e, GameAction.ChatFocus) ? "/" : "");
            GetViewport().SetInputAsHandled();
        }
        else if (IsVisibleInTree() && GetViewport().GuiGetFocusOwner() is null && Keybinds.Matches(e, GameAction.Reply))
        {
            ReplyToLast();
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton { Pressed: true } click && GetViewport().GuiGetFocusOwner() is { } field and (LineEdit or TextEdit)
                 && !field.GetGlobalRect().HasPoint(click.Position))
        {
            // Any text box lets go of the keyboard when you click away from it, so you can move again.
            field.ReleaseFocus();
        }
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && !_input.IsTyping
                 && GetViewport().GuiGetFocusOwner() is { } typing && Hud.IsTextField(typing))
        {
            typing.ReleaseFocus(); // Esc leaves another window's text box first; the next one closes the window
            GetViewport().SetInputAsHandled();
        }
    }

    private void OpenInput(string text)
    {
        SetMinimized(false);
        _input.Open(text);
    }

    // ------------------------------------------------------------------ tabs

    private void AddTab(string name, ChatCategory mask, bool removable, bool select = false)
    {
        var def = new TabDef(name, mask, removable);
        var tab = new Button
        {
            Text = name,
            ToggleMode = true,
            ButtonGroup = _tabGroup,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(64, 26),
            TooltipText = removable ? "Right-click to remove" : "",
        };
        AcuiArt.StyleTab(tab, 13, 8);
        tab.Pressed += () => Select(def);
        if (removable)
            tab.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) RemoveTab(def);
            };
        def.Button = tab;
        _tabs.Add(def);
        // Tabs sit after the move grip and before the "+" button.
        _tabBar.AddChild(tab);
        _tabBar.MoveChild(tab, _tabs.Count);
        if (select || _active is null) Select(def);
    }

    private void Select(TabDef tab)
    {
        if (_panel is not null) SetMinimized(false);
        _active = tab;
        tab.Button.ButtonPressed = true;
        tab.Button.Modulate = Colors.White;
        if (_log is not null) _log.Mask = tab.Mask;
    }

    private void RemoveTab(TabDef tab)
    {
        _tabs.Remove(tab);
        tab.Button.QueueFree();
        if (_active == tab) Select(_tabs[0]);
        SaveConfig();
    }

    /// <summary>Opens the editor for a new filter tab (the + button).</summary>
    public void ShowFilterEditor() => ChatFilterPopup.Ask(this, "New filter tab", "", ChatCategory.None, "Create tab", (title, mask) =>
    {
        AddTab(title, mask, removable: true, select: true);
        SaveConfig();
    });

    /// <summary>The four extra windows, ticked when open.</summary>
    private void ShowWindowMenu(Button under)
    {
        var menu = new PopupMenu();
        menu.AddThemeFontOverride("font", Palette.Serif);
        menu.AddThemeFontSizeOverride("font_size", 15);
        foreach (var window in _windows)
        {
            menu.AddCheckItem($"{window.Number}. {window.Title}", window.Number);
            menu.SetItemChecked(menu.GetItemIndex(window.Number), window.IsOpen);
        }
        menu.IdPressed += id => _windows[(int)id - 1].IsOpen ^= true;
        menu.PopupHide += () => menu.QueueFree();
        AddChild(menu);
        var at = under.GetScreenPosition();
        menu.Popup(new Rect2I((int)at.X, (int)at.Y, 0, 0));
        menu.Position = new Vector2I((int)at.X, (int)(at.Y - menu.Size.Y - 2));
    }

    /// <summary>The extra chat windows, 1 to 4.</summary>
    public IReadOnlyList<ChatPopup> Windows => _windows;

    private void SetTimestamps(bool on)
    {
        if (_timestamps == on) return;
        _timestamps = on;
        _timeButton.SetPressedNoSignal(on);
        ShowTimestamps();
        SaveConfig();
    }

    private void ShowTimestamps()
    {
        _log.Timestamps = _timestamps;
        foreach (var window in _windows) window.Log.Timestamps = _timestamps;
    }

    private void Send(string text)
    {
        if (Typed?.Invoke(text) == true) return; // a plugin's command
        if (text.StartsWith('/') && Command?.Invoke(text) == true) return; // world commands (/use, /usekey)
        Commands.TryHandle(text);
    }

    // ------------------------------------------------------------------ expand, minimize

    /// <summary>Expands the window unless it already is (Mag-Tools' "maximize chat on login").</summary>
    public void ExpandOnce()
    {
        if (_expandedBy <= 0 && IsInsideTree()) Expand();
    }

    /// <summary>Expand: the window grows upwards by half the screen's height; again restores it.</summary>
    private void Expand()
    {
        float bottom = Position.Y + Size.Y;
        if (_expandedBy > 0)
        {
            _size.Y -= _expandedBy;
            _expandedBy = 0;
        }
        else
        {
            var view = GetViewportRect().Size;
            _expandedBy = Mathf.Max(0, Mathf.Min(view.Y / 2, bottom - 40 - _size.Y));
            _size.Y += _expandedBy;
        }
        ApplySize();
        Position = new Vector2(Position.X, bottom - Size.Y);
    }

    /// <summary>Minimize hides the lines and input; the tabs, Enter or a tell bring them back.</summary>
    private void SetMinimized(bool minimized)
    {
        if (_panel.Visible != minimized) return;
        float bottom = Position.Y + Size.Y;
        _panel.Visible = !minimized;
        ResetSize();
        if (IsInsideTree()) Position = new Vector2(Position.X, bottom - Size.Y);
    }

    /// <summary>Gets first look at lines starting with "/"; returns true when it handled one (it is then not sent).</summary>
    public Func<string, bool>? Command { get; set; }

    /// <summary>Sees every typed line first; true takes it (plugins).</summary>
    public Func<string, bool>? Typed { get; set; }

    // ------------------------------------------------------------------ move and resize

    private void MoveBy(Vector2 delta)
    {
        _dragged = true;
        var view = GetViewportRect().Size;
        Position = new Vector2(Mathf.Clamp(Position.X + delta.X, 0, Mathf.Max(0, view.X - Size.X)),
            Mathf.Clamp(Position.Y + delta.Y, 0, Mathf.Max(0, view.Y - Size.Y)));
        WindowPlaces.Dragged(this);
    }

    /// <summary>The grip is the top-right corner: wider to the right, taller upwards, bottom edge fixed.</summary>
    private void ResizeBy(Vector2 delta)
    {
        _dragged = true;
        float bottom = Position.Y + Size.Y;
        _size = new Vector2(Mathf.Max(MinSize.X, _size.X + delta.X), Mathf.Clamp(_size.Y - delta.Y, MinSize.Y, Mathf.Max(MinSize.Y, bottom - 40)));
        ApplySize();
        Position = new Vector2(Position.X, bottom - Size.Y);
        WindowPlaces.Dragged(this);
    }

    /// <summary>The chat's size without what Expand added.</summary>
    public Vector2 ChosenSize
    {
        get => _size - new Vector2(0, _expandedBy);
        set
        {
            _expandedBy = 0;
            _size = value.Max(MinSize);
            ApplySize();
        }
    }

    private void ApplySize()
    {
        CustomMinimumSize = new Vector2(_size.X, 0);
        _panel.CustomMinimumSize = new Vector2(0, _size.Y);
        ResetSize();
    }

    // ------------------------------------------------------------------ settings

    private void LoadConfig()
    {
        var config = new ConfigFile();
        bool loaded = _persist && config.Load(ConfigPath) == Error.Ok;

        AddTab("General", ChatCategory.All, removable: false);
        AddTab("Combat", ChatCategory.Combat | ChatCategory.Magic, removable: false);
        AddTab("Tells", ChatCategory.Tell, removable: false);
        if (!loaded) return;

        _size = new Vector2((float)config.GetValue("layout", "width", _size.X), (float)config.GetValue("layout", "height", _size.Y));
        _size = new Vector2(Mathf.Max(MinSize.X, _size.X), Mathf.Max(MinSize.Y, _size.Y));
        if (config.HasSectionKey("layout", "x"))
            _savedPosition = new Vector2((float)config.GetValue("layout", "x"), (float)config.GetValue("layout", "y"));
        _timestamps = (bool)config.GetValue("chat", "timestamps", false);
        _timeButton.SetPressedNoSignal(_timestamps);
        ShowTimestamps();
        foreach (var window in _windows)
        {
            window.Title = (string)config.GetValue(window.Name, "title", window.Title);
            window.Log.Mask = (ChatCategory)(int)config.GetValue(window.Name, "mask", (int)window.Log.Mask);
            window.Input.Destination = (int)config.GetValue(window.Name, "destination", 0);
            window.IsOpen = (bool)config.GetValue(window.Name, "open", false);
        }

        var names = (string[])config.GetValue("tabs", "names", Array.Empty<string>());
        var masks = (int[])config.GetValue("tabs", "masks", Array.Empty<int>());
        for (int i = 0; i < Math.Min(names.Length, masks.Length); i++)
            AddTab(names[i], (ChatCategory)masks[i], removable: true);
        Select(_tabs[0]);
    }

    private void SaveConfig()
    {
        if (!_persist) return;
        var config = new ConfigFile();
        config.SetValue("layout", "width", _size.X);
        config.SetValue("layout", "height", _size.Y);
        if (_dragged && IsInsideTree())
        {
            config.SetValue("layout", "x", Position.X);
            config.SetValue("layout", "y", Position.Y);
        }
        else if (_savedPosition is { } saved)
        {
            config.SetValue("layout", "x", saved.X);
            config.SetValue("layout", "y", saved.Y);
        }
        config.SetValue("chat", "timestamps", _timestamps);
        var custom = _tabs.Where(t => t.Removable).ToList();
        config.SetValue("tabs", "names", custom.Select(t => t.Name).ToArray());
        config.SetValue("tabs", "masks", custom.Select(t => (int)t.Mask).ToArray());
        foreach (var window in _windows)
        {
            config.SetValue(window.Name, "title", window.Title);
            config.SetValue(window.Name, "mask", (int)window.Log.Mask);
            config.SetValue(window.Name, "destination", window.Input.Destination);
            config.SetValue(window.Name, "open", window.IsOpen);
        }
        config.Save(ConfigPath);
    }

    private void OnSettingChanged(string name)
    {
        if (name is nameof(GameSettings.ChatTextSize) or "*")
        {
            _log.ApplyTextSize();
            _input.ApplyTextSize();
            foreach (var window in _windows) { window.Log.ApplyTextSize(); window.Input.ApplyTextSize(); }
        }
    }

    public override void _ExitTree()
    {
        SaveConfig(); // while the extra windows are still there
        GameSettings.Changed -= OnSettingChanged;
    }

    /// <summary>
    /// AC++'s chat ground (#0B0A09) inside the thin border. Kept a little see-through, Virindi's
    /// Inactive Opacity, so the world shows behind the text.
    /// </summary>
    private sealed partial class ChatBox : StyleBox
    {
        private static readonly Color Ground = Color.FromHtml("#0B0A09") with { A = 0.82f };

        public ChatBox()
        {
            ContentMarginLeft = ContentMarginRight = ContentMarginTop = ContentMarginBottom = 2;
        }

        public override void _Draw(Rid canvasItem, Rect2 rect)
        {
            RenderingServer.CanvasItemAddRect(canvasItem, rect.Grow(-2), Ground);
            var dark = new Color(0, 0, 0, 0.85f);
            var line = Palette.ThinLine;
            float x = rect.Position.X, y = rect.Position.Y, w = rect.Size.X, h = rect.Size.Y;
            void R(float rx, float ry, float rw, float rh, Color c) => RenderingServer.CanvasItemAddRect(canvasItem, new Rect2(rx, ry, rw, rh), c);
            R(x + 2, y, w - 4, 1, dark); R(x + 2, y + h - 1, w - 4, 1, dark); R(x, y + 2, 1, h - 4, dark); R(x + w - 1, y + 2, 1, h - 4, dark);
            R(x + 2, y + 1, w - 4, 1, line); R(x + 2, y + h - 2, w - 4, 1, line); R(x + 1, y + 2, 1, h - 4, line); R(x + w - 2, y + 2, 1, h - 4, line);
            foreach (var (cx, cy, dx, dy) in new[] { (x, y, 1f, 1f), (x + w - 1, y, -1f, 1f), (x, y + h - 1, 1f, -1f), (x + w - 1, y + h - 1, -1f, -1f) })
            {
                R(cx + dx, cy, 1, 1, new Color(0, 0, 0, 0.78f));
                R(cx, cy + dy, 1, 1, new Color(0, 0, 0, 0.78f));
                R(cx + dx, cy + dy, 1, 1, line with { A = 0.79f });
            }
        }
    }

    internal static Button SmallButton(string text, string tooltip)
    {
        var button = new Button { Text = text, TooltipText = tooltip, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(30, 24), SizeFlagsVertical = SizeFlags.ShrinkEnd };
        return AcuiArt.LowButton(button, 13);
    }
}
