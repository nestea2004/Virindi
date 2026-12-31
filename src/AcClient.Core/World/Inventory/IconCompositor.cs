using AcClient.Core.Dat.Textures;

namespace AcClient.Core.World.Inventory;

/// <summary>
/// Builds an item's inventory icon the way the retail client stacks it: underlay (the item's
/// background), then the icon, then the overlay. The dat icons carry a hard white outline meant
/// for a backing; it is turned into a black edge. <see cref="Tile"/> puts the result on a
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

        if (underlayId != 0 && textures.GetTexture(underlayId) is { } underlay) Blend(pixels, w, h, ItemLayer(underlayId, underlay));
        Blend(pixels, w, h, ItemLayer(iconId, icon, main: true));
        if (overlayId != 0 && textures.GetTexture(overlayId) is { } overlay) Blend(pixels, w, h, ItemLayer(overlayId, overlay));

        return RgbaImage.FromPixels(w, h, pixels);
    }

    private static RgbaImage ItemLayer(uint id, RgbaImage image, bool main = false)
    {
        if (id == 0x060028F0 && image is { Width: 32, Height: 32 }) return Bottle(image);
        return main || image.HasAlpha ? BlackOutline(image) : image;
    }

    // The multicoloured mark sits on almost black glass. Draw glass and stopper at
    // native inventory resolution, retaining the DAT's coloured facets in the centre.
    private static RgbaImage Bottle(RgbaImage source)
    {
        ReadOnlySpan<string> rows =
        [
            "            ########",
            "            #GGgggb#",
            "            #gogbbb#",
            "            #ogbbbB#",
            "          ##tttttttt##",
            "          #tAwwaaattd#",
            "          #aatttttddm#",
            "           #mtaddddm#",
            "            #aaddmm#",
            "          #GGggggbbb#",
            "          #bogggbbbB#",
            "          #atdddddmm#",
            "          #ataddddmtm#",
            "         #awtdddddmtam#",
            "        #aAwadddddmmtam#",
            "       #aAwtdmmmmmmmtatm#",
            "      #twwtddmmmmdddtatdm#",
            "     #taatdmmmmmmddddtttdm#",
            "   #thhHHhhiilllliiiiihhhlm#",
            "   #thHhhlleeelliiiiieehHhlm#",
            "  #thhhllllieeeiiiiieehhllim#",
            "  #taHhlieeeiiiiiiiiieellliim#",
            "  #taHhlieeiiiiiiiiieeellliim#",
            "  #taHhlieiiiiiiiiieeelhlliim#",
            "  #ttHhlieiiiiiiiieeelhlliiim#",
            "  #dthlliiiiiiiiieeellliiiimd#",
            "  #dtilliiiiiiiieelllliiiimtd#",
            "  #tdililiiiieeeellliiimmttd#",
            "   #dtmiilllllllllliiiimmttd#",
            "    #dtmmiiiiiiiiimmmttttdd#",
            "     #dttaaaaattttttttdddd#",
            "       ##################",
        ];
        var px = new byte[32 * 32 * 4];
        for (int y = 0; y < rows.Length; y++)
        {
            string row = rows[y];
            for (int col = 0; col < row.Length; col++)
            {
                if (row[col] == ' ') continue;
                int rgb = row[col] switch
                {
                    'G' => 0xffdf87, 'g' => 0xd79841, 'o' => 0xf0bc65,
                    'b' => 0x955025, 'B' => 0x542516,
                    'A' => 0xe2fff4, 'w' => 0xb7e7dc, 'a' => 0x72b9ad,
                    't' => 0x407e79, 'd' => 0x204345, 'm' => 0x0b2024,
                    'H' => 0xd4ff90, 'h' => 0x89ed48, 'l' => 0x42be23,
                    'e' => 0x169329, 'i' => 0x096021,
                    _ => 0x030708
                };
                int p = (32 * y + col) * 4;
                px[p] = (byte)(rgb >> 16);
                px[p + 1] = (byte)(rgb >> 8);
                px[p + 2] = (byte)rgb;
                px[p + 3] = 255;
            }
        }
        for (int y = 8; y <= 20; y++)
        for (int x = 9; x <= 22; x++)
        {
            int p = (32 * y + x) * 4;
            var facet = source.Pixels.AsSpan(p, 4);
            if (facet[3] == 0 || (facet[0] == facet[1] && facet[1] == facet[2])) continue;
            facet.CopyTo(px.AsSpan(p + 32 * 4 * 5, 4));
        }
        return RgbaImage.FromPixels(32, 32, px);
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
    /// Recolour the pale trim round an icon black, without altering the shared DAT image or its alpha.
    /// The trim is the outermost line of the shape: white, or one flat grey that runs most of the way
    /// round. Greys further in are the item's own (steel blades, bone, cloth) and stay as they are.
    /// </summary>
    public static RgbaImage BlackOutline(RgbaImage icon)
    {
        int w = icon.Width, h = icon.Height;
        var src = icon.Pixels;
        var result = (byte[])src.Clone();

        // How far each pixel is from the outside, diagonals included: 0 clear, 1 the outermost line,
        // 2 the line inside it, 3 anything deeper.
        var ring = new byte[w * h];
        bool Touches(int x, int y, int wanted)
        {
            for (int row = y - 1; row <= y + 1; row++)
            for (int col = x - 1; col <= x + 1; col++)
                if (row < 0 || col < 0 || row >= h || col >= w ? wanted == 0 : ring[row * w + col] == wanted) return true;
            return false;
        }
        for (int p = 0; p < ring.Length; p++) ring[p] = (byte)(src[p * 4 + 3] == 0 ? 0 : 3);
        for (int depth = 1; depth <= 2; depth++)
            for (int p = 0; p < ring.Length; p++)
                if (ring[p] == 3 && Touches(p % w, p / w, depth - 1)) ring[p] = (byte)depth;

        int Low(int p) => Math.Min(src[p * 4], Math.Min(src[p * 4 + 1], src[p * 4 + 2]));
        int High(int p) => Math.Max(src[p * 4], Math.Max(src[p * 4 + 1], src[p * 4 + 2]));

        // A grey trim is one flat shade along at least half of the outermost line; shaded metal varies.
        int edge = 0, flat = -1;
        var shades = new int[256];
        for (int p = 0; p < ring.Length; p++)
        {
            if (ring[p] != 1) continue;
            edge++;
            if (Low(p) >= 160 && High(p) - Low(p) <= 8) shades[Low(p)]++;
        }
        for (int s = 160; s < 230; s++)
            if (shades[s] * 2 >= edge && edge > 0) flat = s;
        bool Trim(int p) => Low(p) >= 230 || (flat >= 0 && Math.Abs(Low(p) - flat) <= 4 && High(p) - Low(p) <= 8);

        // White inside the outermost line that joins the item's own pale shades, however long the run.
        var own = new bool[w * h];
        var run = new Queue<int>();
        void Claim(int p) { if (!own[p] && ring[p] >= 2 && Low(p) >= 230) { own[p] = true; run.Enqueue(p); } }
        for (int p = 0; p < ring.Length; p++)
            if (ring[p] >= 2 && BesideOwnPale(p % w, p / w)) Claim(p);
        while (run.TryDequeue(out int p))
            for (int row = Math.Max(0, p / w - 1); row <= Math.Min(h - 1, p / w + 1); row++)
            for (int col = Math.Max(0, p % w - 1); col <= Math.Min(w - 1, p % w + 1); col++) Claim(row * w + col);

        for (int p = 0; p < ring.Length; p++)
        {
            if (ring[p] is not (1 or 2) || !Trim(p)) continue;
            // The second line is trim where a dark shadow lies outside the rim, or where the rim is two
            // thick at a step or corner. White joined to the item's own pale shades is its highlight.
            if (ring[p] == 2 && (Outer(p, Trim) ? Low(p) < 230 || own[p] : !Outer(p, o => High(o) < 64))) continue;
            result[p * 4] = result[p * 4 + 1] = result[p * 4 + 2] = 0;
        }
        return icon with { Pixels = result };

        // Whether a neighbour on the outermost line is of a kind.
        bool Outer(int p, Func<int, bool> kind)
        {
            for (int row = Math.Max(0, p / w - 1); row <= Math.Min(h - 1, p / w + 1); row++)
            for (int col = Math.Max(0, p % w - 1); col <= Math.Min(w - 1, p % w + 1); col++)
                if (ring[row * w + col] == 1 && kind(row * w + col)) return true;
            return false;
        }

        // A pale shade inside the outermost line that isn't trim, or white deeper in.
        bool BesideOwnPale(int x, int y)
        {
            for (int row = Math.Max(0, y - 1); row <= Math.Min(h - 1, y + 1); row++)
            for (int col = Math.Max(0, x - 1); col <= Math.Min(w - 1, x + 1); col++)
            {
                int p = row * w + col;
                if (ring[p] < 2 || Low(p) < 130 || High(p) - Low(p) > 40) continue;
                if (ring[p] == 3 || Low(p) < 230) return true;
            }
            return false;
        }
    }

    /// <summary>Tint the white cores of Arc spells and Rushed Recovery while retaining the coloured streaks.</summary>
    public static RgbaImage SpellIcon(uint iconId, RgbaImage icon)
    {
        var outlined = BlackOutline(icon);
        (int r, int g, int b) = iconId switch
        {
            0x060013BE => (168, 102, 81),   // Rushed Recovery
            0x06002723 => (55, 162, 68),    // acid
            0x06002724 => (157, 112, 48),   // blade
            0x06002725 => (106, 152, 176),   // shock
            0x06002726 => (225, 114, 27),   // flame
            0x06002727 => (158, 145, 48),   // force
            0x06002728 => (56, 136, 191),   // frost
            0x06002729 => (167, 62, 184),   // lightning
            _ => (0, 0, 0)
        };
        if (r == 0) return outlined;
        var px = outlined.Pixels;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] == 0) continue;
            int white = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
            px[i] -= (byte)(white * (255 - r) / 255);
            px[i + 1] -= (byte)(white * (255 - g) / 255);
            px[i + 2] -= (byte)(white * (255 - b) / 255);
        }
        return outlined;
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
