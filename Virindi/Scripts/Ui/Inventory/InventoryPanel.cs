using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// A movable window in the HUD style: a title bar you drag by, a close button, and a body.
/// Drawn from ACUI's framed window (<see cref="AcuiArt.Window"/>): frame_thin, stone, titlebar, winbtn_close.
/// </summary>
public partial class InventoryPanel : PanelContainer
{
    private readonly Label _title;
    private readonly Label _status;
    private bool _dragging;

    public InventoryPanel(string title)
    {
        AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 10, bottom: 10));
        MouseFilter = MouseFilterEnum.Stop;

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        // The title row fills ACUI's title bar: title, status, close; drag by it.
        var bar = Palette.TitleRow(title, out _title);
        bar.MouseFilter = MouseFilterEnum.Pass;
        bar.GuiInput += OnTitleInput;
        column.AddChild(bar);

        _status = new Label { MouseFilter = MouseFilterEnum.Pass, VerticalAlignment = VerticalAlignment.Center };
        _status.AddThemeColorOverride("font_color", Palette.TextDim);
        _status.AddThemeFontSizeOverride("font_size", 12);
        bar.AddChild(_status);

        var close = AcuiArt.CloseButton();
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += OnClosePressed;
        bar.AddChild(close);

        Body = new VBoxContainer();
        Body.AddThemeConstantOverride("separation", 6);
        column.AddChild(Body);
        WindowPlaces.Keep(this);
    }

    /// <summary>Where subclasses put their contents.</summary>
    protected VBoxContainer Body { get; }

    public string Title
    {
        get => _title.Text;
        set => _title.Text = value;
    }

    /// <summary>Small dim text beside the title (burden, slots used).</summary>
    public string Status
    {
        get => _status.Text;
        set => _status.Text = value;
    }

    /// <summary>Raised when the close button is pressed (after the window hides).</summary>
    public event Action? Closed;

    protected virtual void OnClosePressed()
    {
        Visible = false;
        Closed?.Invoke();
    }

    private void OnTitleInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            _dragging = button.Pressed;
            if (button.Pressed) MoveToFront();
        }
        else if (e is InputEventMouseMotion motion && _dragging && !GameSettings.Current.LockWindows)
        {
            var viewport = GetViewportRect().Size;
            Position = (Position + motion.Relative).Clamp(Vector2.Zero, (viewport - Size).Max(Vector2.Zero));
            WindowPlaces.Dragged(this);
        }
    }
}
