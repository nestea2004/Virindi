using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The pack, loot and vendor windows' art as AC++ draws them (ACUI-src/layouts/windows/
/// main_pack_window, loot, vendor): the thin border and stone ground of the main pack's window,
/// the framed window (shadow_panel, stone, cloud, the dark fade, frame_thin) of loot and vendor,
/// slot counts, 36 px icons, the chain scrollbars, tabs and buttons. Sizes are design pixels.
/// </summary>
public static class PackArt
{
    /// <summary>A slot and the step from one slot to the next (40 with 2 between).</summary>
    public const int Slot = 40, Step = 42;

    public static readonly Color Line = Color.FromHtml("#907854");
    public static readonly Color Edge = Color.FromHtml("#000000D9");
    public static readonly Color Ground = Color.FromHtml("#1A0F0E");
    public static readonly Color Name = Color.FromHtml("#F6EAB3");
    public static readonly Color Ink = Color.FromHtml("#F9F9F3");
    public static readonly Color Dim = Color.FromHtml("#A8A49A");
    public static readonly Color Disabled = Color.FromHtml("#7D7A73");
    public static readonly Color Number = Color.FromHtml("#79D279");
    public static readonly Color Highlight = Color.FromHtml("#FFFF00");
    /// <summary>Clear black (Colors.Transparent is clear white, which greys a fade to black).</summary>
    public static readonly Color Clear = new(0, 0, 0, 0);

    public static Font Regular => Palette.Serif;
    public static Font Bold => Palette.SerifBold;

    // ------------------------------------------------------------------ the main pack's window

    /// <summary>
    /// The thin border: 1 of black at 85% outside a 1 line of <see cref="Line"/>, the corners rounded
    /// by their own pixels, as the main pack's window draws it around <paramref name="r"/> (its outer edge).
    /// </summary>
    public static void DrawThinBorder(CanvasItem c, Rect2 r)
    {
        float x = r.Position.X, y = r.Position.Y, w = r.Size.X, h = r.Size.Y, rx = x + w - 1, by = y + h - 1;
        void Px(float px, float py, float pw, float ph, Color colour) => c.DrawRect(new Rect2(px, py, pw, ph), colour);
        Px(x + 2, y, w - 4, 1, Edge);
        Px(x + 2, by, w - 4, 1, Edge);
        Px(x, y + 2, 1, h - 4, Edge);
        Px(rx, y + 2, 1, h - 4, Edge);
        Px(x + 2, y + 1, w - 4, 1, Line);
        Px(x + 2, by - 1, w - 4, 1, Line);
        Px(x + 1, y + 2, 1, h - 4, Line);
        Px(rx - 1, y + 2, 1, h - 4, Line);
        var outer = Color.FromHtml("#00000045");
        var side = Color.FromHtml("#000000C7");
        var corner = Color.FromHtml("#907854C9");
        foreach (var (cx, cy, dx, dy) in new[] { (x, y, 1f, 1f), (rx, y, -1f, 1f), (x, by, 1f, -1f), (rx, by, -1f, -1f) })
        {
            Px(cx, cy, 1, 1, outer);
            Px(cx + dx, cy, 1, 1, side);
            Px(cx, cy + dy, 1, 1, side);
            Px(cx + dx, cy + dy, 1, 1, Edge);
            Px(cx + dx, cy + dy, 1, 1, corner);
        }
    }

    /// <summary>The main pack's window's ground: the umber, tile_stone and tile_grain at the window's opacity, then black at 56%.</summary>
    public static void DrawPackGround(CanvasItem c, Rect2 inside, float opacity = 0.75f)
    {
        c.DrawRect(inside, Ground with { A = opacity });
        Tile(c, inside, "tile_stone", opacity);
        Tile(c, inside, "tile_grain", opacity);
        c.DrawRect(inside, Color.FromHtml("#0000008F"));
    }

    /// <summary>The line across the main pack's window under its packs row: the thin line's colour, then black at 85%.</summary>
    public static void DrawRule(CanvasItem c, float x, float y, float width)
    {
        c.DrawRect(new Rect2(x, y, width, 1), Line);
        c.DrawRect(new Rect2(x, y + 1, width, 1), Edge);
    }

    // ------------------------------------------------------------------ the framed window (loot, vendor)

    /// <summary>
    /// The framed window's back, under its contents: shadow_panel, the umber with tile_stone and
    /// tile_grain over the inside (4 in), and over the body (the inside below <paramref name="head"/>)
    /// tile_cloud, black at 45% and the fade: dark at the top, clear through the middle, black at the foot.
    /// A head (the vendor's tab row) is shaded from black to the fade's first colour.
    /// </summary>
    public static void DrawFramedBack(CanvasItem c, Vector2 size, float head = 0)
    {
        var box = new Rect2(Vector2.Zero, size);
        AcuiArt.Nine("shadow_panel", 0).Draw(c.GetCanvasItem(), box);
        var inside = box.Grow(-4);
        c.DrawRect(inside, Ground);
        Tile(c, inside, "tile_stone", 1);
        Tile(c, inside, "tile_grain", 1);
        var body = new Rect2(inside.Position.X, inside.Position.Y + head, inside.Size.X, inside.Size.Y - head);
        Tile(c, body, "tile_cloud", 1);
        c.DrawRect(body, Color.FromHtml("#00000073"));
        var top = Color.FromHtml(head > 0 ? "#000000F1" : "#000000");
        // The fade's stops (loot, vendor and the backpack page): the first two are held to 58 and 170 down.
        float h = Math.Max(1, body.Size.Y);
        VerticalFade(c, body, new[]
        {
            (0f, top), (Math.Min(0.116f, 58 / h), Color.FromHtml("#000000C7")), (Math.Min(0.34f, 170 / h), Clear),
            (0.34f, Clear), (0.74f, Color.FromHtml("#000000E0")), (0.96f, Colors.Black), (1f, Colors.Black),
        });
        if (head > 0) VerticalFade(c, new Rect2(inside.Position, inside.Size.X, head), new[] { (0f, Colors.Black), (1f, top) });
    }

    /// <summary>The framed window's edge, drawn over its contents: frame_thin, its 8 of padding outside the box.</summary>
    public static void DrawFrame(CanvasItem c, Vector2 size) =>
        AcuiArt.Nine("frame_thin", 0).Draw(c.GetCanvasItem(), new Rect2(Vector2.Zero, size));

    /// <summary>
    /// The backpack page's box for the character model, round <paramref name="inner"/>: 2 of black at 85%
    /// with the thin line 1 outside the box, black inside with a faint grey glow high in the middle.
    /// </summary>
    public static void DrawModelBox(CanvasItem c, Rect2 inner)
    {
        var edge = inner.Grow(2);
        c.DrawRect(new Rect2(edge.Position, edge.Size.X, 2), Edge);
        c.DrawRect(new Rect2(edge.Position.X, inner.End.Y, edge.Size.X, 2), Edge);
        c.DrawRect(new Rect2(edge.Position.X, inner.Position.Y, 2, inner.Size.Y), Edge);
        c.DrawRect(new Rect2(inner.End.X, inner.Position.Y, 2, inner.Size.Y), Edge);
        var line = inner.Grow(1);
        c.DrawRect(new Rect2(line.Position, line.Size.X, 1), Line);
        c.DrawRect(new Rect2(line.Position.X, inner.End.Y, line.Size.X, 1), Line);
        c.DrawRect(new Rect2(line.Position.X, inner.Position.Y, 1, inner.Size.Y), Line);
        c.DrawRect(new Rect2(inner.End.X, inner.Position.Y, 1, inner.Size.Y), Line);
        c.DrawRect(inner, Colors.Black);
    }

    /// <summary>The model box's glow, drawn over the model: grey high in the middle, the sides fading to black.</summary>
    public static void DrawModelGlow(CanvasItem c, Rect2 inner)
    {
        var grey = Color.FromHtml("#1F1F22");
        VerticalFade(c, inner, new[] { (0f, grey with { A = 0 }), (98f / 245, grey), (232.75f / 245, grey with { A = 0 }), (1f, grey with { A = 0 }) });
        float mid = inner.Position.X + inner.Size.X / 2;
        var clear = new Color(0, 0, 0, 0);
        c.DrawPolygon(new[] { inner.Position, new Vector2(mid, inner.Position.Y), new Vector2(mid, inner.End.Y), new Vector2(inner.Position.X, inner.End.Y) },
            new[] { Colors.Black, clear, clear, Colors.Black });
        c.DrawPolygon(new[] { new Vector2(mid, inner.Position.Y), new Vector2(inner.End.X, inner.Position.Y), inner.End, new Vector2(mid, inner.End.Y) },
            new[] { clear, Colors.Black, Colors.Black, clear });
    }

    /// <summary>A box of list_box (the loot and vendor slot boxes); <paramref name="box"/> is the piece's own box.</summary>
    public static void DrawListBox(CanvasItem c, Rect2 box) => AcuiArt.Nine("list_box", 0).Draw(c.GetCanvasItem(), box);

    private static void VerticalFade(CanvasItem c, Rect2 r, (float At, Color Colour)[] stops)
    {
        for (int i = 0; i + 1 < stops.Length; i++)
        {
            float y0 = r.Position.Y + stops[i].At * r.Size.Y, y1 = r.Position.Y + stops[i + 1].At * r.Size.Y;
            if (y1 - y0 < 0.01f) continue;
            var a = stops[i].Colour;
            var b = stops[i + 1].Colour;
            c.DrawPolygon(
                new[] { new Vector2(r.Position.X, y0), new Vector2(r.End.X, y0), new Vector2(r.End.X, y1), new Vector2(r.Position.X, y1) },
                new[] { a, a, b, b });
        }
    }

    /// <summary>Repeats a tile 1:1 from the area's top left, the last row and column cut to fit.</summary>
    public static void Tile(CanvasItem c, Rect2 area, string piece, float alpha)
    {
        if (AcuiArt.Get(piece) is not { } texture) return;
        var size = texture.GetSize();
        var modulate = new Color(1, 1, 1, alpha);
        for (float y = area.Position.Y; y < area.End.Y; y += size.Y)
            for (float x = area.Position.X; x < area.End.X; x += size.X)
            {
                var part = new Vector2(Math.Min(size.X, area.End.X - x), Math.Min(size.Y, area.End.Y - y));
                c.DrawTextureRectRegion(texture, new Rect2(x, y, part.X, part.Y), new Rect2(Vector2.Zero, part), modulate);
            }
    }

    // ------------------------------------------------------------------ slot contents

    /// <summary>
    /// A stack count as AC++ draws it on a slot: Quattrocento Bold 12 in <see cref="Ink"/> over the
    /// same in black 1 lower, its right end 4 in from the slot's right, its line centred 6.5 above the slot's foot.
    /// </summary>
    public static void DrawCount(CanvasItem c, Rect2 slot, string text, Color? colour = null)
    {
        if (text.Length == 0) return;
        const int size = 12;
        var font = Bold;
        float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        float centre = slot.End.Y - 6.5f;
        float baseline = Mathf.Round(centre - (font.GetAscent(size) + font.GetDescent(size)) / 2 + font.GetAscent(size));
        var at = new Vector2(Mathf.Round(slot.End.X - 4 - width), baseline);
        c.DrawString(font, at + new Vector2(0, 1), text, HorizontalAlignment.Left, -1, size, Colors.Black);
        c.DrawString(font, at, text, HorizontalAlignment.Left, -1, size, colour ?? Ink);
    }

    private static readonly Dictionary<(ulong, int), ImageTexture?> Sized = new();

    /// <summary>
    /// An item icon filling the inside of the slot's 2 px border (36 of a 40 slot), as AC++ draws it:
    /// resampled once to that size. Slots too small or large enough for whole-number scaling use the HUD's way.
    /// </summary>
    public static void DrawIcon(CanvasItem c, Texture2D icon, Rect2 slot, Color? modulate = null)
    {
        var size = icon.GetSize();
        int room = (int)Math.Min(slot.Size.X, slot.Size.Y) - 4;
        if (size.X <= 0 || size.Y <= 0 || size.X != size.Y || room <= size.X || room >= 2 * size.X)
        {
            Hud.HudArt.DrawIcon(c, icon, slot, modulate);
            return;
        }
        var key = (icon.GetInstanceId(), room);
        if (!Sized.TryGetValue(key, out var texture))
        {
            texture = null;
            if (icon.GetImage() is { } image)
            {
                image = (Image)image.Duplicate();
                if (image.IsCompressed()) image.Decompress();
                if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
                texture = ImageTexture.CreateFromImage(Premultiplied(image, room));
            }
            if (Sized.Count > 1024) Sized.Clear();
            Sized[key] = texture;
        }
        var at = (slot.Position + (slot.Size - new Vector2(room, room)) / 2).Floor();
        if (texture is not null) c.DrawTexture(texture, at, modulate ?? Colors.White);
        else c.DrawTextureRect(icon, new Rect2(at, new Vector2(room, room)), false, modulate ?? Colors.White);
    }

    /// <summary>A Lanczos resize on premultiplied colour, so clear pixels don't darken the edges they border.</summary>
    private static Image Premultiplied(Image source, int to)
    {
        byte[] data = source.GetData();
        for (int i = 0; i < data.Length; i += 4)
        {
            int a = data[i + 3];
            data[i] = (byte)(data[i] * a / 255);
            data[i + 1] = (byte)(data[i + 1] * a / 255);
            data[i + 2] = (byte)(data[i + 2] * a / 255);
        }
        var image = Image.CreateFromData(source.GetWidth(), source.GetHeight(), false, Image.Format.Rgba8, data);
        image.Resize(to, to, Image.Interpolation.Lanczos);
        data = image.GetData();
        for (int i = 0; i < data.Length; i += 4)
        {
            int a = data[i + 3];
            if (a == 0) { data[i] = data[i + 1] = data[i + 2] = 0; continue; }
            data[i] = (byte)Math.Min(255, data[i] * 255 / a);
            data[i + 1] = (byte)Math.Min(255, data[i + 1] * 255 / a);
            data[i + 2] = (byte)Math.Min(255, data[i + 2] * 255 / a);
        }
        return Image.CreateFromData(to, to, false, Image.Format.Rgba8, data);
    }

    // ------------------------------------------------------------------ controls

    /// <summary>Dresses a horizontal scrollbar in the chain kind (hscroll_chain_*): 14 high, caps at each end.</summary>
    public static void ChainScrollBar(HScrollBar bar)
    {
        var track = new StyleBoxTexture { Texture = AcuiArt.Get("hscroll_chain_track_tile"), AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Tile };
        track.ContentMarginTop = track.ContentMarginBottom = 0;
        bar.AddThemeStyleboxOverride("scroll", track);
        bar.AddThemeStyleboxOverride("scroll_focus", track);
        bar.AddThemeStyleboxOverride("grabber", AcuiArt.Nine("hscroll_chain_thumb_ready", 6, 0, 6, 0));
        bar.AddThemeStyleboxOverride("grabber_highlight", AcuiArt.Nine("hscroll_chain_thumb_hover", 6, 0, 6, 0));
        bar.AddThemeStyleboxOverride("grabber_pressed", AcuiArt.Nine("hscroll_chain_thumb_held", 6, 0, 6, 0));
        foreach (var (icon, piece) in new[]
        {
            ("decrement", "hscroll_chain_cap_left_ready"), ("decrement_highlight", "hscroll_chain_cap_left_hover"), ("decrement_pressed", "hscroll_chain_cap_left_held"),
            ("increment", "hscroll_chain_cap_right_ready"), ("increment_highlight", "hscroll_chain_cap_right_hover"), ("increment_pressed", "hscroll_chain_cap_right_held"),
        })
            if (AcuiArt.Trimmed(piece) is { } texture) bar.AddThemeIconOverride(icon, texture);
        bar.CustomMinimumSize = new Vector2(0, 14);
    }

    /// <summary>A button in the vendor's look: button_red, Quattrocento 15 in <see cref="Ink"/>; drawn disabled while it can do nothing.</summary>
    public static Button RedButton(string text, Vector2 size)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = size, Size = size, ClipText = true };
        b.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_red", 4, 0, 4, 0));
        b.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_red_hover", 4, 0, 4, 0));
        b.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_red_pressed", 4, 1, 4, 0));
        b.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("button_red_pressed", 4, 1, 4, 0));
        b.AddThemeStyleboxOverride("disabled", AcuiArt.Nine("button_red_disabled", 4, 0, 4, 0));
        b.AddThemeFontOverride("font", Regular);
        b.AddThemeFontSizeOverride("font_size", 15);
        foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            b.AddThemeColorOverride(name, Ink);
        // AC++ keeps the text in ink on button_red_disabled: the face says it can't act.
        b.AddThemeColorOverride("font_disabled_color", Ink);
        b.AddThemeConstantOverride("outline_size", 0);
        return b;
    }

    /// <summary>A label in one of the windows' fonts, with a black shadow <paramref name="shadow"/> below when it is above 0.</summary>
    public static Label Text(string text, Font font, int size, Color colour, int shadow = 0)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeConstantOverride("outline_size", 0);
        if (shadow > 0)
        {
            label.AddThemeColorOverride("font_shadow_color", Colors.Black);
            label.AddThemeConstantOverride("shadow_offset_x", 0);
            label.AddThemeConstantOverride("shadow_offset_y", shadow);
            label.AddThemeConstantOverride("shadow_outline_size", 0);
        }
        else label.AddThemeColorOverride("font_shadow_color", Clear);
        return label;
    }
}

/// <summary>
/// A window with no title bar, as AC++'s pack, loot and vendor windows are: its head row moves
/// it (a press on its ground anywhere does), Close at its top right. Subclasses draw the back in
/// <see cref="Control._Draw"/>; <see cref="DrawOver"/> draws over the contents (frame_thin).
/// </summary>
public partial class FramelessWindow : Control
{
    private bool _dragging;
    private readonly Overlay _overlay;

    public FramelessWindow()
    {
        MouseFilter = MouseFilterEnum.Stop;
        _overlay = new Overlay(this);
        AddChild(_overlay);
        CloseButton = AcuiArt.CloseButton();
        CloseButton.Pressed += OnClosePressed;
        AddChild(CloseButton);
        WindowPlaces.Keep(this);
    }

    protected AcuiButton CloseButton { get; }

    /// <summary>Raised when the close button is pressed (after the window hides).</summary>
    public event Action? Closed;

    protected virtual void OnClosePressed()
    {
        Visible = false;
        Closed?.Invoke();
    }

    /// <summary>Sets the window's size and puts Close's 24 box at <paramref name="close"/>.</summary>
    protected void Layout(Vector2 size, Vector2 close)
    {
        CustomMinimumSize = size;
        Size = size;
        CloseButton.Position = close;
        CloseButton.Size = new Vector2(24, 24);
        _overlay.Size = size;
        QueueRedraw();
        _overlay.QueueRedraw();
    }

    /// <summary>Drawn over the window's contents.</summary>
    protected virtual void DrawOver(CanvasItem canvas) { }

    public override void _Notification(int what)
    {
        // Keep the overlay last, over anything added after it.
        if (what == NotificationChildOrderChanged && _overlay.IsInsideTree() && _overlay.GetIndex() != GetChildCount() - 1)
            Callable.From(() => { if (IsInstanceValid(_overlay)) MoveChild(_overlay, -1); }).CallDeferred();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            _dragging = button.Pressed;
            if (button.Pressed) MoveToFront();
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion motion && _dragging && !GameSettings.Current.LockWindows)
        {
            var viewport = GetViewportRect().Size;
            Position = (Position + motion.Relative).Clamp(Vector2.Zero, (viewport - Size).Max(Vector2.Zero));
            WindowPlaces.Dragged(this);
            AcceptEvent();
        }
    }

    private sealed partial class Overlay(FramelessWindow window) : Control
    {
        public override void _Ready() => MouseFilter = MouseFilterEnum.Ignore;
        public override void _Draw() => window.DrawOver(this);
    }
}
