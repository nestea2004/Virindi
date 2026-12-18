using Godot;

namespace Virindi.Ui;

/// <summary>
/// The pieces AC++ builds its big windows from, as ACUI's layouts record them
/// (layouts/windows/character, spells, examine): the window ground and its two rows of tabs, group
/// headings, the 28 high stat rows, the 32 high list rows, meters, raise arrows, check boxes,
/// scrollbars and text in Quattrocento. Positions in the windows using these are the layouts'
/// design pixels, from the window's top left. Main thread only.
/// </summary>
public static class Acpp
{
    public static readonly Color Ink = Color.FromHtml("#F9F9F3");
    public static readonly Color Gold = Color.FromHtml("#F6EAB3");
    public static readonly Color Muted = Color.FromHtml("#A8A49A");
    public static readonly Color Green = Color.FromHtml("#79D279");
    public static readonly Color Red = Color.FromHtml("#E26054");
    public static readonly Color Amber = Color.FromHtml("#E2C456");
    public static readonly Color SelectLine = Color.FromHtml("#CAB06D");
    public static readonly Color RowShade = Color.FromHtml("#00000099");
    public static readonly Color DetailShade = Color.FromHtml("#00000047");
    public static readonly Color ThinLine = Color.FromHtml("#907854");
    public static readonly Color DisabledText = Color.FromHtml("#8D8D8D");
    public static readonly Color Ground = Color.FromHtml("#1A0F0E");

    public static Font Regular => Palette.Serif;
    public static Font Bold => Palette.SerifBold;
    /// <summary>Bold with the titles' letter spacing: tab labels and group headings.</summary>
    public static Font Title => Palette.TitleFont;

    // ------------------------------------------------------------------ labels

    /// <summary>
    /// A label in Quattrocento placed at <paramref name="rect"/> (its box: glyphs centred on its
    /// height). <paramref name="shadow"/>: black, 1 down (2 for the big level number).
    /// </summary>
    public static Label Text(string text, int size, Color colour, bool bold = false, Rect2? rect = null,
        HorizontalAlignment align = HorizontalAlignment.Left, int shadow = 0, bool ellipsis = false, float wrap = 0, float lineStep = 0)
    {
        var font = bold ? Bold : Regular;
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 0);
        label.AddThemeColorOverride("font_shadow_color", shadow > 0 ? Colors.Black : Colors.Transparent);
        label.AddThemeConstantOverride("shadow_offset_x", 0);
        label.AddThemeConstantOverride("shadow_offset_y", shadow);
        label.AddThemeConstantOverride("shadow_outline_size", 0);
        label.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        if (wrap > 0)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.VerticalAlignment = VerticalAlignment.Top;
            if (lineStep > 0) label.AddThemeConstantOverride("line_spacing", (int)Math.Round(lineStep - font.GetHeight(size)));
        }
        else label.AddThemeConstantOverride("line_spacing", 0);
        if (ellipsis) { label.ClipText = true; label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; }
        if (rect is { } r) { label.Position = r.Position; label.Size = r.Size; label.CustomMinimumSize = wrap > 0 ? new Vector2(r.Size.X, 0) : r.Size; }
        return label;
    }

    /// <summary>Puts <paramref name="control"/> at a rectangle of its parent.</summary>
    public static T At<T>(this T control, float x, float y, float w, float h) where T : Control
    {
        control.Position = new Vector2(x, y);
        control.Size = new Vector2(w, h);
        return control;
    }

    // ------------------------------------------------------------------ drawing

    private static readonly Dictionary<string, StyleBox> Boxes = new();

    /// <summary>A nine-slice piece drawn so its box (the picture less its padding) is <paramref name="box"/>.</summary>
    public static void DrawNine(CanvasItem on, string piece, Rect2 box)
    {
        if (!Boxes.TryGetValue(piece, out var style)) Boxes[piece] = style = AcuiArt.Nine(piece, 0);
        on.DrawStyleBox(style, box);
    }

    /// <summary>A nine-slice piece drawn into <paramref name="box"/> with margins of its own (the meters: 9 at the ends).</summary>
    public static void DrawNine(CanvasItem on, string piece, Rect2 box, int left, int right)
    {
        string key = $"{piece}#{left}/{right}";
        if (!Boxes.TryGetValue(key, out var style))
        {
            var texture = AcuiArt.Get(piece);
            int pad = AcuiArt.Info(piece)?.Pad ?? 0;
            var b = new StyleBoxTexture { Texture = texture, TextureMarginLeft = left, TextureMarginRight = right };
            b.ExpandMarginLeft = b.ExpandMarginRight = b.ExpandMarginTop = b.ExpandMarginBottom = pad;
            Boxes[key] = style = texture is null ? new StyleBoxEmpty() : b;
        }
        on.DrawStyleBox(style, box);
    }

    /// <summary>A whole piece drawn as it is, its box at <paramref name="boxAt"/> (the padding overhangs).</summary>
    public static void DrawWhole(CanvasItem on, string piece, Vector2 boxAt, Color? tint = null)
    {
        if (AcuiArt.Get(piece) is not { } texture) return;
        int pad = AcuiArt.Info(piece)?.Pad ?? 0;
        on.DrawTexture(texture, boxAt - new Vector2(pad, pad), tint ?? Colors.White);
    }

    /// <summary>A whole piece stretched so its box is <paramref name="box"/>.</summary>
    public static void DrawWholeStretched(CanvasItem on, string piece, Rect2 box)
    {
        if (AcuiArt.Get(piece) is not { } texture) return;
        int pad = AcuiArt.Info(piece)?.Pad ?? 0;
        on.DrawTextureRect(texture, box.Grow(pad), false);
    }

    /// <summary>A vertical gradient over <paramref name="rect"/>: (offset from its top, colour) stops.</summary>
    public static void DrawVerticalGradient(CanvasItem on, Rect2 rect, params (float At, Color Colour)[] stops)
    {
        for (int i = 0; i + 1 < stops.Length; i++)
        {
            float y0 = rect.Position.Y + stops[i].At, y1 = rect.Position.Y + stops[i + 1].At;
            if (y1 <= y0) continue;
            var c0 = stops[i].Colour;
            var c1 = stops[i + 1].Colour;
            on.DrawPolygon(
                new[] { new Vector2(rect.Position.X, y0), new Vector2(rect.End.X, y0), new Vector2(rect.End.X, y1), new Vector2(rect.Position.X, y1) },
                new[] { c0, c0, c1, c1 });
        }
    }

    /// <summary>Text in its box as the layouts place it: glyphs centred on the box's height, cut with an ellipsis when too wide.</summary>
    public static void DrawText(CanvasItem on, string text, Rect2 box, int size, Color colour, bool bold = false,
        HorizontalAlignment align = HorizontalAlignment.Left, int shadow = 0, Font? font = null)
    {
        if (text == "") return;
        font ??= bold ? Bold : Regular;
        float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        if (width > box.Size.X + 0.5f)
        {
            string cut = text;
            while (cut.Length > 1 && font.GetStringSize(cut + "…", HorizontalAlignment.Left, -1, size).X > box.Size.X) cut = cut[..^1];
            text = cut.TrimEnd() + "…";
            width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        }
        float x = align switch
        {
            HorizontalAlignment.Right => box.End.X - width,
            HorizontalAlignment.Center => box.Position.X + (box.Size.X - width) / 2,
            _ => box.Position.X,
        };
        float ascent = font.GetAscent(size), descent = font.GetDescent(size);
        float baseline = box.Position.Y + (box.Size.Y - (ascent + descent)) / 2 + ascent;
        var at = new Vector2(Mathf.Round(x), Mathf.Round(baseline));
        if (shadow > 0) on.DrawString(font, at + new Vector2(0, shadow), text, HorizontalAlignment.Left, -1, size, Colors.Black);
        on.DrawString(font, at, text, HorizontalAlignment.Left, -1, size, colour);
    }

    /// <summary>Text width in Quattrocento.</summary>
    public static float Measure(string text, int size, bool bold = false, Font? font = null) =>
        (font ?? (bold ? Bold : Regular)).GetStringSize(text, HorizontalAlignment.Left, -1, size).X;

    /// <summary>
    /// A group heading: the diamond (heading_marker) with its box at <paramref name="at"/>, the title
    /// bold 18 gold 15 to its right, and the heading line from 4 after the title to <paramref name="lineEnd"/>.
    /// </summary>
    public static void DrawHeading(CanvasItem on, Vector2 at, string title, float lineEnd)
    {
        DrawWhole(on, "heading_marker", at);
        var box = new Rect2(at.X + 15, at.Y, Measure(title, 18, font: Title) + 2, 21);
        DrawText(on, title, box, 18, Gold, true, shadow: 1, font: Title);
        float from = Mathf.Round(box.End.X + 2);
        if (lineEnd > from && AcuiArt.Get("heading_line") is { } line)
            on.DrawTextureRect(line, new Rect2(from, at.Y + 9, lineEnd - from, 2), false);
    }

    // ------------------------------------------------------------------ controls

    /// <summary>Dresses a scrollbar as the lists' (scroll_track, scroll_thumb, scroll_cap_up and _down), 14 wide.</summary>
    public static void StyleScrollBar(VScrollBar bar)
    {
        var track = AcuiArt.Nine("scroll_track", 0);
        bar.AddThemeStyleboxOverride("scroll", track);
        bar.AddThemeStyleboxOverride("scroll_focus", track);
        bar.AddThemeStyleboxOverride("grabber", AcuiArt.Nine("scroll_thumb_ready", 0));
        bar.AddThemeStyleboxOverride("grabber_highlight", AcuiArt.Nine("scroll_thumb_hover", 0));
        bar.AddThemeStyleboxOverride("grabber_pressed", AcuiArt.Nine("scroll_thumb_held", 0));
        foreach (var (icon, piece) in new[]
        {
            ("decrement", "scroll_cap_up_ready"), ("decrement_highlight", "scroll_cap_up_hover"), ("decrement_pressed", "scroll_cap_up_held"),
            ("increment", "scroll_cap_down_ready"), ("increment_highlight", "scroll_cap_down_hover"), ("increment_pressed", "scroll_cap_down_held"),
        })
            if (AcuiArt.Trimmed(piece) is { } texture) bar.AddThemeIconOverride(icon, texture);
        bar.CustomMinimumSize = new Vector2(14, 0);
    }

    /// <summary>A scroll box for a list: no ground of its own, the lists' scrollbar, only shown when needed.</summary>
    public static ScrollContainer Scroll()
    {
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = false };
        scroll.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        scroll.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        StyleScrollBar(scroll.GetVScrollBar());
        return scroll;
    }

    /// <summary>ACUI's red button (button_red, its hover, held and disabled looks), label 15 with a black shadow.</summary>
    public static Button RedButton(string text)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        foreach (var (state, piece) in new[] { ("normal", "button_red"), ("hover", "button_red_hover"), ("pressed", "button_red_pressed"), ("hover_pressed", "button_red_pressed"), ("disabled", "button_red_disabled") })
            button.AddThemeStyleboxOverride(state, AcuiArt.Nine(piece, 8, 4, 8, 4));
        button.AddThemeFontOverride("font", Regular);
        button.AddThemeFontSizeOverride("font_size", 15);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            button.AddThemeColorOverride(c, Ink);
        button.AddThemeColorOverride("font_disabled_color", Color.FromHtml("#7D7A73"));
        button.AddThemeColorOverride("font_shadow_color", Colors.Black);
        button.AddThemeConstantOverride("shadow_offset_x", 0);
        button.AddThemeConstantOverride("shadow_offset_y", 1);
        button.AddThemeConstantOverride("outline_size", 0);
        return button;
    }

    /// <summary>A check box: the check piece (20, its glow overhanging) and the label 15 in ink 8 to its right.</summary>
    public static CheckBox Check(string text)
    {
        var check = new CheckBox { Text = text, FocusMode = Control.FocusModeEnum.None };
        foreach (var (icon, piece) in new[]
        {
            ("checked", "check_on"), ("unchecked", "check_off"), ("checked_disabled", "check_disabled_on"), ("unchecked_disabled", "check_disabled_off"),
        })
            if (AcuiArt.Trimmed(piece) is { } texture) check.AddThemeIconOverride(icon, texture);
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            check.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        check.AddThemeConstantOverride("h_separation", 8);
        check.AddThemeFontOverride("font", Regular);
        check.AddThemeFontSizeOverride("font_size", 15);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            check.AddThemeColorOverride(c, Ink);
        check.AddThemeConstantOverride("outline_size", 0);
        return check;
    }

    // ------------------------------------------------------------------ tab pieces

    private static readonly Dictionary<string, Texture2D?> TabParts = new();

    /// <summary>
    /// A tab piece's frame only (its pixels where red is above blue by more than 4, all else clear)
    /// or its face mask (black with the alpha of the face's pixels, clear on the frame), as the
    /// client makes them from tab_ready, tab_selected and the section tabs.
    /// </summary>
    public static Texture2D? TabPart(string piece, bool frame)
    {
        string key = piece + (frame ? "#frame" : "#face");
        if (TabParts.TryGetValue(key, out var cached)) return cached;
        Texture2D? result = null;
        if (AcuiArt.Get(piece) is { } texture && texture.GetImage() is { } image)
        {
            image = (Image)image.Duplicate();
            if (image.IsCompressed()) image.Decompress();
            image.Convert(Image.Format.Rgba8);
            for (int y = 0; y < image.GetHeight(); y++)
            for (int x = 0; x < image.GetWidth(); x++)
            {
                var c = image.GetPixel(x, y);
                bool isFrame = c.R8 - c.B8 > 4;
                image.SetPixel(x, y, frame ? (isFrame ? c : Colors.Transparent) : (isFrame ? Colors.Transparent : new Color(0, 0, 0, c.A)));
            }
            result = ImageTexture.CreateFromImage(image);
        }
        TabParts[key] = result;
        return result;
    }

    private static readonly Dictionary<string, StyleBoxTexture> TabBoxes = new();

    /// <summary>Draws a tab part as a nine-slice (16, 16, 16, 6) into <paramref name="rect"/>.</summary>
    public static void DrawTab(CanvasItem on, string piece, bool frame, Rect2 rect, Color? tint = null)
    {
        string key = piece + (frame ? "#frame" : "#face");
        if (!TabBoxes.TryGetValue(key, out var box))
        {
            box = new StyleBoxTexture { Texture = TabPart(piece, frame), TextureMarginLeft = 16, TextureMarginTop = 16, TextureMarginRight = 16, TextureMarginBottom = 6 };
            TabBoxes[key] = box;
        }
        box.ModulateColor = tint ?? Colors.White;
        on.DrawStyleBox(box, rect);
    }
}

/// <summary>
/// The ground of an AC++ window (guide 03, as the layouts draw it): shadow_panel, the ground
/// colour, tile_stone and tile_grain over the inside, tile_cloud and a 45% black over the body
/// with the body's dark fade (0, 58, 170 px, then at 34%, 74% and 96% of its height), and
/// frame_thin over all. A window with tab rows darkens the rows above the body; one with a title
/// bar draws the titlebar piece there instead.
/// </summary>
public sealed class AcppFrame
{
    /// <summary>Where the body starts, from the window's top (82 under two rows of tabs, 44 under a title bar).</summary>
    public float BodyTop { get; set; } = 82;

    /// <summary>A title bar (40 high) over the top instead of tab rows.</summary>
    public bool TitleBar { get; set; }

    /// <summary>The tab lines' tops (42 and 78 for two rows), whose ends are drawn over the frame.</summary>
    public float[] TabLines { get; set; } = { 42, 78 };

    /// <summary>Draws the ground onto <paramref name="on"/> for the window at <paramref name="rect"/>.</summary>
    public void Draw(CanvasItem on, Rect2 rect)
    {
        var o = rect.Position;
        float w = rect.Size.X, h = rect.Size.Y;
        Acpp.DrawNine(on, "shadow_panel", rect);
        var inside = new Rect2(o + new Vector2(4, 4), w - 8, h - 8);
        on.DrawRect(inside, Acpp.Ground);
        if (AcuiArt.Get("tile_stone") is { } stone) on.DrawTextureRect(stone, inside, true);
        if (AcuiArt.Get("tile_grain") is { } grain) on.DrawTextureRect(grain, inside, true);
        var body = new Rect2(o.X + 4, o.Y + BodyTop, w - 8, h - 4 - BodyTop);
        if (AcuiArt.Get("tile_cloud") is { } cloud) on.DrawTextureRect(cloud, body, true);
        on.DrawRect(body, Color.FromHtml("#00000073"));
        float bh = body.Size.Y;
        Acpp.DrawVerticalGradient(on, body,
            (0, new Color(0, 0, 0, TitleBar ? 1f : 0xE6 / 255f)), (58, new Color(0, 0, 0, 0xC7 / 255f)), (170, new Color(0, 0, 0, 0)),
            (Math.Max(170, bh * 0.34f), new Color(0, 0, 0, 0)), (Math.Max(170, bh * 0.74f), new Color(0, 0, 0, 0xE0 / 255f)),
            (Math.Max(170, bh * 0.96f), Colors.Black), (bh, Colors.Black));
        if (TitleBar)
            Acpp.DrawNine(on, "titlebar", new Rect2(o.X + 4, o.Y + 4, w - 8, 40));
        else
        {
            Acpp.DrawVerticalGradient(on, new Rect2(o.X + 4, o.Y + 4, w - 8, 42), (0, Colors.Black), (42, new Color(0, 0, 0, 0xF1 / 255f)));
            Acpp.DrawVerticalGradient(on, new Rect2(o.X + 4, o.Y + 46, w - 8, BodyTop - 46), (0, new Color(0, 0, 0, 0xF1 / 255f)), (BodyTop - 46, new Color(0, 0, 0, 0xE6 / 255f)));
        }
    }

    /// <summary>The frame and the tab lines' ends over it; draw after the window's content.</summary>
    public void DrawFrame(CanvasItem on, Rect2 rect)
    {
        Acpp.DrawNine(on, "frame_thin", rect);
        if (TitleBar) return;
        var o = rect.Position;
        float w = rect.Size.X;
        foreach (float y in TabLines)
        {
            foreach (float x in new[] { 4f, w - 6 })
            {
                if (AcuiArt.Get("tab_line") is { } line)
                    on.DrawTextureRectRegion(line, new Rect2(o.X + x, o.Y + y, 2, 4), new Rect2(x < w / 2 ? 0 : line.GetWidth() - 2, 0, 2, 4));
                on.DrawRect(new Rect2(o.X + x, o.Y + y, 2, 4), Color.FromHtml("#00000036"));
            }
        }
    }
}

/// <summary>
/// The frame of an AC++ window drawn over its content: a control laid over the whole window
/// (mouse passes through) that draws frame_thin and the tab lines' ends.
/// </summary>
public partial class AcppFrameOverlay : Control
{
    private readonly AcppFrame _frame;

    public AcppFrameOverlay(AcppFrame frame)
    {
        _frame = frame;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Draw() => _frame.DrawFrame(this, new Rect2(Vector2.Zero, Size));
}

/// <summary>
/// A row of AC++ tabs (34 high, the selected one 35): the tabs not selected are their face mask at
/// 35% and their frame, label bold 18 in <c>#A8A49A</c>; the tab line runs under the row with a gap
/// at the selected tab, which shows its frame only (the window's ground through it), label gold.
/// Tabs are as wide as their label and 16 on each side, side by side from the row's left.
/// </summary>
public partial class AcppTabRow : Control
{
    private readonly bool _section;
    private readonly List<string> _labels = new();
    private readonly List<Rect2> _rects = new();
    private int _hover = -1;

    /// <param name="section">The upper row's section tabs (tab_section pieces) rather than a page's tabs.</param>
    public AcppTabRow(bool section = false)
    {
        _section = section;
        MouseFilter = MouseFilterEnum.Stop;
    }

    /// <summary>The tab shown as selected.</summary>
    public int Selected { get => _selected; set { _selected = value; QueueRedraw(); } }
    private int _selected;

    /// <summary>A tab was clicked: its index.</summary>
    public event Action<int>? Clicked;

    /// <summary>The space at the row's left before the first tab.</summary>
    public float Indent { get; set; }

    public int Add(string label)
    {
        _labels.Add(label);
        Layout();
        return _labels.Count - 1;
    }

    /// <summary>The tab's rectangle in the row.</summary>
    public Rect2 TabRect(int index) => _rects[index];

    private void Layout()
    {
        _rects.Clear();
        float x = Indent;
        foreach (var label in _labels)
        {
            float w = Mathf.Round(Acpp.Measure(label, 18, font: Acpp.Title)) + 32;
            _rects.Add(new Rect2(x, 0, w, 34));
            x += w;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_rects.Count != _labels.Count) Layout();
        string ready = _section ? "tab_section_ready" : "tab_ready";
        string hover = _section ? "tab_section_hover" : "tab_hover";
        string selected = _section ? "tab_section_selected" : "tab_selected";
        var faceTint = new Color(1, 1, 1, 0x59 / 255f);
        for (int i = 0; i < _rects.Count; i++)
        {
            if (i == _selected) continue;
            Acpp.DrawTab(this, i == _hover ? hover : ready, false, _rects[i], faceTint);
            Acpp.DrawTab(this, i == _hover ? hover : ready, true, _rects[i]);
            Acpp.DrawText(this, _labels[i], new Rect2(_rects[i].Position + new Vector2(0, 8), _rects[i].Size.X, 21), 18,
                i == _hover ? Acpp.Ink : Acpp.Muted, true, HorizontalAlignment.Center, 1, Acpp.Title);
        }
        // The tab line along the row's foot, broken at the selected tab.
        var line = new Rect2(0, 30, Size.X, 4);
        if (_selected >= 0 && _selected < _rects.Count)
        {
            var s = _rects[_selected];
            DrawLineSpan(line, line.Position.X, s.Position.X + 4);
            DrawLineSpan(line, s.End.X - 4, line.End.X);
            Acpp.DrawTab(this, selected, true, new Rect2(s.Position, s.Size.X, 35));
            Acpp.DrawText(this, _labels[_selected], new Rect2(s.Position + new Vector2(0, 8), s.Size.X, 21), 18, Acpp.Gold, true, HorizontalAlignment.Center, 1, Acpp.Title);
        }
        else DrawLineSpan(line, line.Position.X, line.End.X);
    }

    private void DrawLineSpan(Rect2 line, float from, float to)
    {
        if (to <= from) return;
        var piece = new Rect2(from, line.Position.Y, to - from, 4);
        if (AcuiArt.Get("tab_line") is { } texture)
        {
            bool atStart = Math.Abs(from - line.Position.X) < 0.5f, atEnd = Math.Abs(to - line.End.X) < 0.5f;
            float w = texture.GetWidth();
            // Ends of 2 kept where the line really ends; the middle stretched.
            float l = atStart ? 2 : 0, r = atEnd ? 2 : 0;
            if (l > 0) DrawTextureRectRegion(texture, new Rect2(piece.Position.X, piece.Position.Y, 2, 4), new Rect2(0, 0, 2, 4));
            DrawTextureRectRegion(texture, new Rect2(piece.Position.X + l, piece.Position.Y, piece.Size.X - l - r, 4), new Rect2(2, 0, w - 4, 4));
            if (r > 0) DrawTextureRectRegion(texture, new Rect2(piece.End.X - 2, piece.Position.Y, 2, 4), new Rect2(w - 2, 0, 2, 4));
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m)
        {
            int at = _rects.FindIndex(r => r.HasPoint(m.Position));
            if (at != _hover) { _hover = at; QueueRedraw(); }
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b)
        {
            int at = _rects.FindIndex(r => r.HasPoint(b.Position));
            if (at >= 0) { Clicked?.Invoke(at); AcceptEvent(); }
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit && _hover >= 0) { _hover = -1; QueueRedraw(); }
    }
}

/// <summary>
/// A meter as the layouts draw one: the empty piece, then the full piece over it cut at the
/// share done. The ends (9) of both are kept; the middle stretches.
/// </summary>
public partial class AcppMeter : Control
{
    private readonly string _empty;
    private readonly Fill _fill;
    private float _share;

    public AcppMeter(string family)
    {
        _empty = family + "_empty";
        MouseFilter = MouseFilterEnum.Pass;
        _fill = new Fill(family + "_full");
        AddChild(_fill);
        Resized += Update;
    }

    public float Share { get => _share; set { _share = Math.Clamp(value, 0, 1); Update(); } }

    private void Update()
    {
        // The full piece's glow (its padding of 4) overhangs the box; the cut is on the box.
        float cut = Mathf.Round(Size.X * _share);
        _fill.Visible = cut > 0;
        _fill.Position = new Vector2(-4, -4);
        _fill.Size = new Vector2(cut + 4, Size.Y + 8);
        _fill.MeterSize = Size;
        _fill.QueueRedraw();
        QueueRedraw();
    }

    public override void _Draw() => Acpp.DrawNine(this, _empty, new Rect2(Vector2.Zero, Size), 9, 9);

    private sealed partial class Fill : Control
    {
        private readonly string _piece;
        public Vector2 MeterSize;

        public Fill(string piece)
        {
            _piece = piece;
            MouseFilter = MouseFilterEnum.Ignore;
            ClipContents = true;
        }

        public override void _Draw() => Acpp.DrawNine(this, _piece, new Rect2(new Vector2(4, 4), MeterSize), 9, 9);
    }
}

/// <summary>A raise arrow (raise, its hover, held and disabled looks; 30 by 26), with an optional label over it ("+10").</summary>
public partial class AcppRaise : AcuiButton
{
    private readonly string _label;

    public AcppRaise(string label = "") : base("raise")
    {
        _label = label;
        CustomMinimumSize = new Vector2(30, 26);
        Size = new Vector2(30, 26);
    }

    public override void _Draw()
    {
        base._Draw();
        if (_label != "")
            Acpp.DrawText(this, _label, new Rect2(0, 10, 30, 15), 13, Disabled ? Acpp.DisabledText : Acpp.Gold, true, HorizontalAlignment.Center);
    }
}
