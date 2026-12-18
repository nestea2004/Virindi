using AcClient.Core.Dat.Textures;

namespace AcClient.Core.World.Inventory;

/// <summary>
/// Builds an item's inventory icon the way the retail client stacks it: underlay (the item's
/// background), then the icon, then the overlay. The dat icons carry a hard white outline meant
/// for a backing; it is turned into a soft dark edge. <see cref="Tile"/> puts the result on a
/// full square backing glowing in the item's effect colour, as the spell bar does for schools. Layers are 0x06 RenderSurfaces, usually 32×32; any that differ in size
/// are scaled to the icon's size. Thread-safe; results are not cached here.
/// </summary>
public static class IconCompositor
{
    /// <summary>The composed icon, or null if the main icon cannot be read.</summary>
    public static RgbaImage? Compose(TextureLibrary textures, ItemDetails item) =>
        Compose(textures, item.IconId, item.IconUnderlayId, item.IconOverlayId, item.UiEffects);

    public static RgbaImage? Compose(TextureLibrary textures, uint iconId, uint underlayId = 0, uint overlayId = 0, UiEffects effects = UiEffects.None)
    {
        var icon = iconId == 0 ? null : textures.GetTexture(iconId);
        if (icon is null) return null;
        int w = icon.Width, h = icon.Height;
        var pixels = new byte[w * h * 4];

        if (underlayId != 0 && textures.GetTexture(underlayId) is { } underlay) Blend(pixels, w, h, underlay);
        Blend(pixels, w, h, SoftenOutline(icon));
        if (overlayId != 0 && textures.GetTexture(overlayId) is { } overlay) Blend(pixels, w, h, overlay);

        return RgbaImage.FromPixels(w, h, pixels);
    }

    /// <summary>The glow colour (r, g, b) of the strongest UI effect, or null for none.</summary>
    public static (byte R, byte G, byte B)? EffectColor(UiEffects effects)
    {
        if (effects.HasFlag(UiEffects.Fire)) return (230, 90, 30);
        if (effects.HasFlag(UiEffects.Frost)) return (120, 200, 255);
        if (effects.HasFlag(UiEffects.Lightning)) return (220, 200, 255);
        if (effects.HasFlag(UiEffects.Acid)) return (120, 220, 60);
        if (effects.HasFlag(UiEffects.Nether)) return (150, 60, 190);
        if (effects.HasFlag(UiEffects.Poisoned)) return (90, 200, 90);
        if (effects.HasFlag(UiEffects.BoostHealth)) return (220, 60, 60);
        if (effects.HasFlag(UiEffects.BoostStamina)) return (230, 200, 60);
        if (effects.HasFlag(UiEffects.BoostMana)) return (70, 110, 240);
        if (effects.HasFlag(UiEffects.Magical)) return (90, 140, 255);
        if ((effects & (UiEffects.Slashing | UiEffects.Piercing | UiEffects.Bludgeoning)) != 0) return (200, 200, 200);
        return null;
    }

    /// <summary>Alpha-blends <paramref name="layer"/> over <paramref name="dst"/>, scaling it by nearest neighbour.</summary>
    private static void Blend(byte[] dst, int w, int h, RgbaImage layer)
    {
        for (int y = 0; y < h; y++)
        {
            int sy = y * layer.Height / h;
            for (int x = 0; x < w; x++)
            {
                int sx = x * layer.Width / w;
                int s = (sy * layer.Width + sx) * 4, d = (y * w + x) * 4;
                Over(dst, d, layer.Pixels[s], layer.Pixels[s + 1], layer.Pixels[s + 2], layer.Pixels[s + 3]);
            }
        }
    }

    /// <summary>
    /// The item's icon as a full square tile of <paramref name="size"/> pixels: a dark backing
    /// with a glow in its effect colour (a neutral warm one for plain items) and a soft bevel,
    /// then the composed icon at 1:1 in the middle. Null when the icon can't be read.
    /// </summary>
    public static RgbaImage? Tile(TextureLibrary textures, ItemDetails item, int size = 34)
    {
        var icon = Compose(textures, item);
        if (icon is null) return null;
        var (tr, tg, tb) = EffectColor(item.UiEffects) ?? ((byte)150, (byte)128, (byte)96);
        var px = new byte[size * size * 4];
        float cx = size / 2f, cy = size * 0.42f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                float d = MathF.Sqrt(dx * dx + dy * dy) / size;
                float glow = Math.Clamp(1f - d * 1.5f, 0f, 1f) * 0.6f;
                // Near-black base lerped toward a darkened effect tint.
                float r = 15 + (tr * 0.8f - 15) * glow, g = 15 + (tg * 0.8f - 15) * glow, b = 20 + (tb * 0.8f - 20) * glow;
                if (x == 0 || y == 0) { r = r * 1.25f + 12; g = g * 1.25f + 12; b = b * 1.25f + 12; }
                else if (x == size - 1 || y == size - 1) { r *= 0.5f; g *= 0.5f; b *= 0.5f; }
                int i = (y * size + x) * 4;
                px[i] = (byte)Math.Clamp(r, 0, 255); px[i + 1] = (byte)Math.Clamp(g, 0, 255); px[i + 2] = (byte)Math.Clamp(b, 0, 255); px[i + 3] = 255;
            }
        int w = Math.Min(icon.Width, size), h = Math.Min(icon.Height, size);
        int ox = (size - w) / 2, oy = (size - h) / 2;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int s = (y * icon.Width + x) * 4;
                Over(px, ((y + oy) * size + x + ox) * 4, icon.Pixels[s], icon.Pixels[s + 1], icon.Pixels[s + 2], icon.Pixels[s + 3]);
            }
        return RgbaImage.FromPixels(size, size, px);
    }

    /// <summary>
    /// The dat icons' hard 1-2 px white outline (near-white pixels bordering transparency) turned
    /// into a soft dark edge, the way the spell bar shows spell icons.
    /// </summary>
    public static RgbaImage SoftenOutline(RgbaImage icon)
    {
        int w = icon.Width, h = icon.Height;
        var src = icon.Pixels;
        var o = (byte[])src.Clone();
        bool Whitish(int i) => src[i + 3] > 0 && src[i] >= 200 && src[i + 1] >= 200 && src[i + 2] >= 200;
        // "Outside": transparent, or a near-black edge pixel (some icons put a dark line outside the white one).
        bool Clear(int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return true;
            int j = (y * w + x) * 4;
            return src[j + 3] < 128 || src[j] + src[j + 1] + src[j + 2] < 60;
        }

        // Seeds: whitish pixels on the edge (touching transparency) or faint ones. Then follow the
        // outline inward through touching whitish pixels, so thick runs go too; highlights that
        // don't touch it stay.
        var queue = new Queue<int>();
        var seen = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x, i = p * 4;
                if (!Whitish(i)) continue;
                if (src[i + 3] < 200 || Clear(x - 1, y) || Clear(x + 1, y) || Clear(x, y - 1) || Clear(x, y + 1)) { seen[p] = true; queue.Enqueue(p); }
            }
        while (queue.Count > 0)
        {
            int p = queue.Dequeue(), x = p % w, y = p / w, i = p * 4;
            o[i] = o[i + 1] = o[i + 2] = 10;
            o[i + 3] = (byte)Math.Min((int)src[i + 3], 170);
            foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
            {
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int q = ny * w + nx;
                // Only pure white continues the outline inward (shaded off-whites are the item's own).
                if (seen[q] || src[q * 4] < 250 || src[q * 4 + 1] < 250 || src[q * 4 + 2] < 250 || src[q * 4 + 3] == 0) continue;
                seen[q] = true;
                queue.Enqueue(q);
            }
        }
        return RgbaImage.FromPixels(w, h, o);
    }

    /// <summary>Porter-Duff "source over" for one pixel, straight (unpremultiplied) alpha.</summary>
    private static void Over(byte[] dst, int d, byte r, byte g, byte b, byte a)
    {
        if (a == 0) return;
        float sa = a / 255f, da = dst[d + 3] / 255f;
        float oa = sa + da * (1 - sa);
        if (oa <= 0) return;
        dst[d] = (byte)((r * sa + dst[d] * da * (1 - sa)) / oa);
        dst[d + 1] = (byte)((g * sa + dst[d + 1] * da * (1 - sa)) / oa);
        dst[d + 2] = (byte)((b * sa + dst[d + 2] * da * (1 - sa)) / oa);
        dst[d + 3] = (byte)(oa * 255 + 0.5f);
    }
}
