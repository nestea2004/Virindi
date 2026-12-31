using Godot;

namespace Virindi.Ui.Inspect;

/// <summary>
/// AC++'s Examine window (layouts/windows/examine), shared by the item and creature cards: 368
/// wide (360 inside), as tall as the screen allows up to 1107, the frame on stone with the title
/// bar across the top (the name bold 17 gold, centred, cut with an ellipsis) and the close button.
/// The content keeps 12 from the frame at the left and 12 before the scrollbar's place at the
/// right, whether or not the chain scrollbar shows: value rows 28 high (label 15 in ink, value
/// bold 15 green at the right), text 15 on lines 21 apart with 8 between paragraphs, group
/// headings bold 15 gold centred, 13 above and 9 under. Drag it by its title bar.
/// </summary>
public abstract partial class ExamineWindow : Control
{
    public const float Width = 368, MaxHeight = 1107, MinHeight = 248;
    protected const float TextWidth = 322;

    private readonly AcppFrame _frame = new() { TitleBar = true, BodyTop = 44 };
    private readonly Label _title;
    private readonly ScrollContainer _scroll;
    private readonly MarginContainer _margin;
    private bool _dragging;

    /// <summary>The content, top to bottom: add rows, headings and text with the helpers.</summary>
    protected readonly VBoxContainer Body = new() { MouseFilter = MouseFilterEnum.Pass };

    protected ExamineWindow()
    {
        Theme = Palette.CreateTheme();
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(Width, MinHeight);
        Size = new Vector2(Width, 600);
        _title = Acpp.Text("", 17, Acpp.Gold, true, new Rect2(16, 14, 336 - 24, 20), HorizontalAlignment.Center, shadow: 1, ellipsis: true);
        AddChild(_title);
        var close = AcuiArt.CloseButton().At(332, 11, 24, 24);
        close.Pressed += () => Visible = false;
        AddChild(close);

        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Position = new Vector2(4, 44) };
        _scroll.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AcuiArt.ChainScrollBar(_scroll.GetVScrollBar());
        _scroll.GetVScrollBar().CustomMinimumSize = new Vector2(14, 0);
        AddChild(_scroll);
        _margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _margin.AddThemeConstantOverride("margin_left", 12);
        _margin.AddThemeConstantOverride("margin_right", 26);
        _margin.AddThemeConstantOverride("margin_bottom", 16);
        _scroll.AddChild(_margin);
        Body.AddThemeConstantOverride("separation", 0);
        Body.CustomMinimumSize = new Vector2(TextWidth, 0);
        _margin.AddChild(Body);
        AddChild(new AcppFrameOverlay(_frame));
        Resized += Fit;
        WindowPlaces.Keep(this);
    }

    /// <summary>The name in the title bar.</summary>
    protected string Title { set => _title.Text = value; }

    /// <summary>Clears the content and sizes the window for the screen.</summary>
    protected void Begin()
    {
        foreach (var child in Body.GetChildren()) { Body.RemoveChild(child); child.QueueFree(); }
        float screen = GetViewport()?.GetVisibleRect().Size.Y ?? 900;
        float height = Math.Clamp(screen - Math.Max(0, Position.Y) - 20, MinHeight, MaxHeight);
        Size = new Vector2(Width, height);
        _scroll.ScrollVertical = 0;
        Fit();
    }

    private void Fit() => _scroll.Size = new Vector2(Width - 8, Size.Y - 48);

    public override void _Process(double delta)
    {
        // The scrollbar's place is kept free when no bar shows, so text does not move.
        int right = _scroll.GetVScrollBar().Visible ? 12 : 26;
        if (_margin.GetThemeConstant("margin_right") != right) _margin.AddThemeConstantOverride("margin_right", right);
    }

    public override void _Draw() => _frame.Draw(this, new Rect2(Vector2.Zero, Size));

    // ------------------------------------------------------------------ content

    /// <summary>A value row, 28 high: the label in ink at the left, the value bold at the right (green unless said).</summary>
    protected void Row(string label, string value, Color? valueColour = null, Color? labelColour = null, string tooltip = "")
    {
        var row = new Control { CustomMinimumSize = new Vector2(TextWidth, 28), MouseFilter = tooltip == "" ? MouseFilterEnum.Ignore : MouseFilterEnum.Pass, TooltipText = tooltip };
        var valueLabel = Acpp.Text(value, 15, valueColour ?? Acpp.Green, true, new Rect2(0, 5, TextWidth, 17), HorizontalAlignment.Right);
        float valueWidth = Acpp.Measure(value, 15, true);
        row.AddChild(Acpp.Text(label, 15, labelColour ?? Acpp.Ink, rect: new Rect2(0, 5, Math.Max(40, TextWidth - valueWidth - 9), 17), ellipsis: true));
        row.AddChild(valueLabel);
        Body.AddChild(row);
    }

    /// <summary>A group heading: bold 15 gold, centred, 21 high, 13 above and 9 under.</summary>
    protected void Heading(string text)
    {
        Gap(13);
        var label = Acpp.Text(text, 15, Acpp.Gold, true, align: HorizontalAlignment.Center);
        label.CustomMinimumSize = new Vector2(TextWidth, 21);
        Body.AddChild(label);
        Gap(9);
    }

    /// <summary>A paragraph: 15 on lines 21 apart, 8 above it (none at the top).</summary>
    protected void Paragraph(string text, Color? colour = null)
    {
        if (Body.GetChildCount() > 0) Gap(8);
        Body.AddChild(Acpp.Text(text, 15, colour ?? Acpp.Ink, rect: new Rect2(0, 0, TextWidth, 21), wrap: TextWidth, lineStep: 21));
    }

    protected void Gap(float height) => Body.AddChild(new Control { CustomMinimumSize = new Vector2(0, height), MouseFilter = MouseFilterEnum.Ignore });

    /// <summary>The title bar's foot line (2 high) across the inside, <paramref name="above"/> under what came before.</summary>
    protected void FootLine(float above, float below)
    {
        Gap(above);
        Body.AddChild(new FootLineControl());
        Gap(below);
    }

    /// <summary>The titlebar piece's last two rows, from frame to frame (it is drawn out past the text's margins).</summary>
    private sealed partial class FootLineControl : Control
    {
        public FootLineControl()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            CustomMinimumSize = new Vector2(TextWidth, 2);
            ClipContents = false;
        }

        public override void _Draw()
        {
            if (AcuiArt.Get("titlebar") is not { } bar) return;
            float h = bar.GetHeight(), w = bar.GetWidth();
            // From the inside's left (12 out from the text) to its right edge.
            var rect = new Rect2(-12, 0, Width - 8, 2);
            DrawTextureRectRegion(bar, new Rect2(rect.Position, 12, 2), new Rect2(0, h - 2, 12, 2));
            DrawTextureRectRegion(bar, new Rect2(rect.Position.X + 12, 0, rect.Size.X - 24, 2), new Rect2(12, h - 2, w - 24, 2));
            DrawTextureRectRegion(bar, new Rect2(rect.End.X - 12, 0, 12, 2), new Rect2(w - 12, h - 2, 12, 2));
        }
    }

    // ------------------------------------------------------------------ dragging

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            _dragging = b.Pressed && b.Position.Y < 44;
            if (b.Pressed) MoveToFront();
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
        {
            Position = (Position + m.Relative).Clamp(Vector2.Zero, (GetParentAreaSize() - Size).Max(Vector2.Zero));
            WindowPlaces.Dragged(this);
            AcceptEvent();
        }
    }
}
