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
/// in user://chat.cfg. Main thread only.
/// </summary>
public partial class ChatFrame : VBoxContainer
{
    private const int HistoryLimit = 1000;
    /// <summary>How far past the limit the visible log may grow before it is rebuilt from history.</summary>
    private const int TrimSlack = 100;
    private const int SentLimit = 50;
    private const string ConfigPath = "user://chat.cfg";
    private static readonly Vector2 MinSize = new(320, 120);

    private sealed record Entry(ChatLine Line, DateTime Time, ChatCategory Category);

    private const string ItemMeta = "item:";
    private static readonly Color ItemLink = new(0.55f, 0.80f, 1f);

    /// <summary>An item's name was clicked in a summary line (its guid).</summary>
    public event Action<uint>? ItemClicked;
    private sealed class TabDef(string name, ChatCategory mask, bool removable)
    {
        public string Name { get; } = name;
        public ChatCategory Mask { get; } = mask;
        public bool Removable { get; } = removable;
        public Button Button = null!;
    }

    private readonly Queue<Entry> _history = new();
    private readonly List<string> _sent = new();
    private readonly List<TabDef> _tabs = new();
    private readonly HBoxContainer _tabBar;
    private readonly ButtonGroup _tabGroup = new();
    private readonly PanelContainer _panel;
    private readonly RichTextLabel _log;
    private readonly LineEdit _input;
    private readonly Button _timeButton;
    private TabDef _active = null!;
    private int _shown;
    private int _sentCursor = -1;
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
        Commands.ClearRequested += () => { _history.Clear(); Rebuild(); };
        Commands.TimestampsToggled += () => SetTimestamps(!_timestamps);

        AddThemeConstantOverride("separation", 0);

        _tabBar = new HBoxContainer();
        _tabBar.AddThemeConstantOverride("separation", 2);
        AddChild(_tabBar);

        _tabBar.AddChild(new Grip(Grip.Kind.Move, MoveBy) { TooltipText = "Drag to move the chat" });

        var add = SmallButton("+", "New filter tab");
        add.Pressed += ShowFilterEditor;
        _tabBar.AddChild(add);
        _tabBar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _timeButton = SmallButton("Time", "Show timestamps (/timestamps)");
        _timeButton.ToggleMode = true;
        _timeButton.Toggled += on => SetTimestamps(on);
        _tabBar.AddChild(_timeButton);
        _tabBar.AddChild(new Grip(Grip.Kind.Resize, ResizeBy) { TooltipText = "Drag to resize the chat" });

        _panel = new PanelContainer();
        // ACUI's chat window: a plain ground with the thin border, no stone.
        _panel.AddThemeStyleboxOverride("panel", Palette.ThinBox(PanelGround, margin: 6));
        AddChild(_panel);

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 4);
        _panel.AddChild(stack);

        _log = new RichTextLabel
        {
            ScrollFollowing = true,
            SelectionEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FocusMode = FocusModeEnum.None,
            MetaUnderlined = false,
        };
        _log.AddThemeFontSizeOverride("normal_font_size", 14);
        _log.AddThemeColorOverride("font_outline_color", Colors.Black);
        _log.AddThemeConstantOverride("outline_size", 3);
        _log.MetaClicked += meta =>
        {
            string m = meta.AsString();
            if (m.StartsWith(ItemMeta) && uint.TryParse(m[ItemMeta.Length..], out uint item)) ItemClicked?.Invoke(item);
            else StartTell(m);
        };
        stack.AddChild(_log);
        AcuiArt.ChainScrollBar(_log.GetVScrollBar());

        _input = new LineEdit { PlaceholderText = "Press Enter to chat, /help for commands", CustomMinimumSize = new Vector2(0, 30) };
        _input.TextSubmitted += Submit;
        _input.GuiInput += InputKey;
        stack.AddChild(_input);

        LoadConfig();
        ApplySize();
    }

    /// <summary>The slash-command handler behind the input line (also usable by the world screen).</summary>
    public ChatCommands Commands { get; }

    /// <summary>True while the input line has focus, so the world should ignore the keyboard.</summary>
    public bool IsTyping => _input.HasFocus();

    public override void _Ready()
    {
        // Hud pins the frame first; a saved position then overrides it.
        if (_savedPosition is { } saved) CallDeferred(MethodName.RestorePosition, saved);
    }

    private void RestorePosition(Vector2 saved)
    {
        var view = GetViewportRect().Size;
        Position = new Vector2(Mathf.Clamp(saved.X, 0, Mathf.Max(0, view.X - Size.X)), Mathf.Clamp(saved.Y, 0, Mathf.Max(0, view.Y - Size.Y)));
    }

    public void Append(ChatLine line)
    {
        Commands.NoteIncoming(line);
        if (Commands.IsSquelched(line.Sender)) return;

        var entry = new Entry(line, DateTime.Now, ChatCategories.Of(line));
        _history.Enqueue(entry);
        if (_history.Count > HistoryLimit) _history.Dequeue();

        if ((_active.Mask & entry.Category) == 0)
        {
            foreach (var tab in _tabs)
                if (tab != _active && (tab.Mask & entry.Category) != 0) tab.Button.Modulate = new Color(1.25f, 1.15f, 0.8f);
            return;
        }
        if (_shown >= HistoryLimit + TrimSlack) Rebuild();
        else Write(entry);
    }

    /// <summary>Opens the input line with "/t name, " so the player can type a tell.</summary>
    public void StartTell(string name)
    {
        if (name == "") return;
        OpenInput(ChatCommands.TellPrefix(name));
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } key && GetViewport().GuiGetFocusOwner() is null
            && key.Keycode is Key.Enter or Key.KpEnter or Key.Slash)
        {
            OpenInput(key.Keycode == Key.Slash ? "/" : "");
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton { Pressed: true } click && _input.HasFocus()
                 && !_input.GetGlobalRect().HasPoint(click.Position))
        {
            _input.ReleaseFocus();
        }
    }

    private void OpenInput(string text)
    {
        _input.GrabFocus();
        _input.Edit();
        if (text != "")
        {
            _input.Text = text;
            _input.CaretColumn = text.Length;
        }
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
        _active = tab;
        tab.Button.ButtonPressed = true;
        tab.Button.Modulate = Colors.White;
        Rebuild();
    }

    private void RemoveTab(TabDef tab)
    {
        _tabs.Remove(tab);
        tab.Button.QueueFree();
        if (_active == tab) Select(_tabs[0]);
        SaveConfig();
    }

    /// <summary>Opens the editor for a new filter tab (the + button).</summary>
    public void ShowFilterEditor()
    {
        var popup = new PopupPanel { Title = "New filter tab" };
        var frame = AcuiArt.Window(titleHeight: 0, side: 14, bottom: 14);
        frame.ContentMarginTop = 12;
        frame.Shadow = false;
        popup.AddThemeStyleboxOverride("panel", frame);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 6);
        popup.AddChild(stack);

        stack.AddChild(Screen.Caption("Tab name"));
        var name = new LineEdit { PlaceholderText = "e.g. Trade", CustomMinimumSize = new Vector2(220, 30) };
        stack.AddChild(name);
        stack.AddChild(Screen.Caption("Show"));
        var grid = new GridContainer { Columns = 2 };
        stack.AddChild(grid);
        var boxes = new List<(CheckBox Box, ChatCategory Category)>();
        foreach (var (category, label) in ChatCategories.Named)
        {
            var box = new CheckBox { Text = label, FocusMode = FocusModeEnum.None };
            box.AddThemeColorOverride("font_color", ChatStyle.Of(category));
            box.AddThemeColorOverride("font_pressed_color", ChatStyle.Of(category));
            box.AddThemeColorOverride("font_hover_pressed_color", ChatStyle.Of(category).Lightened(0.25f));
            grid.AddChild(box);
            boxes.Add((box, category));
        }
        var create = new Button { Text = "Create tab", CustomMinimumSize = new Vector2(0, 30) };
        create.Pressed += () =>
        {
            var mask = boxes.Where(b => b.Box.ButtonPressed).Aggregate(ChatCategory.None, (m, b) => m | b.Category);
            string title = name.Text.Trim();
            if (title == "" || mask == ChatCategory.None) return;
            AddTab(title, mask, removable: true, select: true);
            SaveConfig();
            popup.QueueFree();
        };
        stack.AddChild(create);

        popup.PopupHide += () => { if (IsInstanceValid(popup)) popup.QueueFree(); };
        AddChild(popup);
        popup.PopupCentered();
        name.GrabFocus();
    }

    // ------------------------------------------------------------------ log

    private void Rebuild()
    {
        _log.Clear();
        _shown = 0;
        foreach (var entry in _history)
            if ((_active.Mask & entry.Category) != 0) Write(entry);
    }

    private void Write(Entry entry)
    {
        if (_shown > 0) _log.Newline();
        if (_timestamps)
        {
            _log.PushColor(ChatStyle.Timestamp);
            _log.AddText($"[{entry.Time:HH:mm}] ");
            _log.Pop();
        }
        _log.PushColor(ChatStyle.Of(entry.Category));
        if (entry.Line is { Item: { } item, ItemName: { Length: > 0 } itemName } && entry.Line.Text.StartsWith(itemName))
        {
            // An item summary: the name is a link that opens the item's inspect window.
            _log.PushColor(ItemLink);
            _log.PushMeta(ItemMeta + item, RichTextLabel.MetaUnderline.OnHover, "Inspect");
            _log.AddText(itemName);
            _log.Pop();
            _log.Pop();
            _log.AddText(entry.Line.Text[itemName.Length..]);
            _log.Pop();
            _shown++;
            return;
        }
        var (before, name, after) = ChatStyle.Parts(entry.Line);
        _log.AddText(before);
        if (name != "")
        {
            _log.PushMeta(name, RichTextLabel.MetaUnderline.OnHover, $"Send {name} a tell");
            _log.AddText(name);
            _log.Pop();
        }
        _log.AddText(after);
        _log.Pop();
        _shown++;
    }

    private void SetTimestamps(bool on)
    {
        if (_timestamps == on) return;
        _timestamps = on;
        _timeButton.SetPressedNoSignal(on);
        Rebuild();
        SaveConfig();
    }

    // ------------------------------------------------------------------ input line

    private void Submit(string text)
    {
        _input.Clear();
        _input.ReleaseFocus();
        _sentCursor = -1;
        text = text.Trim();
        if (text == "") return;

        _sent.Remove(text);
        _sent.Add(text);
        if (_sent.Count > SentLimit) _sent.RemoveAt(0);
        if (text.StartsWith('/') && Command?.Invoke(text) == true) return; // world commands (/use, /usekey)
        Commands.TryHandle(text);
    }

    /// <summary>Gets first look at lines starting with "/"; returns true when it handled one (it is then not sent).</summary>
    public Func<string, bool>? Command { get; set; }

    private void InputKey(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } key) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                _input.ReleaseFocus();
                break;
            case Key.Up when _sent.Count > 0:
                _sentCursor = _sentCursor < 0 ? _sent.Count - 1 : Math.Max(0, _sentCursor - 1);
                Recall();
                break;
            case Key.Down when _sentCursor >= 0:
                _sentCursor++;
                if (_sentCursor >= _sent.Count) { _sentCursor = -1; _input.Clear(); }
                else Recall();
                break;
            case Key.Pageup:
                Scroll(-1);
                break;
            case Key.Pagedown:
                Scroll(1);
                break;
            default:
                return;
        }
        _input.AcceptEvent();
    }

    private void Recall()
    {
        _input.Text = _sent[_sentCursor];
        _input.CaretColumn = _input.Text.Length;
    }

    private void Scroll(int pages)
    {
        var bar = _log.GetVScrollBar();
        bar.Value += pages * _log.Size.Y * 0.9f;
    }

    // ------------------------------------------------------------------ move and resize

    private void MoveBy(Vector2 delta)
    {
        _dragged = true;
        var view = GetViewportRect().Size;
        Position = new Vector2(Mathf.Clamp(Position.X + delta.X, 0, Mathf.Max(0, view.X - Size.X)),
            Mathf.Clamp(Position.Y + delta.Y, 0, Mathf.Max(0, view.Y - Size.Y)));
    }

    /// <summary>The grip is the top-right corner: wider to the right, taller upwards, bottom edge fixed.</summary>
    private void ResizeBy(Vector2 delta)
    {
        _dragged = true;
        float bottom = Position.Y + Size.Y;
        _size = new Vector2(Mathf.Max(MinSize.X, _size.X + delta.X), Mathf.Clamp(_size.Y - delta.Y, MinSize.Y, Mathf.Max(MinSize.Y, bottom - 40)));
        ApplySize();
        Position = new Vector2(Position.X, bottom - Size.Y);
    }

    private void ApplySize()
    {
        CustomMinimumSize = new Vector2(_size.X, 0);
        _panel.CustomMinimumSize = new Vector2(0, _size.Y);
        ResetSize();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) SaveConfig();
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
        config.Save(ConfigPath);
    }

    /// <summary>The chat's own ground: dark and see-through, so the world shows behind the text.</summary>
    private static readonly Color PanelGround = new(0.03f, 0.025f, 0.02f, 0.72f);

    private static Button SmallButton(string text, string tooltip)
    {
        var button = new Button { Text = text, TooltipText = tooltip, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(30, 24), SizeFlagsVertical = SizeFlags.ShrinkEnd };
        return AcuiArt.LowButton(button, 13);
    }
}
