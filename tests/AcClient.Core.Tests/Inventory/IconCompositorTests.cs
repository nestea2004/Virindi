using AcClient.Core.Dat.Textures;
using AcClient.Core.Tests.Textures;
using AcClient.Core.World.Inventory;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Inventory;

/// <summary>Composes item icons from real 32×32 RenderSurfaces in the retail portal dat.</summary>
public class IconCompositorTests : IClassFixture<RetailDatFixture>
{
    [Fact]
    public void Black_trim_preserves_interior_white_alpha_and_cached_source()
    {
        var pixels = Enumerable.Repeat((byte)255, 7 * 7 * 4).ToArray();
        pixels[3] = 0;
        pixels[7] = 120;
        var icon = RgbaImage.FromPixels(7, 7, pixels);
        var output = IconCompositor.BlackOutline(icon).Pixels;
        Assert.Equal(new byte[] { 0, 0, 0, 120 }, output[4..8]);
        Assert.Equal(0, output[4 * 8]);
        Assert.Equal(255, output[4 * 24]);
        Assert.Equal(0, output[3]);
        Assert.Equal(255, pixels[4]);
    }

    [Fact]
    public void Blade_arc_tints_white_inside_the_black_outline_only_for_arc_textures()
    {
        var icon = RgbaImage.FromPixels(5, 5, Enumerable.Repeat((byte)255, 100).ToArray());
        var arc = IconCompositor.SpellIcon(0x06002724, icon).Pixels;
        Assert.Equal(new byte[] { 157, 112, 48, 255 }, arc[48..52]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, arc[..4]);
        Assert.Equal(new byte[] { 168, 102, 81, 255 }, IconCompositor.SpellIcon(0x060013BE, icon).Pixels[48..52]);
        Assert.Equal(255, IconCompositor.SpellIcon(1, icon).Pixels[48]);
    }

    [Fact]
    public void White_rim_inside_a_dark_shadow_turns_black_but_the_centre_stays_white()
    {
        var px = new byte[9 * 9 * 4];
        for (int y = 1; y <= 7; y++)
        for (int x = 1; x <= 7; x++) px[(y * 9 + x) * 4 + 3] = 255;
        foreach (int x in new[] { 2, 4 }) Array.Fill(px, (byte)255, (4 * 9 + x) * 4, 3);
        var output = IconCompositor.BlackOutline(RgbaImage.FromPixels(9, 9, px)).Pixels;
        Assert.Equal(0, output[(4 * 9 + 2) * 4]);
        Assert.Equal(255, output[(4 * 9 + 4) * 4]);
    }

    [Fact]
    public void A_steel_blade_keeps_its_greys_and_highlight_inside_the_black_trim()
    {
        // A strip five high: white trim, grey steel, a white highlight, grey steel, white trim.
        byte[] rows = [255, 180, 240, 190, 255];
        var px = new byte[9 * 7 * 4];
        for (int y = 1; y <= 5; y++)
        for (int x = 0; x < 9; x++)
        {
            int i = (y * 9 + x) * 4;
            px[i] = px[i + 1] = px[i + 2] = rows[y - 1];
            px[i + 3] = 255;
        }
        var output = IconCompositor.BlackOutline(RgbaImage.FromPixels(9, 7, px)).Pixels;
        int[] middle = [.. Enumerable.Range(1, 5).Select(y => (int)output[(y * 9 + 4) * 4])];
        Assert.Equal([0, 180, 240, 190, 0], middle);
    }

    [Fact]
    public void A_flat_grey_trim_turns_black()
    {
        var px = new byte[7 * 7 * 4];
        for (int y = 1; y <= 5; y++)
        for (int x = 1; x <= 5; x++)
        {
            int i = (y * 7 + x) * 4;
            bool rim = x is 1 or 5 || y is 1 or 5;
            (px[i], px[i + 1], px[i + 2], px[i + 3]) = rim ? ((byte)184, (byte)184, (byte)184, (byte)255) : ((byte)120, (byte)60, (byte)20, (byte)255);
        }
        var output = IconCompositor.BlackOutline(RgbaImage.FromPixels(7, 7, px)).Pixels;
        Assert.Equal(0, output[(1 * 7 + 3) * 4]);
        Assert.Equal(120, output[(3 * 7 + 3) * 4]);
    }

    [Fact]
    public void Bottle_keeps_its_prism_and_draws_a_stopper_and_glass_foot_over_the_green_base()
    {
        if (_dats.Library is not { } library) return;
        const uint bottle = 0x060028F0, green = 0x060028FC;
        var original = library.GetTexture(bottle)!.Pixels.ToArray();
        var plain = IconCompositor.Compose(library, bottle)!;
        var layered = IconCompositor.Compose(library, green, overlayId: bottle)!;
        Assert.Equal(layered.Pixels, IconCompositor.Compose(library, bottle, underlayId: green)!.Pixels);
        Assert.Equal(0, plain.Pixels[3]);
        foreach (int y in new[] { 1, 30 })
        {
            int i = (y * 32 + 15) * 4;
            Assert.Equal(255, plain.Pixels[i + 3]);
            Assert.True(plain.Pixels[i] + plain.Pixels[i + 1] + plain.Pixels[i + 2] > 150);
        }
        int glint = (12 * 32 + 18) * 4;
        int centre = glint + 5 * 32 * 4;
        Assert.Equal(original[glint..(glint + 4)], layered.Pixels[centre..(centre + 4)]);
        Assert.Equal(original, library.GetTexture(bottle)!.Pixels);
    }

    private static readonly string PngFolder = Path.Combine(Path.GetTempPath(), "virindi-tests", "inventory");
    private readonly RetailDatFixture _dats;
    private readonly ITestOutputHelper _out;

    public IconCompositorTests(RetailDatFixture dats, ITestOutputHelper output)
    {
        _dats = dats;
        _out = output;
    }

    /// <summary>The first 32×32 icons in the dat: some with transparency (icons), some opaque (backgrounds).</summary>
    private (List<uint> Cutouts, List<uint> Opaque) FindIcons(int wanted)
    {
        var cutouts = new List<uint>();
        var opaque = new List<uint>();
        foreach (var entry in _dats.Portal!.Entries().Where(e => e.Id >> 24 == 0x06).OrderBy(e => e.Id))
        {
            if (cutouts.Count >= wanted && opaque.Count >= 2) break;
            var surface = _dats.Library!.GetRenderSurface(entry.Id);
            if (surface is not { Width: 32, Height: 32 }) continue;
            var image = _dats.Library.GetTexture(entry.Id);
            if (image is null) continue;
            (image.HasAlpha ? cutouts : opaque).Add(entry.Id);
        }
        return (cutouts, opaque);
    }

    [Fact]
    public void Layers_stack_underlay_icon_overlay_and_tiles_glow_by_effect()
    {
        if (_dats.Library is null) { _out.WriteLine("Skipped: no portal dat."); return; }
        var (cutouts, opaque) = FindIcons(4);
        Assert.NotEmpty(cutouts);
        uint icon = cutouts[0];
        var plain = IconCompositor.Compose(_dats.Library, icon)!;
        Assert.Equal(32, plain.Width);

        // Where the icon is clear, the underlay shows through; the icon's opaque pixels stay on top.
        uint underlay = opaque.Count > 0 ? opaque[0] : cutouts[1];
        var under = IconCompositor.Compose(_dats.Library, icon, underlayId: underlay)!;
        var iconImage = _dats.Library.GetTexture(icon)!;
        var underImage = _dats.Library.GetTexture(underlay)!;
        int clear = Enumerable.Range(0, 32 * 32).First(i => iconImage.Pixels[i * 4 + 3] == 0);
        // A solid pixel inside the icon (not on its outline, which is recoloured).
        bool Inside(int i) => i % 32 is > 0 and < 31 && i / 32 is > 0 and < 31
            && new[] { -33, -32, -31, -1, 1, 31, 32, 33 }.All(o => iconImage.Pixels[(i + o) * 4 + 3] == 255);
        int solid = Enumerable.Range(0, 32 * 32).First(i => iconImage.Pixels[i * 4 + 3] == 255 && Inside(i));
        Assert.Equal(underImage.Pixels[clear * 4 + 3], under.Pixels[clear * 4 + 3]);
        Assert.Equal(iconImage.Pixels.AsSpan(solid * 4, 4).ToArray(), under.Pixels.AsSpan(solid * 4, 4).ToArray());

        // As a tile: a full, opaque square; a magical item's backing glows a different colour.
        var plainTile = IconCompositor.Tile(_dats.Library, new ItemDetails { IconId = icon })!;
        var glowTile = IconCompositor.Tile(_dats.Library, new ItemDetails { IconId = icon, UiEffects = UiEffects.Magical })!;
        Assert.Equal(34, plainTile.Width);
        Assert.All(plainTile.Pixels.Where((_, i) => i % 4 == 3), a => Assert.Equal(255, a));
        Assert.False(plainTile.Pixels.SequenceEqual(glowTile.Pixels));
        var glow = glowTile;

        var overlay = IconCompositor.Compose(_dats.Library, icon, underlay, cutouts[^1], UiEffects.Fire)!;
        Assert.Equal(32 * 32 * 4, overlay.Pixels.Length);

        Save("icon_plain", plain);
        Save("icon_underlay", under);
        Save("icon_magical", glow);
        Save("icon_all_layers", overlay);
        _out.WriteLine($"icon 0x{icon:X8}, underlay 0x{underlay:X8}, overlay 0x{cutouts[^1]:X8}");
    }

    [Fact]
    public void A_missing_icon_gives_null()
    {
        if (_dats.Library is null) return;
        Assert.Null(IconCompositor.Compose(_dats.Library, 0));
        Assert.Null(IconCompositor.Compose(_dats.Library, 0x06FFFFF0));
    }

    private static void Save(string name, RgbaImage image)
    {
        if (!Directory.Exists(Path.GetDirectoryName(PngFolder))) return;
        Directory.CreateDirectory(PngFolder);
        PngWriter.Write(Path.Combine(PngFolder, name + ".png"), image);
    }
}
