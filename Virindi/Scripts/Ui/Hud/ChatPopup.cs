using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Social;

namespace Virindi.Ui.Hud;

/// <summary>
/// One of the four extra chat windows: its own title, its own choice of what to show, and a line of
/// its own to type in. The chat frame makes them, feeds them and remembers them. Drag it by its
/// title bar and resize it by the corner; both are kept with the character's window places.
/// </summary>
public partial class ChatPopup : VBoxContainer, IResizableWindow
{
    public const int Count = 4;
    private static readonly Vector2 MinSize = new(260, 90);

    /// <summary>What each shows until the player chooses.</summary>
    private static readonly (string Title, ChatCategory Mask)[] Usual =
    [
        ("Tells", ChatCategory.Tell), ("Group", ChatCategory.Fellowship | ChatCategory.Allegiance),
        ("Channels", ChatCategory.Rooms), ("Combat", ChatCategory.Combat | ChatCategory.Magic),
    ];

    private readonly Label _title;
    private readonly PanelContainer _panel;
    private Vector2 _size = new(400, 170);
    private bool _open, _placed;

    public ChatPopup(int number, IReadOnlyCollection<ChatEntry> history, StyleBox ground)
    {
        Number = number;
        Name = $"ChatWindow{number}";
        Visible = false;
        AddThemeConstantOverride("separation", 0);
        WindowPlaces.Keep(this, Name);

        var bar = new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Move };
        bar.AddThemeConstantOverride("separation", 2);
        bar.GuiInput += e =>
        {
            if (e is InputEventMouseMotion { ButtonMask: MouseButtonMask.Left } m) MoveBy(m.Relative);
            else if (e is InputEventMouseButton { Pressed: true }) MoveToFront();
        };
        AddChild(bar);
        bar.AddChild(new Grip(Grip.Kind.Move, MoveBy) { TooltipText = "Drag to move this window" });
        _title = new Label { Text = Usual[number - 1].Title, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, MouseFilter = MouseFilterEnum.Ignore };
        _title.AddThemeFontOverride("font", Palette.Serif);
        _title.AddThemeFontSizeOverride("font_size", 14);
        _title.AddThemeColorOverride("font_color", HudArt.Gold);
        _title.AddThemeColorOverride("font_outline_color", Colors.Black);
        _title.AddThemeConstantOverride("outline_size", 4);
        bar.AddChild(_title);
        var filter = ChatFrame.SmallButton("Show", "Choose what this window shows, and its name (@title name here does that too)");
        filter.Pressed += () => ChatFilterPopup.Ask(this, "Chat window", _title.Text, Log.Mask, "Keep", (title, mask) =>
        {
            Title = title;
            Log.Mask = mask;
            Changed?.Invoke();
        });
        bar.AddChild(filter);
        var close = ChatFrame.SmallButton("X", "Close this window");
        close.Pressed += () => IsOpen = false;
        bar.AddChild(close);
        bar.AddChild(new Grip(Grip.Kind.Resize, ResizeBy) { TooltipText = "Drag to resize this window" });

        _panel = new PanelContainer();
        _panel.AddThemeStyleboxOverride("panel", ground);
        AddChild(_panel);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 2);
        _panel.AddChild(stack);
        Log = new ChatLog(history) { SizeFlagsVertical = SizeFlags.ExpandFill, Mask = Usual[number - 1].Mask };
        stack.AddChild(Log);
        Input = new ChatInput("");
        Input.Paged += Log.Scroll;
        stack.AddChild(Input);
        ApplySize();
    }

    /// <summary>1 to 4.</summary>
    public int Number { get; }
    public ChatLog Log { get; }
    public ChatInput Input { get; }

    /// <summary>Opened, closed, renamed or its filter changed: worth saving.</summary>
    public event Action? Changed;

    public string Title
    {
        get => _title.Text;
        set => _title.Text = value;
    }

    /// <summary>Whether the player has it open. It is still hidden while the chat itself is.</summary>
    public bool IsOpen
    {
        get => _open;
        set
        {
            if (_open == value) return;
            _open = value;
            if (value) Log.Rebuild();
            Refresh();
            Changed?.Invoke();
        }
    }

    /// <summary>False while a plugin's chat stands in for Virindi's.</summary>
    public bool Allowed { get; set; } = true;

    public void Refresh()
    {
        if (_open && !_placed && IsInsideTree())
        {
            // Beside the chat: two across, two up.
            _placed = true;
            var view = GetViewportRect().Size;
            int across = (Number - 1) % 2, up = (Number - 1) / 2;
            Position = new Vector2(Math.Clamp(492 + 410 * across, 0, Math.Max(0, view.X - _size.X)), Math.Max(0, view.Y - 330 - 210 * up));
        }
        Visible = _open && Allowed;
    }

    public Vector2 ChosenSize
    {
        get => _size;
        set
        {
            _size = value.Max(MinSize);
            ApplySize();
        }
    }

    private void MoveBy(Vector2 delta)
    {
        if (GameSettings.Current.LockWindows) return;
        var view = GetViewportRect().Size;
        Position = (Position + delta).Clamp(Vector2.Zero, (view - Size).Max(Vector2.Zero));
        WindowPlaces.Dragged(this);
    }

    /// <summary>The grip is the top-right corner, as on the chat itself: the bottom edge stays.</summary>
    private void ResizeBy(Vector2 delta)
    {
        float bottom = Position.Y + Size.Y;
        _size = new Vector2(MathF.Max(MinSize.X, _size.X + delta.X), Mathf.Clamp(_size.Y - delta.Y, MinSize.Y, MathF.Max(MinSize.Y, bottom - 40)));
        ApplySize();
        Position = new Vector2(Position.X, bottom - Size.Y);
        WindowPlaces.Dragged(this);
    }

    private void ApplySize()
    {
        CustomMinimumSize = new Vector2(_size.X, 0);
        _panel.CustomMinimumSize = new Vector2(0, _size.Y);
        ResetSize();
    }
}
