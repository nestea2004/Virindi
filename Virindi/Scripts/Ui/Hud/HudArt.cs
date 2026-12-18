using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// Drawing helpers that dress the WoW-style HUD (slots, meters, bar panels) in the ACUI art
/// (<see cref="AcuiArt"/>, by gvbz, MIT). Following the ACUI guide, a "whole" piece is resampled
/// once to the size it is shown at (premultiplied Lanczos) and then drawn 1:1, so it stays sharp
/// next to pixel-art icons drawn with nearest filtering; a meter is cut in three (fixed ends, a
/// stretched middle) at the bar's own height, and its fill is the "full" picture clipped to the
/// filled share over the "empty" one. Everything is cached by piece and size. Main thread only.
/// </summary>
public static partial class HudArt
{
    // ---- ACUI colour tokens (assets/tokens.json)
    public static readonly Color Ink = new("#F9F9F3");
    public static readonly Color InkMuted = new("#A8A49A");
    public static readonly Color Gold = new("#F6EAB3");
    public static readonly Color Focus = new("#6DD1FF");
    public static readonly Color ThinLine = new("#907854");
    public static readonly Color ThinEdge = new(0, 0, 0, 0.85f);
    public static readonly Color Ground = new("#19140E");
    /// <summary>The light top and dark bottom of the meters' and frames' bevelled edge.</summary>
    public static readonly Color BevelGold = Color.Color8(186, 156, 93);
    public static readonly Color BevelBronze = Color.Color8(97, 54, 16);

    private static readonly Dictionary<string, Image?> Sources = new();
    private static readonly Dictionary<(string, int, int), ImageTexture?> Resized = new();
    private static readonly Dictionary<(MeterSpec, int, int), Meter?> Meters = new();

    /// <summary>The piece's pixels (RGBA8), or null if it is missing. Cached; do not modify.</summary>
    private static Image? Source(string name)
    {
        if (Sources.TryGetValue(name, out var cached)) return cached;
        Image? image = null;
        if (AcuiArt.Get(name) is { } texture && texture.GetImage() is { } read)
        {
            image = (Image)read.Duplicate();
            if (image.IsCompressed()) image.Decompress();
            if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        }
        Sources[name] = image;
        return image;
    }

    /// <summary>A whole piece resampled once to exactly <paramref name="w"/> by <paramref name="h"/>; null if missing.</summary>
    public static Texture2D? Resampled(string name, int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        var key = (name, w, h);
        if (Resized.TryGetValue(key, out var cached)) return cached;
        ImageTexture? texture = null;
        if (Source(name) is { } source)
        {
            var image = source.GetWidth() == w && source.GetHeight() == h ? source : Resize(source, w, h);
            texture = ImageTexture.CreateFromImage(image);
        }
        Resized[key] = texture;
        return texture;
    }

    /// <summary>
    /// Draws a whole piece over <paramref name="box"/> grown by its padding (<paramref name="pad"/>
    /// design pixels at the art's own size, scaled with the box), resampled to fit and drawn 1:1.
    /// </summary>
    public static void DrawWhole(CanvasItem canvas, string name, Rect2 box, int pad, Color? modulate = null)
    {
        if (Source(name) is not { } source) return;
        var outer = Outer(source, box, pad);
        if (Resampled(name, (int)outer.Size.X, (int)outer.Size.Y) is { } texture)
            canvas.DrawTextureRect(texture, outer, false, modulate ?? Colors.White);
    }

    /// <summary>The picture's rectangle for a piece drawn over <paramref name="box"/>: the box grown by the scaled padding, in whole pixels.</summary>
    private static Rect2 Outer(Image source, Rect2 box, int pad)
    {
        float kx = box.Size.X / Math.Max(1, source.GetWidth() - 2 * pad);
        float ky = box.Size.Y / Math.Max(1, source.GetHeight() - 2 * pad);
        int px = (int)Math.Round(pad * kx, MidpointRounding.ToEven), py = (int)Math.Round(pad * ky, MidpointRounding.ToEven);
        var position = box.Position.Round();
        var size = box.Size.Round();
        return new Rect2(position - new Vector2(px, py), size + new Vector2(px * 2, py * 2));
    }

    // ------------------------------------------------------------------ slots

    /// <summary>What kind of slot piece: <c>slot_empty</c>, <c>slot_filled</c> or <c>slot_equip</c>.</summary>
    public enum SlotKind { Empty, Filled, Equip }

    /// <summary>The slot's look, in ACUI's order of precedence: drop wins over selected, which wins over held, hover and ready.</summary>
    public enum SlotLook { Ready, Hover, Held, Selected, Drop }

    /// <summary>The ACUI piece for a slot ("slot_filled_hover", "slot_drop").</summary>
    public static string SlotPiece(SlotKind kind, SlotLook look) => look switch
    {
        SlotLook.Drop => "slot_drop",
        SlotLook.Selected => "slot_selected",
        _ => (kind switch { SlotKind.Filled => "slot_filled", SlotKind.Equip => "slot_equip", _ => "slot_empty" })
             + (look switch { SlotLook.Hover => "_hover", SlotLook.Held => "_held", _ => "_ready" }),
    };

    /// <summary>Picks the look from a slot's state.</summary>
    public static SlotLook LookOf(bool drop, bool selected, bool hover, bool held) =>
        drop ? SlotLook.Drop : selected ? SlotLook.Selected : hover && held ? SlotLook.Held : hover ? SlotLook.Hover : SlotLook.Ready;

    /// <summary>
    /// Draws a slot piece for a slot of <paramref name="box"/>'s size: the 68 px picture of a 40 px
    /// slot (14 of clear padding), scaled with the slot and centred on it.
    /// </summary>
    public static void DrawSlot(CanvasItem canvas, Rect2 box, SlotKind kind, SlotLook look, Color? modulate = null) =>
        DrawWhole(canvas, SlotPiece(kind, look), box, 14, modulate);

    /// <summary>The inside of a slot's 2 px border (36 of a 40 slot), scaled with the slot.</summary>
    public static Rect2 SlotInside(Rect2 box)
    {
        float border = Mathf.Round(2f * box.Size.X / 40f);
        return box.Grow(-Math.Max(1, border));
    }

    private static readonly Dictionary<(ulong, int, int), ImageTexture?> Icons = new();

    /// <summary>
    /// Draws a pixel-art icon centred in a slot: at a whole multiple of its size when it fits inside
    /// the slot's border (sharp with nearest filtering), else resampled once to fit and drawn 1:1,
    /// so a 32 px icon in a 30 px slot is smoothly smaller rather than unevenly cut.
    /// </summary>
    public static void DrawIcon(CanvasItem canvas, Texture2D icon, Rect2 slot, Color? modulate = null)
    {
        var size = icon.GetSize();
        if (size.X <= 0 || size.Y <= 0) return;
        float room = Math.Min(slot.Size.X, slot.Size.Y) - 4;
        var colour = modulate ?? Colors.White;
        if (room >= size.X && room >= size.Y)
        {
            float scale = Mathf.Floor(Math.Min(room / size.X, room / size.Y));
            var drawn = size * scale;
            canvas.DrawTextureRect(icon, new Rect2((slot.Position + (slot.Size - drawn) / 2).Floor(), drawn), false, colour);
            return;
        }
        float k = room / Math.Max(size.X, size.Y);
        int w = Math.Max(1, (int)Math.Round(size.X * k)), h = Math.Max(1, (int)Math.Round(size.Y * k));
        var key = (icon.GetInstanceId(), w, h);
        if (!Icons.TryGetValue(key, out var small))
        {
            small = null;
            if (icon.GetImage() is { } image)
            {
                image = (Image)image.Duplicate();
                if (image.IsCompressed()) image.Decompress();
                if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
                small = ImageTexture.CreateFromImage(Resize(image, w, h));
            }
            if (Icons.Count > 1024) Icons.Clear();
            Icons[key] = small;
        }
        var at = (slot.Position + (slot.Size - new Vector2(w, h)) / 2).Floor();
        if (small is not null) canvas.DrawTexture(small, at, colour);
        else canvas.DrawTextureRect(icon, new Rect2(at, new Vector2(w, h)), false, colour);
    }

    /// <summary>A small caption drawn at the top left of a box, for the bars' titles ("Bags", "Quick bar").</summary>
    public static void DrawTitle(CanvasItem canvas, string text, Vector2 at, Color colour, int size = 11)
    {
        var font = canvas is Control control ? control.GetThemeDefaultFont() : ThemeDB.FallbackFont;
        float ascent = font.GetAscent(size);
        DrawOutlined(canvas, font, at + new Vector2(0, ascent), text, size, colour, 3);
    }

    /// <summary>
    /// A small arrow button on the ACUI page arrows (<c>page_arrow_up</c>, <c>_down</c>, <c>_left</c>,
    /// <c>_right</c>, with their hover looks; dimmed while disabled), centred in a box of <paramref name="box"/>.
    /// </summary>
    public static TextureButton ArrowButton(string direction, Vector2 box)
    {
        string name = "page_arrow_" + direction;
        var button = new TextureButton
        {
            TextureNormal = AcuiArt.Get(name),
            TextureHover = AcuiArt.Get(name + "_hover"),
            TexturePressed = AcuiArt.Get(name + "_hover"),
            TextureDisabled = Dimmed(name),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            IgnoreTextureSize = true,
            CustomMinimumSize = box,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        return button;
    }

    private static readonly Dictionary<string, ImageTexture?> DimmedCache = new();

    /// <summary>A piece at a third of its opacity and greyed (a disabled look).</summary>
    public static Texture2D? Dimmed(string name)
    {
        if (DimmedCache.TryGetValue(name, out var cached)) return cached;
        ImageTexture? texture = null;
        if (Source(name) is { } source)
        {
            byte[] data = source.GetData();
            for (int i = 0; i < data.Length; i += 4)
            {
                int grey = (data[i] + data[i + 1] + data[i + 2]) / 3;
                data[i] = data[i + 1] = data[i + 2] = (byte)grey;
                data[i + 3] = (byte)(data[i + 3] * 0.35f);
            }
            texture = ImageTexture.CreateFromImage(Image.CreateFromData(source.GetWidth(), source.GetHeight(), false, Image.Format.Rgba8, data));
        }
        DimmedCache[name] = texture;
        return texture;
    }

    // ------------------------------------------------------------------ meters

    /// <summary>
    /// A meter made of an empty and a full picture of the same size. <paramref name="Cap"/> source
    /// pixels at each end stay unstretched; the middle is stretched from
    /// [<paramref name="MidFrom"/>, <paramref name="MidTo"/>) (default: everything between the caps;
    /// a narrow plain strip keeps segment marks from smearing). <paramref name="Tint"/> recolours the fill.
    /// </summary>
    public sealed record MeterSpec(string Empty, string Full, int Pad, int Cap, int MidFrom = -1, int MidTo = -1, Color? Tint = null)
    {
        public MeterSpec WithTint(Color? tint) => this with { Tint = tint };
    }

    public static readonly MeterSpec HealthMeter = new("meter_vital_sm_health_empty", "meter_vital_sm_health_full", 4, 16);
    public static readonly MeterSpec StaminaMeter = new("meter_vital_sm_stamina_empty", "meter_vital_sm_stamina_full", 4, 16);
    public static readonly MeterSpec ManaMeter = new("meter_vital_sm_mana_empty", "meter_vital_sm_mana_full", 4, 16);
    /// <summary>The gold-edged meter with a fill of any colour (the mana fill, recoloured).</summary>
    public static MeterSpec ColourMeter(Color colour) => ManaMeter.WithTint(colour);
    public static readonly MeterSpec XpMeter = new("meter_xp_empty", "meter_xp_full", 4, 10, 12, 30);
    public static readonly MeterSpec PowerMeter = new("power_bar_empty", "power_bar_full", 4, 12);
    public static readonly MeterSpec JumpMeter = new("power_bar_empty", "jump_bar_full", 4, 12);
    /// <summary>The target window's slim health meter (no padding, 11 high).</summary>
    public static readonly MeterSpec ToolbarHealth = new("toolbar_meter_health_empty", "toolbar_meter_health_full", 0, 8);

    /// <summary>The meter for a vital colour: health, stamina and mana get their own fills, anything else a recoloured one.</summary>
    public static MeterSpec MeterFor(Color colour)
    {
        if (colour.IsEqualApprox(Palette.Health)) return HealthMeter;
        if (colour.IsEqualApprox(Palette.Stamina)) return StaminaMeter;
        if (colour.IsEqualApprox(Palette.Mana)) return ManaMeter;
        return ColourMeter(colour);
    }

    private sealed class Meter
    {
        public required ImageTexture Empty, Full;
        public required Vector2I Pad;
        /// <summary>Where the fill is, in the picture's pixels.</summary>
        public required Rect2I Fill;
    }

    /// <summary>
    /// Draws a meter over <paramref name="box"/> (its padding hangs outside) filled to
    /// <paramref name="fraction"/> from the left; <paramref name="fillModulate"/> tints the fill only.
    /// Returns the filled area in the canvas's coordinates (empty when nothing is filled).
    /// </summary>
    public static Rect2 DrawMeter(CanvasItem canvas, Rect2 box, MeterSpec spec, float fraction, Color? fillModulate = null)
    {
        int w = (int)Math.Round(box.Size.X), h = (int)Math.Round(box.Size.Y);
        if (w < 2 || h < 2 || GetMeter(spec, w, h) is not { } meter) return default;
        var origin = box.Position.Round() - (Vector2)meter.Pad;
        canvas.DrawTexture(meter.Empty, origin);
        fraction = Math.Clamp(fraction, 0f, 1f);
        if (fraction <= 0) return default;
        int width = Math.Max(1, (int)Math.Round(meter.Fill.Size.X * fraction));
        var source = new Rect2(meter.Fill.Position, new Vector2(width, meter.Fill.Size.Y));
        var dest = new Rect2(origin + source.Position, source.Size);
        canvas.DrawTextureRectRegion(meter.Full, dest, source, fillModulate ?? Colors.White);
        return dest;
    }

    /// <summary>The inside of a meter's frame (where its fill runs) for a meter drawn over <paramref name="box"/>.</summary>
    public static Rect2 MeterInside(Rect2 box, MeterSpec spec)
    {
        int w = (int)Math.Round(box.Size.X), h = (int)Math.Round(box.Size.Y);
        if (w < 2 || h < 2 || GetMeter(spec, w, h) is not { } meter) return box;
        return new Rect2(box.Position.Round() - (Vector2)meter.Pad + meter.Fill.Position, meter.Fill.Size);
    }

    private static Meter? GetMeter(MeterSpec spec, int w, int h)
    {
        var key = (spec, w, h);
        if (Meters.TryGetValue(key, out var cached)) return cached;
        Meter? meter = null;
        if (Source(spec.Empty) is { } empty && Source(spec.Full) is { } full
            && empty.GetWidth() == full.GetWidth() && empty.GetHeight() == full.GetHeight())
        {
            var fillRect = DiffBounds(empty, full);
            if (spec.Tint is { } tint) full = Retint(empty, full, fillRect, tint);
            int sw = empty.GetWidth(), sh = empty.GetHeight();
            float k = h / (float)Math.Max(1, sh - 2 * spec.Pad);
            int pad = (int)Math.Round(spec.Pad * k, MidpointRounding.ToEven);
            int outW = w + 2 * pad, outH = h + 2 * pad;
            int cap = Math.Min(spec.Cap, sw / 2);
            int capOut = Math.Min((int)Math.Round(cap * k), outW / 2);
            int midFrom = spec.MidFrom >= 0 ? spec.MidFrom : cap, midTo = spec.MidTo >= 0 ? spec.MidTo : sw - cap;
            var emptyOut = ThreeSlice(empty, outW, outH, cap, capOut, midFrom, midTo);
            var fullOut = ThreeSlice(full, outW, outH, cap, capOut, midFrom, midTo);

            // The fill's place in the new picture: the source's fill mapped through the same cut.
            float ky = outH / (float)sh, kc = capOut / (float)Math.Max(1, cap);
            float MapX(float x) => x <= cap ? x * kc
                : x >= sw - cap ? outW - (sw - x) * kc
                : capOut + (x - cap) / Math.Max(1, sw - 2 * cap) * (outW - 2 * capOut);
            int left = (int)Math.Floor(MapX(fillRect.Position.X)), right = (int)Math.Ceiling(MapX(fillRect.End.X));
            int top = (int)Math.Floor(fillRect.Position.Y * ky), bottom = (int)Math.Ceiling(fillRect.End.Y * ky);
            meter = new Meter
            {
                Empty = ImageTexture.CreateFromImage(emptyOut),
                Full = ImageTexture.CreateFromImage(fullOut),
                Pad = new Vector2I(pad, pad),
                Fill = new Rect2I(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top)),
            };
        }
        if (Meters.Count > 512) Meters.Clear(); // sizes change only on layout; keep the cache small
        Meters[key] = meter;
        return meter;
    }

    /// <summary>The bounds of the pixels that differ between two pictures of one size (a meter's fill).</summary>
    private static Rect2I DiffBounds(Image a, Image b)
    {
        int w = a.GetWidth(), h = a.GetHeight();
        byte[] da = a.GetData(), db = b.GetData();
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (Math.Abs(da[i] - db[i]) + Math.Abs(da[i + 1] - db[i + 1]) + Math.Abs(da[i + 2] - db[i + 2]) + Math.Abs(da[i + 3] - db[i + 3]) < 6) continue;
                x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
            }
        return x1 < 0 ? new Rect2I(0, 0, w, h) : new Rect2I(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>A copy of <paramref name="full"/> whose fill (the pixels unlike <paramref name="empty"/>) is recoloured, keeping its shading and highlights.</summary>
    private static Image Retint(Image empty, Image full, Rect2I area, Color tint)
    {
        int w = full.GetWidth(), h = full.GetHeight();
        byte[] de = empty.GetData(), df = full.GetData();
        var outData = (byte[])df.Clone();
        float max = 1;
        for (int y = area.Position.Y; y < area.End.Y; y++)
            for (int x = area.Position.X; x < area.End.X; x++)
            {
                int i = (y * w + x) * 4;
                max = Math.Max(max, Math.Max(df[i], Math.Max(df[i + 1], df[i + 2])));
            }
        for (int y = area.Position.Y; y < area.End.Y; y++)
            for (int x = area.Position.X; x < area.End.X; x++)
            {
                int i = (y * w + x) * 4;
                if (de[i] == df[i] && de[i + 1] == df[i + 1] && de[i + 2] == df[i + 2]) continue;
                // Brightness of the original fill, with its white glints kept white.
                float v = Math.Max(df[i], Math.Max(df[i + 1], df[i + 2])) / max;
                float spread = (Math.Max(df[i], Math.Max(df[i + 1], df[i + 2])) - Math.Min(df[i], Math.Min(df[i + 1], df[i + 2]))) / 255f;
                float white = Math.Clamp(1f - spread * 2.2f, 0f, 1f) * v; // unsaturated: a glint
                var c = tint * (0.25f + 0.95f * v);
                c = c.Lerp(Colors.White, white * 0.85f);
                outData[i] = (byte)Math.Clamp(c.R * 255f, 0, 255);
                outData[i + 1] = (byte)Math.Clamp(c.G * 255f, 0, 255);
                outData[i + 2] = (byte)Math.Clamp(c.B * 255f, 0, 255);
            }
        return Image.CreateFromData(w, h, false, Image.Format.Rgba8, outData);
    }

    /// <summary>Cuts a picture into fixed ends and a stretched middle at a new size (ends scaled with the height).</summary>
    private static Image ThreeSlice(Image source, int outW, int outH, int cap, int capOut, int midFrom, int midTo)
    {
        int sw = source.GetWidth(), sh = source.GetHeight();
        var result = Image.CreateEmpty(outW, outH, false, Image.Format.Rgba8);
        int midOut = outW - 2 * capOut;
        if (capOut > 0 && cap > 0)
        {
            var left = Resize(source.GetRegion(new Rect2I(0, 0, cap, sh)), capOut, outH);
            var right = Resize(source.GetRegion(new Rect2I(sw - cap, 0, cap, sh)), capOut, outH);
            result.BlitRect(left, new Rect2I(0, 0, capOut, outH), Vector2I.Zero);
            result.BlitRect(right, new Rect2I(0, 0, capOut, outH), new Vector2I(outW - capOut, 0));
        }
        if (midOut > 0)
        {
            midFrom = Math.Clamp(midFrom, 0, sw - 1);
            midTo = Math.Clamp(midTo, midFrom + 1, sw);
            var middle = Resize(source.GetRegion(new Rect2I(midFrom, 0, midTo - midFrom, sh)), midOut, outH);
            result.BlitRect(middle, new Rect2I(0, 0, midOut, outH), new Vector2I(capOut, 0));
        }
        return result;
    }

    /// <summary>A Lanczos resize done on premultiplied colour, so clear padding doesn't darken the edges it borders.</summary>
    private static Image Resize(Image source, int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        int sw = source.GetWidth(), sh = source.GetHeight();
        if (sw == w && sh == h) return (Image)source.Duplicate();
        byte[] data = source.GetData();
        for (int i = 0; i < data.Length; i += 4)
        {
            int a = data[i + 3];
            data[i] = (byte)(data[i] * a / 255);
            data[i + 1] = (byte)(data[i + 1] * a / 255);
            data[i + 2] = (byte)(data[i + 2] * a / 255);
        }
        var image = Image.CreateFromData(sw, sh, false, Image.Format.Rgba8, data);
        // A strip one pixel across can't be filtered sideways: stretch it plainly.
        var interpolation = sw == 1 || sh == 1 ? Image.Interpolation.Bilinear : Image.Interpolation.Lanczos;
        image.Resize(w, h, interpolation);
        data = image.GetData();
        for (int i = 0; i < data.Length; i += 4)
        {
            int a = data[i + 3];
            if (a == 0) { data[i] = data[i + 1] = data[i + 2] = 0; continue; }
            data[i] = (byte)Math.Min(255, data[i] * 255 / a);
            data[i + 1] = (byte)Math.Min(255, data[i + 1] * 255 / a);
            data[i + 2] = (byte)Math.Min(255, data[i + 2] * 255 / a);
        }
        return Image.CreateFromData(w, h, false, Image.Format.Rgba8, data);
    }

    // ------------------------------------------------------------------ panels and text

    /// <summary>
    /// The ACUI thin-border panel (the Shortcut Menu's, the combat bar's): the stone and grain
    /// ground over a dark umber fill, a 1 px <see cref="ThinLine"/> with a 1 px dark edge outside it.
    /// </summary>
    public static StyleBox ThinPanel(int margin = 6, float opacity = 0.92f, Color? line = null) =>
        new ThinPanelBox(line ?? ThinLine, opacity) { ContentMarginLeft = margin, ContentMarginRight = margin, ContentMarginTop = margin, ContentMarginBottom = margin };

    /// <summary>Draws the thin-border panel directly (for controls that draw themselves).</summary>
    public static void DrawThinPanel(CanvasItem canvas, Rect2 rect, float opacity = 0.92f, Color? line = null) =>
        ThinPanelBox.Paint(canvas.GetCanvasItem(), rect, line ?? ThinLine, opacity);

    /// <summary>
    /// The target window's frame (<c>targetbar_frame</c>): a gold-over-bronze bevelled edge on a black
    /// ground with a soft shadow, nine-sliced, its padding hanging outside the box.
    /// </summary>
    public static StyleBox TargetFrame(int margin = 8)
    {
        if (AcuiArt.Get("targetbar_frame") is not { } texture) return ThinPanel(margin);
        var box = new StyleBoxTexture { Texture = texture };
        box.TextureMarginLeft = box.TextureMarginRight = box.TextureMarginTop = box.TextureMarginBottom = 16;
        box.ExpandMarginLeft = box.ExpandMarginRight = box.ExpandMarginTop = box.ExpandMarginBottom = 10;
        box.ContentMarginLeft = box.ContentMarginRight = box.ContentMarginTop = box.ContentMarginBottom = 6 + margin;
        return box;
    }

    /// <summary>A ring with the meters' bevel: gold along the top, bronze along the bottom, a dark line outside.</summary>
    public static void DrawBevelRing(CanvasItem canvas, Vector2 centre, float radius, float width = 2.5f)
    {
        canvas.DrawArc(centre, radius + width / 2f + 0.5f, 0, Mathf.Tau, 64, new Color(0.04f, 0.02f, 0.01f, 0.95f), 1.2f, antialiased: true);
        const int Steps = 48;
        for (int i = 0; i < Steps; i++)
        {
            float a0 = Mathf.Tau * i / Steps, a1 = Mathf.Tau * (i + 1) / Steps;
            float t = (Mathf.Sin((a0 + a1) / 2f) + 1f) / 2f; // 0 at the top (y up is negative), 1 at the bottom
            canvas.DrawArc(centre, radius, a0, a1 + 0.01f, 4, BevelGold.Lerp(BevelBronze, t), width, antialiased: true);
        }
    }

    /// <summary>Text with a dark outline, for counts and key labels over icons.</summary>
    public static void DrawOutlined(CanvasItem canvas, Font font, Vector2 at, string text, int size, Color colour, int outline = 3)
    {
        canvas.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, size, outline, new Color(0, 0, 0, 0.95f));
        canvas.DrawString(font, at, text, HorizontalAlignment.Left, -1, size, colour);
    }

    /// <summary>The thin-border panel as a style box.</summary>
    private sealed partial class ThinPanelBox : StyleBox
    {
        private readonly Color _line;
        private readonly float _opacity;

        public ThinPanelBox() : this(ThinLine, 0.92f) { }

        public ThinPanelBox(Color line, float opacity)
        {
            _line = line;
            _opacity = opacity;
        }

        public override void _Draw(Rid toCanvasItem, Rect2 rect) => Paint(toCanvasItem, rect, _line, _opacity);

        public static void Paint(Rid canvas, Rect2 rect, Color line, float opacity)
        {
            rect = new Rect2(rect.Position.Round(), rect.Size.Round());
            if (rect.Size.X < 3 || rect.Size.Y < 3) return;
            var inside = rect.Grow(-1);
            RenderingServer.CanvasItemAddRect(canvas, inside, Ground with { A = opacity });
            Tile(canvas, inside, "tile_stone", opacity);
            Tile(canvas, inside, "tile_grain", opacity);
            // 1 px line on the edge, 1 px dark outline outside it; corners softened.
            Strokes(canvas, rect, line);
            var outline = ThinEdge with { A = ThinEdge.A * Math.Min(1f, opacity / 0.92f) };
            Strokes(canvas, rect.Grow(1), outline);
            foreach (var corner in new[] { rect.Position, new Vector2(rect.End.X - 1, rect.Position.Y), new Vector2(rect.Position.X, rect.End.Y - 1), rect.End - Vector2.One })
                RenderingServer.CanvasItemAddRect(canvas, new Rect2(corner, Vector2.One), line.Lerp(outline, 0.6f));
        }

        private static void Strokes(Rid canvas, Rect2 r, Color colour)
        {
            RenderingServer.CanvasItemAddRect(canvas, new Rect2(r.Position.X + 1, r.Position.Y, r.Size.X - 2, 1), colour);
            RenderingServer.CanvasItemAddRect(canvas, new Rect2(r.Position.X + 1, r.End.Y - 1, r.Size.X - 2, 1), colour);
            RenderingServer.CanvasItemAddRect(canvas, new Rect2(r.Position.X, r.Position.Y + 1, 1, r.Size.Y - 2), colour);
            RenderingServer.CanvasItemAddRect(canvas, new Rect2(r.End.X - 1, r.Position.Y + 1, 1, r.Size.Y - 2), colour);
        }

        /// <summary>Repeats a tile 1:1 over the area from its top left, the last row and column cut to fit.</summary>
        private static void Tile(Rid canvas, Rect2 area, string piece, float opacity)
        {
            if (AcuiArt.Get(piece) is not { } texture) return;
            var size = texture.GetSize();
            var rid = texture.GetRid();
            var modulate = new Color(1, 1, 1, opacity);
            for (float y = area.Position.Y; y < area.End.Y; y += size.Y)
                for (float x = area.Position.X; x < area.End.X; x += size.X)
                {
                    var part = new Vector2(Math.Min(size.X, area.End.X - x), Math.Min(size.Y, area.End.Y - y));
                    RenderingServer.CanvasItemAddTextureRectRegion(canvas, new Rect2(x, y, part.X, part.Y), rid, new Rect2(Vector2.Zero, part), modulate);
                }
        }
    }
}
