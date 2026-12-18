using Godot;

namespace Virindi.Ui;

/// <summary>
/// The AC++ hover card and tooltip, built the way ACUI's layouts record them
/// (layouts/windows/hover_card, layouts/windows/tooltip; standards hover_card.md, tooltip.md):
/// <list type="bullet">
/// <item>Hover card: 351 wide, as tall as its content, inside the thin border (a dark 85% edge,
/// a <c>#907854</c> line inside it, rounded corner pixels) on the tooltip piece's ground (its own
/// frame not shown). Side margin 14, 12 above, 10 below. Head: the icon (37) on a plate ringed by
/// a 1 line, the name bold 17 gold (up to two lines 22 apart), one muted 14 line under it.
/// Rows 20 high, 23 apart: label 15 muted, value bold 15 at the right. Rules between sections.
/// Text has a black shadow at 78%, 1 down and right (none on the held card).</item>
/// <item>Tooltip: the tooltip piece (2 wide frame), 9 at the sides and 3 above and below inside it,
/// text 13 on a 19 line; the titled form has its title bold 13 gold.</item>
/// </list>
/// Main thread only.
/// </summary>
public static class HoverCard
{
    public const float Width = 351, Side = 14, Top = 12, Bottom = 10;
    /// <summary>The width between the side margins.</summary>
    public const float Inner = Width - 2 * Side;
    public const float RowHeight = 20, RowGap = 3;

    public static readonly Color Ink = Color.FromHtml("#F9F9F3");
    public static readonly Color Muted = Color.FromHtml("#A8A49A");
    public static readonly Color Gold = Color.FromHtml("#F6EAB3");
    public static readonly Color Green = Color.FromHtml("#76CC70");
    public static readonly Color Red = Color.FromHtml("#E26054");
    public static readonly Color SpellBlue = Color.FromHtml("#82B0FF");
    public static readonly Color ThinLine = Color.FromHtml("#907854");
    public static readonly Color SectionLine = Color.FromHtml("#544836");
    public static readonly Color TextShadow = Color.FromHtml("#000000C7");
    public static readonly Color PlateFill = Color.FromHtml("#1E1913");
    public static readonly Color PlateEdge = Color.FromHtml("#3C3224");

    // ------------------------------------------------------------------ the card

    /// <summary>The card's box: thin border, tooltip ground, the card's margins.</summary>
    public static StyleBox Box() => new HoverCardBox
    {
        ContentMarginLeft = Side, ContentMarginRight = Side, ContentMarginTop = Top, ContentMarginBottom = Bottom,
    };

    /// <summary>An empty card, 351 wide; put a <see cref="Stack"/> in it.</summary>
    public static PanelContainer Card(float width = Width)
    {
        var card = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(width, 0) };
        card.AddThemeStyleboxOverride("panel", Box());
        DropPopupFrame(card);
        return card;
    }

    /// <summary>A column of card parts with no space between them (the parts carry their own).</summary>
    public static VBoxContainer Stack(float width = Inner)
    {
        var stack = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(width, 0) };
        stack.AddThemeConstantOverride("separation", 0);
        return stack;
    }

    /// <summary>
    /// A card shown as a control's custom tooltip sits inside Godot's tooltip popup, whose own
    /// panel would frame it twice: the card clears that panel when it lands in one.
    /// </summary>
    public static void DropPopupFrame(Control card)
    {
        card.TreeEntered += () =>
        {
            if (card.GetParent() is not PopupPanel popup) return;
            popup.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
            popup.TransparentBg = true;
        };
    }

    // ------------------------------------------------------------------ text

    /// <summary>
    /// A line of card text in Quattrocento. <paramref name="box"/>: the line's box height (glyphs
    /// centred in it). <paramref name="wrap"/>: wrap at that width with lines <paramref name="lineStep"/> apart.
    /// </summary>
    public static Label Text(string text, int size, Color colour, bool bold = false, bool shadow = true, float box = 0, float wrap = 0, float lineStep = 0)
    {
        var font = bold ? Palette.SerifBold : Palette.Serif;
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 0);
        label.AddThemeColorOverride("font_shadow_color", shadow ? TextShadow : Colors.Transparent);
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        label.AddThemeConstantOverride("shadow_outline_size", 0);
        float height = font.GetHeight(size);
        if (wrap > 0)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new Vector2(wrap, 0);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            if (lineStep > 0) label.AddThemeConstantOverride("line_spacing", (int)Math.Round(lineStep - height));
        }
        else
        {
            label.AddThemeConstantOverride("line_spacing", 0);
            if (box > 0) label.CustomMinimumSize = new Vector2(0, box);
        }
        return label;
    }

    /// <summary>Clear space of <paramref name="height"/>.</summary>
    public static Control Gap(float height) => new() { CustomMinimumSize = new Vector2(0, height), MouseFilter = Control.MouseFilterEnum.Ignore };

    // ------------------------------------------------------------------ parts

    /// <summary>
    /// The head: the icon on its plate at the left, the name (bold 17, up to two lines 22 apart)
    /// 48 to the right of the margin, and the muted 14 line 1 under it.
    /// </summary>
    public static Control Head(Texture2D? icon, string name, Color nameColour, string sub, Color? subColour = null, bool shadow = true)
    {
        var head = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        head.AddThemeConstantOverride("separation", 0);
        head.AddChild(new HoverPlate(icon));
        var titles = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        titles.AddThemeConstantOverride("separation", 0);
        head.AddChild(titles);
        var title = Text(name, 17, nameColour, bold: true, shadow: shadow, wrap: Inner - HoverPlate.Room, lineStep: 22);
        title.MaxLinesVisible = 2;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.CustomMinimumSize = new Vector2(Inner - HoverPlate.Room, 22);
        titles.AddChild(title);
        if (sub != "")
        {
            titles.AddChild(Gap(1));
            var line = Text(sub, 14, subColour ?? Muted, shadow: shadow, box: 18);
            line.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            line.CustomMinimumSize = new Vector2(Inner - HoverPlate.Room, 18);
            titles.AddChild(line);
        }
        return head;
    }

    /// <summary>A rule across the card: <paramref name="above"/> clear, the 1 line, <paramref name="below"/> clear.</summary>
    public static Control Rule(bool fade = false, float above = 9, float below = 9) => new HoverRule(fade, above, below);

    /// <summary>A value row, 20 high: the label (15, muted) at the left, the value (bold 15) at the right.</summary>
    public static Control Row(string label, string value, Color? valueColour = null, bool shadow = true, Color? labelColour = null)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, RowHeight) };
        row.AddThemeConstantOverride("separation", 9);
        var left = Text(label, 15, labelColour ?? Muted, shadow: shadow, box: RowHeight);
        left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        left.ClipText = true;
        left.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(left);
        if (value != "")
        {
            var right = Text(value, 15, valueColour ?? Ink, bold: true, shadow: shadow, box: RowHeight);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(right);
        }
        return row;
    }

    /// <summary>A line of text, 20 high, cut with an ellipsis when too wide; an optional muted note at the right.</summary>
    public static Control Line(string text, Color colour, int size = 15, bool bold = false, string right = "", int rightSize = 13, bool shadow = true)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, size >= 15 ? RowHeight : 18) };
        row.AddThemeConstantOverride("separation", 9);
        var left = Text(text, size, colour, bold, shadow, box: size >= 15 ? RowHeight : 18);
        left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        left.ClipText = true;
        left.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(left);
        if (right != "") row.AddChild(Text(right, rightSize, Muted, shadow: shadow, box: size >= 15 ? RowHeight : 18));
        return row;
    }

    /// <summary>A paragraph: 15 on lines 21 apart (14 on lines 20 apart), wrapped to the card.</summary>
    public static Label Paragraph(string text, Color colour, int size = 15, bool shadow = true, float width = Inner) =>
        Text(text, size, colour, shadow: shadow, wrap: width, lineStep: size >= 15 ? 21 : 20);

    /// <summary>A tag plate: bold 14 gold on <c>#1E1913</c> with a <c>#3C3224</c> edge.</summary>
    public static Control Tag(string text, bool shadow = true)
    {
        var plate = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var box = new StyleBoxFlat { BgColor = PlateFill, BorderColor = PlateEdge };
        box.SetBorderWidthAll(1);
        box.ContentMarginLeft = box.ContentMarginRight = 6;
        box.ContentMarginTop = box.ContentMarginBottom = 1;
        plate.AddThemeStyleboxOverride("panel", box);
        plate.AddChild(Text(text, 14, Gold, bold: true, shadow: shadow, box: 18));
        return plate;
    }

    /// <summary>Tags flowing across the card, 6 apart.</summary>
    public static HFlowContainer Tags(IEnumerable<string> tags, bool shadow = true)
    {
        var flow = new HFlowContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(Inner, 0) };
        flow.AddThemeConstantOverride("h_separation", 6);
        flow.AddThemeConstantOverride("v_separation", 4);
        foreach (var tag in tags) flow.AddChild(Tag(tag, shadow));
        return flow;
    }

    // ------------------------------------------------------------------ the tooltip standard

    /// <summary>The tooltip's plate: the tooltip piece, 9 at the sides and 3 above and below inside its 2 frame.</summary>
    public static StyleBox TooltipBox() => AcuiArt.Tooltip(2 + 9, 2 + 3);

    /// <summary>A line of tooltip text: 13 on a 19 line (the title bold and gold).</summary>
    public static Label TooltipText(string text, Color? colour = null, bool title = false, float wrap = 0)
    {
        var label = Text(text, 13, colour ?? (title ? Gold : Ink), bold: title, shadow: false, box: wrap > 0 ? 0 : 19, wrap: wrap, lineStep: wrap > 0 ? 19 : 0);
        return label;
    }

    /// <summary>The hairline between groups of a titled tooltip, 4 above and below.</summary>
    public static Control TooltipHairline() => new HoverRule(false, 4, 4);
}

/// <summary>
/// The hover card's ground and border, element for element as the layouts draw it: the dark
/// edge (85%), the <c>#907854</c> line inside it, the corner pixels that round it, and inside
/// those the middle of the tooltip piece (its own frame lies outside the card and is not shown).
/// </summary>
public partial class HoverCardBox : StyleBox
{
    private static readonly Color Edge = Color.FromHtml("#000000D9");
    private static readonly Color CornerOuter = Color.FromHtml("#00000045");
    private static readonly Color CornerSide = Color.FromHtml("#000000C7");
    private static readonly Color CornerLine = Color.FromHtml("#907854C9");

    public override void _Draw(Rid ci, Rect2 rect)
    {
        var o = rect.Position.Round();
        float w = Mathf.Round(rect.Size.X), h = Mathf.Round(rect.Size.Y);
        if (w < 6 || h < 6) return;
        // The ground: the tooltip piece's middle, stretched inside the border.
        if (AcuiArt.Get("tooltip") is { } tip && AcuiArt.Info("tooltip") is { } p)
        {
            var source = new Rect2(p.Left, p.Top, p.Width - p.Left - p.Right, p.Height - p.Top - p.Bottom);
            RenderingServer.CanvasItemAddTextureRectRegion(ci, new Rect2(o + new Vector2(2, 2), w - 4, h - 4), tip.GetRid(), source);
        }
        void Fill(float x, float y, float fw, float fh, Color c) => RenderingServer.CanvasItemAddRect(ci, new Rect2(o.X + x, o.Y + y, fw, fh), c);
        Fill(2, 0, w - 4, 1, Edge);
        Fill(2, h - 1, w - 4, 1, Edge);
        Fill(0, 2, 1, h - 4, Edge);
        Fill(w - 1, 2, 1, h - 4, Edge);
        Fill(2, 1, w - 4, 1, HoverCard.ThinLine);
        Fill(2, h - 2, w - 4, 1, HoverCard.ThinLine);
        Fill(1, 2, 1, h - 4, HoverCard.ThinLine);
        Fill(w - 2, 2, 1, h - 4, HoverCard.ThinLine);
        foreach (var (cx, cy, dx, dy) in new[] { (0f, 0f, 1f, 1f), (w - 1, 0f, -1f, 1f), (0f, h - 1, 1f, -1f), (w - 1, h - 1, -1f, -1f) })
        {
            Fill(cx, cy, 1, 1, CornerOuter);
            Fill(cx + dx, cy, 1, 1, CornerSide);
            Fill(cx, cy + dy, 1, 1, CornerSide);
            Fill(cx + dx, cy + dy, 1, 1, Edge);
            Fill(cx + dx, cy + dy, 1, 1, CornerLine);
        }
    }
}

/// <summary>The head's icon: 37 on a plate ringed by a 1 <c>#907854</c> line, 1 down from the text's top.</summary>
public partial class HoverPlate : Control
{
    /// <summary>From the card's margin to the name.</summary>
    public const float Room = 48;
    private readonly Texture2D? _icon;

    public HoverPlate(Texture2D? icon)
    {
        _icon = icon;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(Room, 40);
        TextureFilter = TextureFilterEnum.Nearest;
    }

    public override void _Draw()
    {
        // Card coordinates: the ring at (13, 13) 39 square, the icon at (14, 14) 37 square; the margin is at (14, 12).
        var ring = new Rect2(-1, 1, 39, 39);
        if (_icon is not null) DrawTextureRect(_icon, new Rect2(0, 2, 37, 37), false);
        DrawRect(new Rect2(ring.Position + new Vector2(0.5f, 0.5f), ring.Size - Vector2.One), HoverCard.ThinLine, false, 1);
    }
}

/// <summary>A rule across the card: solid <c>#544836</c>, or <c>#907854</c> fading in and out over 30 at each end.</summary>
public partial class HoverRule : Control
{
    private readonly bool _fade;
    private readonly float _above;

    public HoverRule(bool fade, float above, float below)
    {
        _fade = fade;
        _above = above;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(0, above + 1 + below);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    public override void _Draw()
    {
        float w = Size.X;
        if (!_fade)
        {
            DrawRect(new Rect2(0, _above, w, 1), HoverCard.SectionLine);
            return;
        }
        var clear = HoverCard.ThinLine with { A = 0 };
        float end = Math.Min(30, w / 2);
        var points = new[] { new Vector2(0, _above), new Vector2(end, _above), new Vector2(w - end, _above), new Vector2(w, _above) };
        var colours = new[] { clear, HoverCard.ThinLine, HoverCard.ThinLine, clear };
        for (int i = 0; i < 3; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            DrawPolygon(new[] { a, b, b + new Vector2(0, 1), a + new Vector2(0, 1) }, new[] { colours[i], colours[i + 1], colours[i + 1], colours[i] });
        }
    }
}
