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
    private readonly Button _destinationBox;
    private int _destination;
    private float _expandedBy;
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
        Commands.TitleRequested += title => { if (_active is { } tab) tab.Button.Text = title; };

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
        _log = new RichTextLabel
        {
            ScrollFollowing = true,
            SelectionEnabled = true,
            FocusMode = FocusModeEnum.None,
            MetaUnderlined = false,
        };
        _log.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _log.AddThemeFontOverride("normal_font", ThemeDB.FallbackFont);
        _log.AddThemeColorOverride("font_outline_color", Colors.Black);
        _log.AddThemeConstantOverride("outline_size", 2);
        _log.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = 4, ContentMarginTop = 2, ContentMarginRight = 2 });
        _log.MetaClicked += meta =>
        {
            string m = meta.AsString();
            if (m.StartsWith(ItemMeta) && uint.TryParse(m[ItemMeta.Length..], out uint item)) ItemClicked?.Invoke(item);
            else StartTell(m);
        };
        lines.AddChild(_log);
        AcuiArt.ChainScrollBar(_log.GetVScrollBar());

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
        var input = new HBoxContainer();
        input.AddThemeConstantOverride("separation", 2);
        inputRow.AddChild(input);
        _destinationBox = new Button { FocusMode = FocusModeEnum.None, TooltipText = "Where your chat goes", CustomMinimumSize = new Vector2(0, 32) };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
            _destinationBox.AddThemeStyleboxOverride(state, AcuiArt.Nine("input", 10, 6, 24, 6));
        _destinationBox.AddThemeFontOverride("font", Palette.Serif);
        _destinationBox.AddThemeFontSizeOverride("font_size", 15);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            _destinationBox.AddThemeColorOverride(c, Palette.Ink);
        _destinationBox.AddThemeConstantOverride("outline_size", 0);
        _destinationBox.AddThemeColorOverride("font_shadow_color", Colors.Black);
        _destinationBox.AddThemeConstantOverride("shadow_offset_y", 1);
        _destinationBox.Draw += DrawDestinationArrow;
        _destinationBox.Pressed += ShowDestinations;
        input.AddChild(_destinationBox);
        _input = new LineEdit { PlaceholderText = "Press Enter to chat, /help for commands", CustomMinimumSize = new Vector2(0, 32), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _input.AddThemeStyleboxOverride("normal", AcuiArt.Nine("input", 10, 6, 10, 6));
        _input.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _input.TextSubmitted += Submit;
        _input.GuiInput += InputKey;
        input.AddChild(_input);
        ApplyTextSize();
        var send = new Button { Text = "Send", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(96, 32) };
        send.AddThemeFontOverride("font", Palette.Serif);
        send.AddThemeFontSizeOverride("font_size", 15);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            send.AddThemeColorOverride(c, Palette.Ink);
        send.AddThemeConstantOverride("outline_size", 0);
        send.AddThemeColorOverride("font_shadow_color", Colors.Black);
        send.AddThemeConstantOverride("shadow_offset_y", 1);
        send.Pressed += () => Submit(_input.Text);
        input.AddChild(send);
        SetDestination(0);

        LoadConfig();
        ApplySize();
    }

    /// <summary>The slash-command handler behind the input line (also usable by the world screen).</summary>
    public ChatCommands Commands { get; }

    /// <summary>True while the input line has focus, so the world should ignore the keyboard.</summary>
    public bool IsTyping => _input.HasFocus();

    public override void _EnterTree() => GameSettings.Changed += OnSettingChanged;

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
        if (Commands.Hides(line)) return;
        Commands.Log(line);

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

    /// <summary>Starts a tell to whoever sent you the last one, or says that nobody has.</summary>
    private void ReplyToLast()
    {
        if (Commands.ReplyTarget is { Length: > 0 } name) StartTell(name);
        else Append(new ChatLine(ChatMessageType.System, "", "No one has sent you a tell."));
    }

    /// <summary>Opens the input line with <paramref name="text"/> in it, for the player to finish and send. What they are typing is left alone.</summary>
    public void Paste(string text)
    {
        if (!IsTyping || _input.Text == "") OpenInput(text.ReplaceLineEndings(" "));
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
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && !_input.HasFocus()
                 && GetViewport().GuiGetFocusOwner() is { } typing && Hud.IsTextField(typing))
        {
            typing.ReleaseFocus(); // Esc leaves another window's text box first; the next one closes the window
            GetViewport().SetInputAsHandled();
        }
    }

    private void OpenInput(string text)
    {
        SetMinimized(false);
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
        if (_panel is not null) SetMinimized(false);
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
        _log.PushColor(ChatStyle.Of(entry.Line, entry.Category));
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

        if (!text.StartsWith('/') && !text.StartsWith('@') && Destinations[_destination].Prefix is { Length: > 0 } prefix)
            text = prefix + " " + text;
        _sent.Remove(text);
        _sent.Add(text);
        if (_sent.Count > SentLimit) _sent.RemoveAt(0);
        if (Typed?.Invoke(text) == true) return; // a plugin's command
        if (text.StartsWith('/') && Command?.Invoke(text) == true) return; // world commands (/use, /usekey)
        Commands.TryHandle(text);
    }

    // ------------------------------------------------------------------ destination, expand, minimize

    /// <summary>The Chat box's destinations: AC++'s short names and the command each line is sent with.</summary>
    private static readonly (string Short, string Name, string Prefix)[] Destinations =
    [
        ("Chat", "Say", ""), ("Fell", "Fellowship", "/f"), ("Alg", "Allegiance", "/a"), ("Pat", "Patron", "/p"),
        ("Vas", "Vassals", "/v"), ("Mon", "Monarch", "/m"), ("Cov", "Co-Vassals", "/c"), ("Gen", "General", "/general"),
        ("Trade", "Trade", "/trade"), ("LFG", "Looking for Group", "/lfg"), ("RP", "Roleplay", "/roleplay"),
        ("Soc", "Society", "/society"), ("Olth", "Olthoi", "/olthoi"), ("Tell", "Reply to Last Tell", "/r"),
    ];

    private void SetDestination(int index)
    {
        _destination = index;
        var (shortName, name, _) = Destinations[index];
        _destinationBox.Text = shortName;
        _destinationBox.TooltipText = $"Chat goes to: {name}. Click to change.";
        float width = Palette.Serif.GetStringSize(shortName, HorizontalAlignment.Left, -1, 15).X;
        _destinationBox.CustomMinimumSize = new Vector2(MathF.Ceiling(width) + 10 + 24, 32);
    }

    /// <summary>The Chat box's gold arrow pointing right (#E0C77E), 6 wide and 11 high.</summary>
    private void DrawDestinationArrow()
    {
        var box = _destinationBox;
        float x = box.Size.X - 16, y = MathF.Round(box.Size.Y / 2) - 5;
        var gold = Color.FromHtml("#E0C77E");
        for (int i = 0; i < 6; i++) box.DrawRect(new Rect2(x + i, y + i, 1, 11 - 2 * i), gold);
    }

    private void ShowDestinations()
    {
        var menu = new PopupMenu();
        menu.AddThemeFontOverride("font", Palette.Serif);
        menu.AddThemeFontSizeOverride("font_size", 15);
        for (int i = 0; i < Destinations.Length; i++)
        {
            menu.AddRadioCheckItem(Destinations[i].Name, i);
            menu.SetItemChecked(i, i == _destination);
        }
        menu.IdPressed += id => SetDestination((int)id);
        menu.PopupHide += () => menu.QueueFree();
        AddChild(menu);
        var at = _destinationBox.GetScreenPosition();
        menu.Popup(new Rect2I((int)at.X, (int)(at.Y - 8), 0, 0));
        menu.Position = new Vector2I((int)at.X, (int)(at.Y - menu.Size.Y - 2));
    }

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

    /// <summary>
    /// The lines in the chosen size, spaced as AC++ draws the game's font (16 on 21-pixel lines),
    /// and what you type as large as its box allows.
    /// </summary>
    private void ApplyTextSize()
    {
        int size = GameSettings.Current.ChatTextSize, lineHeight = (int)MathF.Round(size * 21 / 16f);
        _log.AddThemeFontSizeOverride("normal_font_size", size);
        _log.AddThemeConstantOverride("line_separation", Math.Max(0, lineHeight - (int)Math.Ceiling(ThemeDB.FallbackFont.GetHeight(size))));
        if (size == GameSettings.DefaultChatTextSize) _input.RemoveThemeFontSizeOverride("font_size");
        else _input.AddThemeFontSizeOverride("font_size", Math.Min(size, 18));
    }

    private void OnSettingChanged(string name)
    {
        if (name is nameof(GameSettings.ChatTextSize) or "*") ApplyTextSize();
    }

    public override void _ExitTree() => GameSettings.Changed -= OnSettingChanged;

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

    private static Button SmallButton(string text, string tooltip)
    {
        var button = new Button { Text = text, TooltipText = tooltip, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(30, 24), SizeFlagsVertical = SizeFlags.ShrinkEnd };
        return AcuiArt.LowButton(button, 13);
    }
}
