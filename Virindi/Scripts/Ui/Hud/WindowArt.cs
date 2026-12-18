using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The drawing rules of ACUI's recorded window layouts (ACUI-src/layouts, from the AC++ client) for
/// the HUD's own windows: the thin border built pixel by pixel as the client draws it, long bars
/// drawn as their whole picture (never stretched) cut at the window's length with the picture's
/// right end kept, and text lines placed in their boxes as the layout files give them.
/// Main thread only.
/// </summary>
public static partial class WindowArt
{
    // ---- the thin border (standards/04_frames.md; every layout file's first 28 fills)
    public static readonly Color BorderEdge = new("#000000D9");
    public static readonly Color BorderLine = new("#907854");
    private static readonly Color CornerOuter = new("#00000045");
    private static readonly Color CornerEdge = new("#000000C7");
    private static readonly Color CornerLine = new("#907854C9");

    /// <summary>Grounds of the windows that draw their own (standards/04_frames.md, Grounds).</summary>
    public static readonly Color VitalsGround = new("#000000");
    public static readonly Color CombatBarGround = new("#00000099");

    /// <summary>The text colours the layouts use.</summary>
    public static readonly Color Ink = new("#F9F9F3");
    public static readonly Color Muted = new("#BEBAAC");
    public static readonly Color Green = new("#79D279");

    /// <summary>The border is 2 wide: the dark edge outside, the line inside it.</summary>
    public const int Border = 2;

    /// <summary>Draws the thin border on the outer edge of <paramref name="rect"/> (its 2 px are inside the rect).</summary>
    public static void DrawThinBorder(CanvasItem canvas, Rect2 rect) => PaintBorder(canvas.GetCanvasItem(), rect);

    /// <summary>The thin border with a plain ground inside it, as the vitals, combat bar and jump meter are drawn.</summary>
    public static void DrawWindow(CanvasItem canvas, Rect2 rect, Color ground)
    {
        var rid = canvas.GetCanvasItem();
        PaintBorder(rid, rect);
        rect = Snap(rect);
        RenderingServer.CanvasItemAddRect(rid, rect.Grow(-Border), ground);
    }

    private static Rect2 Snap(Rect2 rect) => new(rect.Position.Round(), rect.Size.Round());

    private static void PaintBorder(Rid rid, Rect2 rect)
    {
        rect = Snap(rect);
        float x = rect.Position.X, y = rect.Position.Y, w = rect.Size.X, h = rect.Size.Y;
        if (w < 5 || h < 5) return;
        void Fill(float fx, float fy, float fw, float fh, Color c) => RenderingServer.CanvasItemAddRect(rid, new Rect2(x + fx, y + fy, fw, fh), c);
        Fill(2, 0, w - 4, 1, BorderEdge);
        Fill(2, h - 1, w - 4, 1, BorderEdge);
        Fill(0, 2, 1, h - 4, BorderEdge);
        Fill(w - 1, 2, 1, h - 4, BorderEdge);
        Fill(2, 1, w - 4, 1, BorderLine);
        Fill(2, h - 2, w - 4, 1, BorderLine);
        Fill(1, 2, 1, h - 4, BorderLine);
        Fill(w - 2, 2, 1, h - 4, BorderLine);
        // The rounded corners: each one three edge pixels and the line's corner pixel over the dark.
        foreach (var (cx, cy, dx, dy) in new[] { (0f, 0f, 1f, 1f), (w - 1, 0f, -1f, 1f), (0f, h - 1, 1f, -1f), (w - 1, h - 1, -1f, -1f) })
        {
            Fill(cx, cy, 1, 1, CornerOuter);
            Fill(cx + dx, cy, 1, 1, CornerEdge);
            Fill(cx, cy + dy, 1, 1, CornerEdge);
            Fill(cx + dx, cy + dy, 1, 1, BorderEdge);
            Fill(cx + dx, cy + dy, 1, 1, CornerLine);
        }
    }

    /// <summary>A style box that paints the thin border and a plain ground (for frames built from containers).</summary>
    public static StyleBox WindowBox(Color ground, int left, int top, int right, int bottom) =>
        new WindowStyle(ground) { ContentMarginLeft = left, ContentMarginTop = top, ContentMarginRight = right, ContentMarginBottom = bottom };

    private sealed partial class WindowStyle : StyleBox
    {
        private readonly Color _ground;

        public WindowStyle() : this(VitalsGround) { }

        public WindowStyle(Color ground) => _ground = ground;

        public override void _Draw(Rid toCanvasItem, Rect2 rect)
        {
            PaintBorder(toCanvasItem, rect);
            RenderingServer.CanvasItemAddRect(toCanvasItem, Snap(rect).Grow(-Border), _ground);
        }
    }

    // ------------------------------------------------------------------ pieces

    /// <summary>Draws a whole piece at its own size with its picture's top left at <paramref name="at"/> (the layout's <c>rect</c>).</summary>
    public static void DrawPiece(CanvasItem canvas, string name, Vector2 at, Color? modulate = null)
    {
        if (AcuiArt.Get(name) is { } texture) canvas.DrawTexture(texture, at.Round(), modulate ?? Colors.White);
    }

    /// <summary>
    /// Draws a long bar picture as the layouts do: never stretched, its left part up to
    /// <paramref name="width"/> less <paramref name="keepRight"/>, then the picture's own right
    /// <paramref name="keepRight"/> pixels, so the bar ends whole at any length; all of it cut at
    /// <paramref name="shown"/> pixels from the picture's left (a meter's share). A bar longer
    /// than its picture repeats the middle every 30 from 70 in (standards/windows/vitals.md).
    /// </summary>
    public static void DrawLongBar(CanvasItem canvas, string name, Vector2 at, float width, int keepRight, float shown, Color? modulate = null)
    {
        if (AcuiArt.Get(name) is not { } texture) return;
        var colour = modulate ?? Colors.White;
        at = at.Round();
        int w = (int)Math.Round(width), pic = texture.GetWidth(), h = texture.GetHeight();
        int cut = (int)Math.Clamp(Math.Floor(shown), 0, w);
        if (cut <= 0) return;
        int body = w - keepRight;
        // The left part: the picture as it is, its middle repeated past the picture's end.
        int x = 0;
        while (x < Math.Min(body, cut))
        {
            int from = x < pic - keepRight ? x : 70 + (x - 70) % 30;
            int run = x < pic - keepRight ? Math.Min(body, pic - keepRight) - x : Math.Min(30 - (x - 70) % 30, body - x);
            run = Math.Min(run, cut - x);
            if (run <= 0) break;
            canvas.DrawTextureRectRegion(texture, new Rect2(at + new Vector2(x, 0), new Vector2(run, h)), new Rect2(from, 0, run, h), colour);
            x += run;
        }
        if (cut > body)
        {
            int run = cut - body;
            canvas.DrawTextureRectRegion(texture, new Rect2(at + new Vector2(body, 0), new Vector2(run, h)), new Rect2(pic - keepRight, 0, run, h), colour);
        }
    }

    // ------------------------------------------------------------------ text

    /// <summary>The baseline that centres a line of <paramref name="size"/> on <paramref name="box"/>'s height, as the layouts place text.</summary>
    public static float Baseline(Font font, int size, Rect2 box)
    {
        float ascent = font.GetAscent(size), descent = font.GetDescent(size);
        return Mathf.Round(box.Position.Y + (box.Size.Y - (ascent + descent)) / 2f + ascent);
    }

    /// <summary>
    /// Draws a line of text in a box (left, centred or right), with an optional shadow drawn
    /// first at an offset and an optional dark edge of <paramref name="edge"/> pixels.
    /// </summary>
    public static void DrawText(CanvasItem canvas, Font font, int size, string text, Rect2 box, HorizontalAlignment align, Color colour,
        Color? shadow = null, Vector2 shadowOffset = default, int edge = 0, Color? edgeColour = null)
    {
        float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        float x = align switch
        {
            HorizontalAlignment.Center => box.Position.X + (box.Size.X - width) / 2f,
            HorizontalAlignment.Right => box.End.X - width,
            _ => box.Position.X,
        };
        var at = new Vector2(Mathf.Round(x), Baseline(font, size, box));
        if (shadow is { } s) canvas.DrawString(font, at + shadowOffset, text, HorizontalAlignment.Left, -1, size, s);
        if (edge > 0) canvas.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, size, edge * 2, edgeColour ?? Colors.Black);
        canvas.DrawString(font, at, text, HorizontalAlignment.Left, -1, size, colour);
    }

    /// <summary>The width of a line of text.</summary>
    public static float Width(Font font, int size, string text) => font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
}
