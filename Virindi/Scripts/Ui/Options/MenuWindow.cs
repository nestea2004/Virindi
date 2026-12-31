using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// AC++'s main menu window (ACUI layouts/windows/main_menu_window and the section pages): 880 by
/// 700 outside, frame_thin round a ground of #1A0F0E, tile_stone and tile_grain, no title bar. The
/// section row (42: tabs 34 high from 8 down) carries this window's section tab, Pin and Close; the
/// page tab row (36) its pages; then the page, 872 by 614, under tile_cloud and the page's fade.
/// Unselected tabs show the ground darkened 35% through the tab's face, the selected one the ground
/// as it is, open to the page. Drag by the empty part of the section row. Pinned, only a thin border
/// round the page is drawn and the window cannot move; holding Left Control shows the whole window.
/// <para>Virindi keeps one window per section (Community, World, Settings), so the section row has
/// one tab: the other sections are Virindi's own windows.</para>
/// </summary>
public partial class MenuWindow : Control
{
    public const int Width = 880, Height = 700;
    public const int Frame = 4, SectionRow = 42, PageRow = 36;
    /// <summary>The page's top inside the window: 4 of frame and the two rows.</summary>
    public const int PageTop = Frame + SectionRow + PageRow;
    /// <summary>The page's size, and its padding.</summary>
    public static readonly Vector2 PageSize = new(Width - 2 * Frame, Height - PageTop - Frame);
    public const int Padding = 16;

    /// <summary>Space each side of a page tab's label (16 in AC++); a window with many pages may set less before adding them.</summary>
    protected float PageTabSides { get; set; } = 16;

    private static readonly (float At, Color Colour)[] PageFade =
    [
        (0, C("#000000E6")), (58, C("#000000C7")), (170, C("#00000000")), (208.76f, C("#00000000")),
        (454.36f, C("#000000E0")), (589.44f, C("#000000")), (614, C("#000000")),
    ];

    private readonly string _section;
    private readonly List<(string Name, Control Page, float X, float W)> _pages = new();
    private readonly AcuiButton _pin, _pinOn, _close;
    private int _current = -1, _hoverTab = -2; // -1: the section tab
    private float _sectionWidth;
    private bool _dragging, _pinned, _quickShow;
    private Texture2D? _fade;
    private StyleBoxTexture? _stone, _grain, _cloud;
    private StyleBox? _shadow, _frame, _line;

    /// <summary>The page shown changed (its index).</summary>
    public event Action<int>? PageChanged;

    /// <summary>Close was pressed (after the window hid).</summary>
    public event Action? Closed;

    /// <summary>Runs before closing; return false to keep the window open.</summary>
    public Func<bool>? CanClose { get; set; }

    public MenuWindow(string section, string closeTip = "Close")
    {
        _section = section;
        Name = section;
        Theme = MenuKit.Theme;
        CustomMinimumSize = new Vector2(Width, Height);
        Size = CustomMinimumSize;
        MouseFilter = MouseFilterEnum.Stop;
        _sectionWidth = TabWidth(section, 12);

        _pin = new AcuiButton("winbtn_pin") { Position = new Vector2(815, 11), TooltipText = "Pin" };
        _pin.Pressed += () => Pinned = true;
        AddChild(_pin);
        _pinOn = new AcuiButton("winbtn_pin_on") { Position = new Vector2(815, 11), TooltipText = "Unpin", Visible = false };
        _pinOn.Pressed += () => Pinned = false;
        AddChild(_pinOn);
        _close = new AcuiButton("winbtn_close") { Position = new Vector2(843, 11), TooltipText = closeTip };
        _close.Pressed += Close;
        AddChild(_close);
        WindowPlaces.Keep(this);
    }

    private static Color C(string hex) => Color.FromHtml(hex);

    /// <summary>The section's label width plus <paramref name="sides"/> a side (12 for sections, 16 for pages).</summary>
    private static float TabWidth(string label, float sides) =>
        MathF.Round(Palette.TitleFont.GetStringSize(label, HorizontalAlignment.Left, -1, MenuKit.HeadingSize).X) + 2 * sides;

    /// <summary>
    /// Adds a page and its tab. The page is a plain control at the page area (872 by 614 at
    /// <see cref="PageTop"/>); lay its content out <see cref="Padding"/> in.
    /// </summary>
    public Control AddPage(string name, Control? page = null)
    {
        page ??= new Control();
        page.Name = name.Replace(" ", "");
        page.Position = new Vector2(Frame, PageTop);
        page.Size = PageSize;
        page.MouseFilter = MouseFilterEnum.Pass;
        page.Visible = false;
        float x = _pages.Count == 0 ? Frame : _pages[^1].X + _pages[^1].W;
        _pages.Add((name, page, x, TabWidth(name, PageTabSides)));
        AddChild(page);
        MoveChild(page, 0);
        if (_current < 0) ShowPage(0);
        return page;
    }

    /// <summary>A page's content area: <see cref="Padding"/> in from the page's edges.</summary>
    public static Control Content(Control page)
    {
        var content = new Control { MouseFilter = MouseFilterEnum.Pass };
        content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.OffsetLeft = content.OffsetTop = Padding;
        content.OffsetRight = content.OffsetBottom = -Padding;
        page.AddChild(content);
        return content;
    }

    public int CurrentPage => _current;

    public Control Page(int index) => _pages[index].Page;

    public void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count) return;
        bool changed = index != _current;
        _current = index;
        for (int i = 0; i < _pages.Count; i++) _pages[i].Page.Visible = i == index;
        QueueRedraw();
        if (changed) PageChanged?.Invoke(index);
    }

    public virtual void Close()
    {
        if (CanClose is { } can && !can()) return;
        Visible = false;
        Closed?.Invoke();
    }

    /// <summary>Pinned: only the page and a thin border round it; it cannot be moved.</summary>
    public bool Pinned
    {
        get => _pinned;
        set
        {
            _pinned = value;
            UpdateChrome();
        }
    }

    protected bool ChromeShown => !_pinned || _quickShow;

    private void UpdateChrome()
    {
        _close.Visible = ChromeShown;
        _pin.Visible = ChromeShown && !_pinned;
        _pinOn.Visible = ChromeShown && _pinned;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        bool quick = _pinned && Visible && Input.IsPhysicalKeyPressed(Key.Ctrl) && !(GetViewport().GuiGetFocusOwner() is LineEdit);
        if (quick != _quickShow)
        {
            _quickShow = quick;
            UpdateChrome();
        }
    }

    // ------------------------------------------------------------------ input

    private int TabAt(Vector2 p)
    {
        if (p.Y >= 12 && p.Y < 46 && p.X >= Frame && p.X < Frame + _sectionWidth) return -1;
        if (p.Y >= 48 && p.Y < 82)
            for (int i = 0; i < _pages.Count; i++)
                if (p.X >= _pages[i].X && p.X < _pages[i].X + _pages[i].W) return i;
        return -2;
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                if (button.Pressed)
                {
                    int tab = ChromeShown ? TabAt(button.Position) : -2;
                    if (tab >= 0)
                    {
                        Virindi.Audio.UiSounds.Play(AcClient.Core.Dat.Sound.SoundType.UiButtonPress);
                        ShowPage(tab);
                    }
                    else if (tab == -2 && !_pinned && button.Position.Y < Frame + SectionRow) _dragging = true;
                }
                else _dragging = false;
                AcceptEvent();
                break;
            case InputEventMouseMotion motion:
                if (_dragging && !GameSettings.Current.LockWindows)
                {
                    var view = GetViewportRect().Size;
                    var at = Position + motion.Relative;
                    Position = new Vector2(Mathf.Clamp(at.X, -Width + 80, view.X - 80), Mathf.Clamp(at.Y, 0, view.Y - 40));
                    WindowPlaces.Dragged(this);
                }
                int hover = ChromeShown ? TabAt(motion.Position) : -2;
                if (hover != _hoverTab) { _hoverTab = hover; QueueRedraw(); }
                break;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit && _hoverTab != -2) { _hoverTab = -2; QueueRedraw(); }
    }

    // ------------------------------------------------------------------ drawing

    public override void _Draw()
    {
        _stone ??= AcuiArt.Tile("tile_stone");
        _grain ??= AcuiArt.Tile("tile_grain");
        _cloud ??= AcuiArt.Tile("tile_cloud");
        _shadow ??= AcuiArt.Nine("shadow_panel", 0);
        _frame ??= AcuiArt.Nine("frame_thin", 0);
        _line ??= AcuiArt.Nine("tab_line", 0);
        _fade ??= Fade(PageFade, PageSize.Y);

        var page = new Rect2(Frame, PageTop, PageSize);
        if (!ChromeShown)
        {
            // Pinned: the ground out to a thin border round the page and the row line above it.
            var edge = new Rect2(0, PageTop - 1, Width, Height - PageTop + 1);
            var inside = edge.Grow(-1);
            Ground(inside, page);
            MenuKit.DrawThinBorder(this, edge);
            return;
        }

        _shadow.Draw(GetCanvasItem(), new Rect2(0, 0, Width, Height));
        var all = new Rect2(Frame, Frame, Width - 2 * Frame, Height - 2 * Frame);
        Ground(all, page);
        // The rows darken from black at the top.
        DrawGradient(new Rect2(Frame, Frame, all.Size.X, SectionRow), Colors.Black, new Color(0, 0, 0, 0.945f));
        DrawGradient(new Rect2(Frame, Frame + SectionRow, all.Size.X, PageRow), new Color(0, 0, 0, 0.945f), new Color(0, 0, 0, 0.9f));

        // Unselected tabs: the ground darkened through the face, then the frame and the label.
        for (int i = 0; i < _pages.Count; i++)
            if (i != _current) DrawTab(new Rect2(_pages[i].X, 48, _pages[i].W, 34), _pages[i].Name, section: false, selected: false, i == _hoverTab);

        // The row lines, open under the selected tabs.
        float y1 = Frame + SectionRow - 4, y2 = PageTop - 4;
        DrawRowLine(y1, Frame, Frame + _sectionWidth);
        if (_current >= 0) DrawRowLine(y2, _pages[_current].X, _pages[_current].X + _pages[_current].W);
        else DrawRowLine(y2, 0, 0);

        DrawTab(new Rect2(Frame, 12, _sectionWidth, 35), _section, section: true, selected: true, false);
        if (_current >= 0) DrawTab(new Rect2(_pages[_current].X, 48, _pages[_current].W, 35), _pages[_current].Name, section: false, selected: true, false);

        _frame.Draw(GetCanvasItem(), new Rect2(-8, -8, Width + 16, Height + 16));
        foreach (float y in new[] { y1, y2 })
        {
            DrawRect(new Rect2(Frame, y, 2, 4), new Color(0, 0, 0, 0.21f));
            DrawRect(new Rect2(Width - Frame - 2, y, 2, 4), new Color(0, 0, 0, 0.21f));
        }
    }

    private void Ground(Rect2 all, Rect2 page)
    {
        var rid = GetCanvasItem();
        DrawRect(all, Palette.Ground);
        _stone!.Draw(rid, all);
        _grain!.Draw(rid, all);
        var body = page.Intersection(all);
        _cloud!.Draw(rid, body);
        DrawRect(body, new Color(0, 0, 0, 0.45f));
        if (_fade is not null) DrawTextureRect(_fade, page, false);
    }

    private void DrawRowLine(float y, float openFrom, float openTo)
    {
        var rid = GetCanvasItem();
        float left = Frame, right = Width - Frame;
        // Two pieces, left and right of the opening; the line spans the whole inside.
        if (openFrom > left) Clip(rid, new Rect2(left, y, openFrom - left, 4), new Rect2(left, y, right - left, 4));
        if (openTo < right) Clip(rid, new Rect2(openTo, y, right - openTo, 4), new Rect2(left, y, right - left, 4));
    }

    private void Clip(Rid rid, Rect2 shown, Rect2 full)
    {
        // Godot has no per-draw clip: draw the piece over the shown part only. The tab line's
        // middle is even, so drawing it at the shown size looks the same as cutting it.
        _line!.Draw(rid, shown);
    }

    private void DrawTab(Rect2 r, string label, bool section, bool selected, bool hover)
    {
        string family = section ? "tab_section" : "tab";
        string state = selected ? "_selected" : hover ? "_hover" : "_ready";
        var rid = GetCanvasItem();
        if (!selected && MenuKit.TabPart(family + "_ready", frame: false) is { } mask)
        {
            mask.ModulateColor = new Color(1, 1, 1, 0.35f);
            mask.Draw(rid, r);
        }
        if (MenuKit.TabPart(family + state, frame: true) is { } frame) frame.Draw(rid, r);
        var font = Palette.TitleFont;
        int size = MenuKit.HeadingSize;
        float baseline = r.Position.Y + 8 + (21 - font.GetHeight(size)) / 2 + font.GetAscent(size);
        var colour = selected || hover ? MenuKit.Gold : MenuKit.Muted;
        DrawString(font, new Vector2(r.Position.X, baseline + 1), label, HorizontalAlignment.Center, r.Size.X, size, Colors.Black);
        DrawString(font, new Vector2(r.Position.X, baseline), label, HorizontalAlignment.Center, r.Size.X, size, colour);
    }

    private void DrawGradient(Rect2 r, Color top, Color bottom)
    {
        DrawPolygon([r.Position, r.Position + new Vector2(r.Size.X, 0), r.End, r.Position + new Vector2(0, r.Size.Y)], [top, top, bottom, bottom]);
    }

    /// <summary>A vertical fade from stops in pixels from the top of a box <paramref name="height"/> high.</summary>
    public static Texture2D Fade((float At, Color Colour)[] stops, float height)
    {
        var gradient = new Gradient();
        gradient.Offsets = stops.Select(s => s.At / height).ToArray();
        gradient.Colors = stops.Select(s => s.Colour).ToArray();
        return new GradientTexture2D { Gradient = gradient, FillFrom = new Vector2(0.5f, 0), FillTo = new Vector2(0.5f, 1), Width = 4, Height = (int)height };
    }
}
