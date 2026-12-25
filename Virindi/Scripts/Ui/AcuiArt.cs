using Godot;

namespace Virindi.Ui;

/// <summary>
/// The ACUI interface art (Assets/acui, by gvbz, MIT; game/ pictures come from AC's own files):
/// textures by name ("slot_empty_ready", "game/mainpack_closed"), read straight from the PNGs
/// and cached, so new pieces work without an editor import. Main thread only.
/// <para>
/// Pieces are drawn the way the set's manifest (Assets/acui/100/manifest.json) says: a nine-slice
/// piece keeps its margins unstretched, and the clear padding baked around the art (for a glow
/// or a shadow) overhangs the control's box instead of taking part in layout (ACUI guide 03).
/// </para>
/// </summary>
public static class AcuiArt
{
    public const string Root = "res://Assets/acui/";
    private static readonly Dictionary<string, Texture2D?> Cache = new();

    /// <summary>A piece of the 100% set ("slot_empty_ready") or a game picture ("game/mainpack_closed"); null if missing.</summary>
    public static Texture2D? Get(string name)
    {
        if (Cache.TryGetValue(name, out var cached)) return cached;
        Texture2D? texture = null;
        if (LoadImage(name) is { } image) texture = ImageTexture.CreateFromImage(image);
        Cache[name] = texture;
        return texture;
    }

    private static Image? LoadImage(string name)
    {
        string path = Root + (name.Contains('/') ? name : "100/" + name) + ".png";
        // Callers probe optional looks (a button's "_disabled"); a missing piece is not an error.
        if (!Has(path)) return null;
        try
        {
            var image = LoadPng(path);
            if (image is not null && !image.IsEmpty()) return image;
        }
        catch (Exception ex) { GD.PushWarning($"ACUI art {name} unreadable: {ex.Message}"); }
        return null;
    }

    /// <summary>
    /// Reads a PNG from the project (res://) through Godot's file system, which works both from
    /// the project folder and from an exported build's pack (where res:// has no disk path).
    /// </summary>
    public static Image? LoadPng(string path)
    {
        // The raw file (the project folder); an exported build has only Godot's imported copy.
        var bytes = Godot.FileAccess.FileExists(path) ? Godot.FileAccess.GetFileAsBytes(path) : [];
        if (bytes.Length > 0)
        {
            var image = new Image();
            if (image.LoadPngFromBuffer(bytes) == Error.Ok) return image;
        }
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path)?.GetImage() : null;
    }

    /// <summary>True if the project has <paramref name="path"/>, as a raw file or as an imported resource (an exported build).</summary>
    public static bool Has(string path) => Godot.FileAccess.FileExists(path) || ResourceLoader.Exists(path);

    // ------------------------------------------------------------------ manifest

    /// <summary>How a piece is drawn: its picture size, nine-slice margins (picture pixels, padding included) and padding.</summary>
    public readonly record struct Piece(string Draw, int Width, int Height, int Left, int Top, int Right, int Bottom, int Pad)
    {
        /// <summary>The piece's box: the picture less its padding.</summary>
        public Vector2 BoxSize => new(Width - 2 * Pad, Height - 2 * Pad);
    }

    private static Dictionary<string, Piece>? _pieces;

    /// <summary>The manifest entry of a piece of the 100% set, or null.</summary>
    public static Piece? Info(string name)
    {
        _pieces ??= LoadManifest();
        return _pieces.TryGetValue(name, out var piece) ? piece : null;
    }

    private static Dictionary<string, Piece> LoadManifest()
    {
        var pieces = new Dictionary<string, Piece>();
        try
        {
            string text = Godot.FileAccess.GetFileAsString(Root + "100/manifest.json");
            if (Json.ParseString(text).AsGodotDictionary() is not { } root || !root.ContainsKey("pieces")) return pieces;
            foreach (var (key, value) in root["pieces"].AsGodotDictionary())
            {
                var p = value.AsGodotDictionary();
                int[] m = p.ContainsKey("margins") ? p["margins"].AsInt32Array() : new int[4];
                int pad = p.ContainsKey("design") && p["design"].AsGodotDictionary() is { } d && d.ContainsKey("pad") ? d["pad"].AsInt32() : 0;
                pieces[key.AsString()] = new Piece(p["draw"].AsString(), p["w"].AsInt32(), p["h"].AsInt32(), m[0], m[1], m[2], m[3], pad);
            }
        }
        catch (Exception ex) { GD.PushWarning($"ACUI manifest unreadable: {ex.Message}"); }
        return pieces;
    }

    // ------------------------------------------------------------------ style boxes

    /// <summary>A nine-patch style box from a piece, with the given border kept unstretched on each side.</summary>
    public static StyleBox Box(string name, int border, int contentMargin = -1)
    {
        if (Get(name) is not { } texture) return new StyleBoxEmpty();
        var box = new StyleBoxTexture { Texture = texture };
        box.TextureMarginLeft = box.TextureMarginRight = box.TextureMarginTop = box.TextureMarginBottom = border;
        int content = contentMargin < 0 ? border : contentMargin;
        box.ContentMarginLeft = box.ContentMarginRight = box.ContentMarginTop = box.ContentMarginBottom = content;
        return box;
    }

    /// <summary>
    /// A nine-slice piece as the manifest draws it: margins from the manifest, the padding
    /// overhanging the box. Content margins default to the art's own margins (without the padding).
    /// </summary>
    public static StyleBox Nine(string name, float content = -1) => Nine(name, content, content, content, content);

    /// <summary><see cref="Nine(string, float)"/> with a content margin per side (-1: the art's own margin).</summary>
    public static StyleBox Nine(string name, float left, float top, float right, float bottom)
    {
        if (Get(name) is not { } texture || Info(name) is not { } p) return new StyleBoxEmpty();
        return NineFrom(texture, p.Left, p.Top, p.Right, p.Bottom, p.Pad, left, top, right, bottom);
    }

    private static StyleBoxTexture NineFrom(Texture2D texture, int l, int t, int r, int b, int pad, float left, float top, float right, float bottom)
    {
        var box = new StyleBoxTexture { Texture = texture };
        box.TextureMarginLeft = l;
        box.TextureMarginTop = t;
        box.TextureMarginRight = r;
        box.TextureMarginBottom = b;
        box.ExpandMarginLeft = box.ExpandMarginTop = box.ExpandMarginRight = box.ExpandMarginBottom = pad;
        box.ContentMarginLeft = left >= 0 ? left : Math.Max(0, l - pad);
        box.ContentMarginTop = top >= 0 ? top : Math.Max(0, t - pad);
        box.ContentMarginRight = right >= 0 ? right : Math.Max(0, r - pad);
        box.ContentMarginBottom = bottom >= 0 ? bottom : Math.Max(0, b - pad);
        return box;
    }

    /// <summary>A tile piece repeated 1:1 over the whole box from its top left (tile_stone, tile_grain, tile_cloud).</summary>
    public static StyleBoxTexture Tile(string name, float alpha = 1f)
    {
        var box = new StyleBoxTexture
        {
            Texture = Get(name),
            AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Tile,
            AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Tile,
            ModulateColor = new Color(1, 1, 1, alpha),
        };
        return box;
    }

    /// <summary>
    /// A drop-down face (drop_ready, drop_hover, drop_held, drop_open) with the arrow painted out,
    /// so the face stretches to any height without stretching its arrow; draw <see cref="DropArrow"/> on it.
    /// </summary>
    public static StyleBox DropFace(string name, float left = 10, float top = 3, float right = 10, float bottom = 3)
    {
        string key = name + "#plain";
        if (!Cache.TryGetValue(key, out var texture))
        {
            texture = null;
            if (LoadImage(name) is { } image && Info(name) is { } p)
            {
                // The arrow sits in the right margin, between the fixed right edge (left's width) and the middle.
                int from = p.Width - p.Right, to = p.Width - p.Left, source = p.Width / 2;
                for (int x = from; x < to; x++)
                for (int y = 0; y < p.Height; y++)
                    image.SetPixel(x, y, image.GetPixel(source, y));
                texture = ImageTexture.CreateFromImage(image);
            }
            Cache[key] = texture;
        }
        if (texture is null || Info(name) is not { } piece) return new StyleBoxEmpty();
        return NineFrom(texture, piece.Left, piece.Top, piece.Left, piece.Bottom, piece.Pad, left, top, right, bottom);
    }

    /// <summary>The drop-down arrow, cut whole from drop_ready (or drop_open: pointing up).</summary>
    public static Texture2D? DropArrow(bool open = false)
    {
        string name = open ? "drop_open" : "drop_ready";
        string key = name + "#arrow";
        if (Cache.TryGetValue(key, out var cached)) return cached;
        Texture2D? arrow = null;
        if (LoadImage(name) is { } image && Info(name) is { } p)
        {
            // The arrow alone: the right margin's middle rows, less the face behind it.
            int width = p.Right - p.Left, height = 12, x0 = p.Width - p.Right, y0 = (p.Height - height) / 2;
            var cut = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
            for (int y = 0; y < height; y++)
            {
                var face = image.GetPixel(p.Width / 2, y0 + y);
                for (int x = 0; x < width; x++)
                {
                    var c = image.GetPixel(x0 + x, y0 + y);
                    float d = Math.Abs(c.R - face.R) + Math.Abs(c.G - face.G) + Math.Abs(c.B - face.B);
                    cut.SetPixel(x, y, d < 0.08f ? Colors.Transparent : c with { A = Math.Clamp(d * 2f, 0f, 1f) * c.A });
                }
            }
            arrow = ImageTexture.CreateFromImage(cut);
        }
        Cache[key] = arrow;
        return arrow;
    }

    /// <summary>A whole piece with its padding trimmed to <paramref name="keepPad"/> (for theme icons, which take part in layout).</summary>
    public static Texture2D? Trimmed(string name, int keepPad = 0)
    {
        if (Get(name) is not { } texture) return null;
        int pad = Info(name)?.Pad ?? 0;
        int cut = Math.Max(0, pad - keepPad);
        if (cut == 0) return texture;
        var size = texture.GetSize();
        return new AtlasTexture { Atlas = texture, Region = new Rect2(cut, cut, size.X - 2 * cut, size.Y - 2 * cut) };
    }

    /// <summary>A whole piece's picture trimmed so its box (picture less padding) is centred in a picture of <paramref name="size"/>.</summary>
    public static Texture2D? Fitted(string name, Vector2 size)
    {
        if (Get(name) is not { } texture) return null;
        var full = texture.GetSize();
        var cut = ((full - size) / 2).Max(Vector2.Zero);
        return new AtlasTexture { Atlas = texture, Region = new Rect2(cut, full - 2 * cut) };
    }

    // ------------------------------------------------------------------ windows and boxes

    /// <summary>The framed window: shadow, stone ground, title bar (when <paramref name="titleHeight"/> &gt; 0) and frame_thin.</summary>
    public static AcuiWindowBox Window(int titleHeight = AcuiWindowBox.TitleBarHeight, float side = 12, float bottom = 12) =>
        new(titleHeight) { ContentMarginLeft = side, ContentMarginRight = side, ContentMarginTop = AcuiWindowBox.FrameWidth, ContentMarginBottom = bottom };

    /// <summary>The tooltip's 2 px bevel frame, wrapped to its text.</summary>
    public static StyleBox Tooltip(float sides = 10, float topBottom = 6) => Nine("tooltip", sides, topBottom, sides, topBottom);

    /// <summary>
    /// A tooltip card on ACUI's tooltip bevel. <paramref name="accent"/> (an item's quality, a spell's
    /// school) keeps WoW's coloured edge as a thin line just inside the bevel.
    /// </summary>
    public static StyleBox TooltipCard(Color? accent = null, float margin = 10)
    {
        var card = new AcuiLayeredBox();
        card.Layers.Add((Tooltip(), 0));
        if (accent is { } colour)
        {
            var line = new StyleBoxFlat { DrawCenter = false, BorderColor = colour with { A = 0.75f } };
            line.SetBorderWidthAll(1);
            card.Layers.Add((line, 2));
        }
        card.SetContentMarginAll(margin);
        return card;
    }

    /// <summary>A list's box (list_box).</summary>
    public static StyleBox ListBox(float content = 6) => Nine("list_box", content);

    /// <summary>A sunk area (inset).</summary>
    public static StyleBox Inset(float content = 8) => Nine("inset", content);

    /// <summary>A list row in one of its states: ready, hover, held, selected.</summary>
    public static StyleBox Row(string state, float sides = 6, float topBottom = 3) => Nine("row_" + state, sides, topBottom, sides, topBottom);

    /// <summary>A heading as ACUI draws one: the diamond marker, the text, then the gold line fading out.</summary>
    public static HBoxContainer Heading(string text, out Label label, int size = 16)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        row.AddThemeConstantOverride("separation", 6);
        if (Fitted("heading_marker", new Vector2(9, 22)) is { } marker)
            row.AddChild(new TextureRect { Texture = marker, StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
        label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        Palette.StyleHeading(label, size);
        row.AddChild(label);
        var line = HeadingLine();
        line.CustomMinimumSize = new Vector2(140, 2);
        row.AddChild(line);
        return row;
    }

    /// <summary>The gold heading line, 2 high, fading out to the right; fills the width it is given.</summary>
    public static Control HeadingLine()
    {
        var line = new TextureRect
        {
            Texture = Get("heading_line"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(24, 2),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        return line;
    }

    /// <summary>The double rule between parts of a page, with its gem in the middle when <paramref name="gem"/>.</summary>
    public static Control Rule(bool gem = true)
    {
        var holder = new Control { CustomMinimumSize = new Vector2(0, gem ? 14 : 8), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var rule = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        rule.AddThemeStyleboxOverride("panel", Nine("rule", 0));
        rule.SetAnchorsPreset(Control.LayoutPreset.HcenterWide);
        rule.OffsetTop = -3;
        rule.OffsetBottom = 3;
        holder.AddChild(rule);
        if (gem && Fitted("rule_gem", new Vector2(14, 12)) is { } picture)
        {
            var g = new TextureRect { Texture = picture, MouseFilter = Control.MouseFilterEnum.Ignore };
            g.SetAnchorsPreset(Control.LayoutPreset.Center);
            g.OffsetLeft = -7;
            g.OffsetRight = 7;
            g.OffsetTop = -6;
            g.OffsetBottom = 6;
            holder.AddChild(g);
        }
        return holder;
    }

    /// <summary>
    /// Makes a label an ACUI heading in one control: the diamond marker before the text and the
    /// gold heading line under it, fading out to the right (Quattrocento Bold, ACUI gold).
    /// </summary>
    public static Label HeadingLabel(Label label, int size = 16)
    {
        Palette.StyleHeading(label, size);
        label.AddThemeStyleboxOverride("normal", new AcuiHeadingBox());
        return label;
    }

    /// <summary>Gives a row panel ACUI's row looks: row_ready, and row_hover while the pointer is on it.</summary>
    public static T HoverRow<T>(T row, float sides = 5, float topBottom = 3) where T : Control
    {
        var ready = Row("ready", sides, topBottom);
        var hover = Row("hover", sides, topBottom);
        row.AddThemeStyleboxOverride("panel", ready);
        row.MouseEntered += () => row.AddThemeStyleboxOverride("panel", hover);
        row.MouseExited += () => row.AddThemeStyleboxOverride("panel", ready);
        return row;
    }

    /// <summary>
    /// A toggle button used as a tab down a window's side (WoW-style side tabs): ACUI's grey button,
    /// its hover look, and the selected tab lit with the gold-edged hover face and gold text.
    /// </summary>
    public static void StyleSideTab(Button tab, int fontSize = 14)
    {
        tab.AddThemeStyleboxOverride("normal", Nine("button_grey", 8, 4, 8, 4));
        tab.AddThemeStyleboxOverride("hover", Nine("button_grey_hover", 8, 4, 8, 4));
        tab.AddThemeStyleboxOverride("pressed", Nine("button_red", 8, 4, 8, 4));
        tab.AddThemeStyleboxOverride("hover_pressed", Nine("button_red_hover", 8, 4, 8, 4));
        tab.AddThemeStyleboxOverride("disabled", Nine("button_grey_disabled", 8, 4, 8, 4));
        tab.AddThemeFontOverride("font", Palette.TitleFont);
        tab.AddThemeFontSizeOverride("font_size", fontSize);
        tab.AddThemeColorOverride("font_color", Palette.TextDim);
        tab.AddThemeColorOverride("font_hover_color", Palette.Ink);
        tab.AddThemeColorOverride("font_pressed_color", Palette.TitleGold);
        tab.AddThemeColorOverride("font_hover_pressed_color", Palette.TitleGold);
    }

    /// <summary>
    /// A toggle button used as a top tab or a filter chip (WoW-style tab strips): ACUI's tab piece
    /// in its ready, hover and selected looks.
    /// </summary>
    public static void StyleTab(Button tab, int fontSize = 14, float sides = 10)
    {
        tab.AddThemeStyleboxOverride("normal", Nine("tab_ready", sides, 5, sides, 3));
        tab.AddThemeStyleboxOverride("hover", Nine("tab_hover", sides, 5, sides, 3));
        tab.AddThemeStyleboxOverride("pressed", Nine("tab_selected", sides, 5, sides, 3));
        tab.AddThemeStyleboxOverride("hover_pressed", Nine("tab_selected", sides, 5, sides, 3));
        tab.AddThemeStyleboxOverride("disabled", Nine("tab_held", sides, 5, sides, 3));
        tab.AddThemeFontOverride("font", Palette.TitleFont);
        tab.AddThemeFontSizeOverride("font_size", fontSize);
        tab.AddThemeColorOverride("font_color", Palette.TextDim);
        tab.AddThemeColorOverride("font_hover_color", Palette.Ink);
        tab.AddThemeColorOverride("font_pressed_color", Palette.TitleGold);
        tab.AddThemeColorOverride("font_hover_pressed_color", Palette.TitleGold);
    }

    /// <summary>A toggle used as a filter in a list (drop-row looks: dark, lit bronze when selected).</summary>
    public static void StyleChip(Button chip, int fontSize = 12)
    {
        chip.AddThemeStyleboxOverride("normal", Nine("drop_row_ready", 6, 2, 6, 2));
        chip.AddThemeStyleboxOverride("hover", Nine("drop_row_hover", 6, 2, 6, 2));
        chip.AddThemeStyleboxOverride("pressed", Nine("drop_row_selected", 6, 2, 6, 2));
        chip.AddThemeStyleboxOverride("hover_pressed", Nine("drop_row_selected", 6, 2, 6, 2));
        chip.AddThemeFontSizeOverride("font_size", fontSize);
        chip.AddThemeColorOverride("font_hover_color", Palette.Ink);
        chip.AddThemeColorOverride("font_pressed_color", Palette.TitleGold);
        chip.AddThemeColorOverride("font_hover_pressed_color", Palette.TitleGold);
    }

    /// <summary>
    /// Dresses a vertical scrollbar in ACUI's chain kind (blue handle on a gold chain), which the
    /// standards give the chat windows, examine and the pack windows.
    /// </summary>
    public static void ChainScrollBar(VScrollBar bar)
    {
        var track = new StyleBoxTexture { Texture = Get("scroll_chain_track_tile"), AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Tile };
        bar.AddThemeStyleboxOverride("scroll", track);
        bar.AddThemeStyleboxOverride("scroll_focus", track);
        bar.AddThemeStyleboxOverride("grabber", Nine("scroll_chain_thumb_ready", 0, 6, 0, 6));
        bar.AddThemeStyleboxOverride("grabber_highlight", Nine("scroll_chain_thumb_hover", 0, 6, 0, 6));
        bar.AddThemeStyleboxOverride("grabber_pressed", Nine("scroll_chain_thumb_held", 0, 6, 0, 6));
        foreach (var (icon, piece) in new[]
        {
            ("decrement", "scroll_chain_cap_up_ready"), ("decrement_highlight", "scroll_chain_cap_up_hover"), ("decrement_pressed", "scroll_chain_cap_up_held"),
            ("increment", "scroll_chain_cap_down_ready"), ("increment_highlight", "scroll_chain_cap_down_hover"), ("increment_pressed", "scroll_chain_cap_down_held"),
        })
            if (Trimmed(piece) is { } texture) bar.AddThemeIconOverride(icon, texture);
    }

    /// <summary>A small button in ACUI's low red look (2 px frame), for dense rows and title bars.</summary>
    public static T LowButton<T>(T button, int fontSize = 13, float sides = 8) where T : Button
    {
        button.AddThemeStyleboxOverride("normal", Nine("button_red_low", sides, 2, sides, 2));
        button.AddThemeStyleboxOverride("hover", Nine("button_red_low_hover", sides, 2, sides, 2));
        button.AddThemeStyleboxOverride("pressed", Nine("button_red_low_pressed", sides, 3, sides, 1));
        button.AddThemeStyleboxOverride("hover_pressed", Nine("button_red_low_pressed", sides, 3, sides, 1));
        button.AddThemeStyleboxOverride("disabled", Nine("button_red_low_disabled", sides, 2, sides, 2));
        button.AddThemeColorOverride("font_disabled_color", Color.FromHtml("#7D7A73"));
        button.AddThemeFontSizeOverride("font_size", fontSize);
        return button;
    }

    /// <summary>The window's close button (winbtn_close), 24, with its hover and held looks.</summary>
    public static AcuiButton CloseButton(string tooltip = "Close") => new("winbtn_close") { TooltipText = tooltip };

    /// <summary>The main backpack picture (closed, or open while its contents are shown).</summary>
    public static Texture2D? MainPack(bool open = false) => Get(open ? "game/mainpack_open" : "game/mainpack_closed");
}

/// <summary>
/// The framed window of ACUI (guide 03, "The window frame, worked through"): shadow_panel behind,
/// the ground colour under tile_stone and tile_grain, tile_cloud and a dark fade over the body,
/// the titlebar across the top of the inside, and frame_thin over all of it. The window lays out
/// its own title row: <see cref="TitleBarHeight"/> high, right under the top content margin.
/// </summary>
public partial class AcuiWindowBox : StyleBox
{
    public const int TitleBarHeight = 40;
    public const int FrameWidth = 4;

    private static StyleBox? _shadow, _frame, _titlebar;
    private static StyleBoxTexture? _stone, _grain, _cloud;
    private static Texture2D? _fade;

    public AcuiWindowBox() : this(TitleBarHeight) { }

    public AcuiWindowBox(int titleHeight) => TitleHeight = titleHeight;

    /// <summary>Height of the title bar drawn inside the top of the frame (0: none).</summary>
    public int TitleHeight { get; set; }

    /// <summary>The player's Background Color under the stone (ACUI's default, Oxblood).</summary>
    public Color Ground { get; set; } = Palette.Ground;

    /// <summary>Fades the ground only; frame, title bar and content stay solid.</summary>
    public float Opacity { get; set; } = 0.97f;

    /// <summary>
    /// How strongly the stone shows (1 = as drawn). Held back a little so dense WoW-style text
    /// stays easy to read on it.
    /// </summary>
    public float StoneStrength { get; set; } = 0.55f;

    /// <summary>Draw the soft shadow behind the window.</summary>
    public bool Shadow { get; set; } = true;

    public override Rect2 _GetDrawRect(Rect2 rect) => Shadow ? rect.Grow(40) : rect.Grow(8);

    public override void _Draw(Rid canvasItem, Rect2 rect)
    {
        _shadow ??= AcuiArt.Nine("shadow_panel", 0);
        _frame ??= AcuiArt.Nine("frame_thin", 0);
        _titlebar ??= AcuiArt.Nine("titlebar", 0);
        _stone ??= AcuiArt.Tile("tile_stone");
        _grain ??= AcuiArt.Tile("tile_grain");
        _cloud ??= AcuiArt.Tile("tile_cloud");
        _fade ??= FadeTexture();

        if (Shadow) _shadow.Draw(canvasItem, rect);
        var inside = rect.Grow(-FrameWidth);
        if (inside.Size.X <= 0 || inside.Size.Y <= 0) return;
        RenderingServer.CanvasItemAddRect(canvasItem, inside, Ground with { A = Ground.A * Opacity });
        var tint = new Color(1, 1, 1, Opacity);
        _stone.ModulateColor = new Color(1, 1, 1, Opacity * StoneStrength);
        _grain.ModulateColor = _cloud.ModulateColor = tint;
        _stone.Draw(canvasItem, inside);
        _grain.Draw(canvasItem, inside);
        float title = Math.Min(TitleHeight, inside.Size.Y);
        var body = new Rect2(inside.Position.X, inside.Position.Y + title, inside.Size.X, inside.Size.Y - title);
        if (body.Size.Y > 0)
        {
            _cloud.Draw(canvasItem, body);
            if (_fade is not null)
                RenderingServer.CanvasItemAddTextureRect(canvasItem, new Rect2(body.Position, body.Size.X, Math.Min(140, body.Size.Y)), _fade.GetRid(), false, tint);
        }
        if (title > 0) _titlebar.Draw(canvasItem, new Rect2(inside.Position, inside.Size.X, title));
        _frame.Draw(canvasItem, rect);
    }

    private static Texture2D FadeTexture()
    {
        var gradient = new Gradient();
        gradient.SetColor(0, new Color(0, 0, 0, 0.45f));
        gradient.SetColor(1, new Color(0, 0, 0, 0));
        return new GradientTexture2D { Gradient = gradient, FillFrom = new Vector2(0.5f, 0), FillTo = new Vector2(0.5f, 1), Width = 4, Height = 64 };
    }
}

/// <summary>
/// A button drawn from a whole ACUI piece family with its looks: <c>family</c>, <c>family_hover</c>,
/// <c>family_held</c> (and <c>family_disabled</c>), e.g. winbtn_close, winbtn_pin, page_arrow_up.
/// The picture is centred on the button's box and its glow padding overhangs it. A family whose
/// looks end in _ready (slider_handle_ready) works too.
/// </summary>
public partial class AcuiButton : BaseButton
{
    private readonly string _family;

    public AcuiButton(string family, int size = 24)
    {
        _family = family;
        CustomMinimumSize = new Vector2(size, size);
        FocusMode = FocusModeEnum.None;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _Draw()
    {
        string state = GetDrawMode() switch
        {
            DrawMode.Pressed or DrawMode.HoverPressed => "_held",
            DrawMode.Hover => "_hover",
            DrawMode.Disabled => "_disabled",
            _ => "",
        };
        var texture = AcuiArt.Get(_family + state) ?? AcuiArt.Get(_family + (state == "" ? "_ready" : state)) ?? AcuiArt.Get(_family) ?? AcuiArt.Get(_family + "_ready");
        if (texture is null) return;
        var modulate = Disabled && AcuiArt.Get(_family + "_disabled") is null ? new Color(1, 1, 1, 0.5f) : Colors.White;
        DrawTexture(texture, ((Size - texture.GetSize()) / 2).Round(), modulate);
    }
}

/// <summary>A label's box drawing ACUI's heading_marker at its left and heading_line along its bottom.</summary>
public partial class AcuiHeadingBox : StyleBox
{
    public AcuiHeadingBox()
    {
        ContentMarginLeft = 16;
        ContentMarginRight = 4;
        ContentMarginTop = 2;
        ContentMarginBottom = 5;
    }

    public override void _Draw(Rid canvasItem, Rect2 rect)
    {
        if (AcuiArt.Get("heading_marker") is { } marker && AcuiArt.Info("heading_marker") is { } p)
        {
            var size = marker.GetSize();
            var at = new Vector2(rect.Position.X + 3 - p.Pad, rect.Position.Y + (rect.Size.Y - ContentMarginBottom + ContentMarginTop - size.Y) / 2);
            RenderingServer.CanvasItemAddTextureRect(canvasItem, new Rect2(at.Round(), size), marker.GetRid());
        }
        if (AcuiArt.Get("heading_line") is { } line)
            RenderingServer.CanvasItemAddTextureRect(canvasItem, new Rect2(rect.Position.X, rect.End.Y - 2, rect.Size.X, 2), line.GetRid());
    }
}

/// <summary>Several style boxes drawn one over another, each inset by its own amount.</summary>
public partial class AcuiLayeredBox : StyleBox
{
    public List<(StyleBox Box, float Inset)> Layers { get; } = new();

    public override Rect2 _GetDrawRect(Rect2 rect) => rect.Grow(24);

    public override void _Draw(Rid canvasItem, Rect2 rect)
    {
        foreach (var (box, inset) in Layers) box.Draw(canvasItem, rect.Grow(-inset));
    }
}
