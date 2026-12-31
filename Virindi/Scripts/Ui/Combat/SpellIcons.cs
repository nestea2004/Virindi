using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Dat.Textures;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// The spell table and spell icons (0x06 RenderSurfaces) from the dats, loaded once per portal
/// dat and shared by every combat window. Main thread only.
/// </summary>
public sealed class SpellData
{
    private static SpellData? _shared;

    private readonly TextureLibrary _library;
    private readonly SpellTable? _file; // as the dat has it
    private readonly Dictionary<uint, Texture2D?> _icons = new();

    private SpellData(DatCollection dats)
    {
        Dats = dats;
        _library = new TextureLibrary(dats.Portal, dats.HighRes);
        try { _file = SpellTable.Load(dats.Portal); }
        catch (Exception ex) { GD.PushWarning($"Spell table unreadable: {ex.Message}"); }
        Table = _file?.For(PreviewServer);
    }

    public DatCollection Dats { get; }

    /// <summary>The previews have no server: "--on-server Tethana" shows them its spells.</summary>
    private static string? PreviewServer => OS.GetCmdlineUserArgs() is var a && Array.IndexOf(a, "--on-server") is >= 0 and var i && i + 1 < a.Length ? a[i + 1] : null;

    /// <summary>Null when the dat has no readable spell table.</summary>
    public SpellTable? Table { get; private set; }

    /// <summary>
    /// Takes the spells of the server with this name (Tethana has its own). Before the world screen is built,
    /// as its windows and LifeTank keep the table they find.
    /// </summary>
    public void UseServer(string? world)
    {
        world ??= PreviewServer;
        Table = _file?.For(world);
        _tiles.Clear(); // kept by spell number, which may be another spell now
        GD.Print($"Spells for {world ?? "an unnamed server"}: {Table?.Count ?? 0}, {_file?.Count ?? 0} in the game's file");
    }

    /// <summary>The shared instance for these dats.</summary>
    public static SpellData For(DatCollection dats)
    {
        if (_shared?.Dats != dats) _shared = new SpellData(dats);
        return _shared;
    }

    public SpellInfo? Spell(uint id) => Table?.Get(id);

    /// <summary>A spell's icon, or null when it has none or it cannot be decoded.</summary>
    public Texture2D? Icon(uint spellId) => Spell(spellId) is { } spell ? IconTexture(spell.IconId) : null;

    private readonly Dictionary<(uint, int), Texture2D?> _tiles = new();

    /// <summary>
    /// A spell's icon as a full square tile for bar slots: a backing shaded in the school's colour
    /// with a soft bevel, and the icon composited on it at 1:1 (the dat icons have hard white
    /// outlines and are meant to sit on a backing, not on a bare black slot).
    /// </summary>
    public Texture2D? Tile(uint spellId, int size = 38)
    {
        if (Spell(spellId) is not { } spell) return null;
        var key = (spellId, size);
        if (_tiles.TryGetValue(key, out var cached)) return cached;
        Texture2D? tile = null;
        if (spell.IconId != 0 && _library.GetTexture(spell.IconId) is { } rgba)
        {
            var icon = Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, IconCompositor.SpellIcon(spell.IconId, rgba).Pixels);
            var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            var tint = SchoolColour(spell.School);
            var centre = new Vector2(size / 2f, size * 0.42f);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // Dark school-tinted glow, brightest just above the middle, fading to near black.
                float d = new Vector2(x + 0.5f, y + 0.5f).DistanceTo(centre) / size;
                float glow = Mathf.Clamp(1f - d * 1.5f, 0f, 1f);
                var c = new Color(0.06f, 0.06f, 0.08f).Lerp(tint.Darkened(0.2f), 0.75f * glow);
                // Bevel: light top-left edge, dark bottom-right edge.
                if (x == 0 || y == 0) c = c.Lightened(0.25f);
                else if (x == size - 1 || y == size - 1) c = c.Darkened(0.5f);
                image.SetPixel(x, y, c);
            }
            int w = Math.Min(icon.GetWidth(), size), h = Math.Min(icon.GetHeight(), size);
            image.BlendRect(icon, new Rect2I(0, 0, w, h), new Vector2I((size - w) / 2, (size - h) / 2));
            tile = ImageTexture.CreateFromImage(image);
        }
        return _tiles[key] = tile;
    }

    public Texture2D? IconTexture(uint iconId)
    {
        if (iconId == 0) return null;
        if (_icons.TryGetValue(iconId, out var cached)) return cached;
        Texture2D? texture = null;
        if (_library.GetTexture(iconId) is { } rgba)
            texture = ImageTexture.CreateFromImage(Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, IconCompositor.SpellIcon(iconId, rgba).Pixels));
        return _icons[iconId] = texture;
    }

    /// <summary>"School" names as the spellbook shows them.</summary>
    public static string SchoolName(MagicSchool school) => school switch
    {
        MagicSchool.War => "War",
        MagicSchool.Life => "Life",
        MagicSchool.Item => "Item",
        MagicSchool.Creature => "Creature",
        MagicSchool.Void => "Void",
        _ => "Other",
    };

    /// <summary>A school's accent colour (original choices, not the retail art).</summary>
    public static Color SchoolColour(MagicSchool school) => school switch
    {
        MagicSchool.War => new Color(0.92f, 0.42f, 0.25f),
        MagicSchool.Life => new Color(0.45f, 0.85f, 0.45f),
        MagicSchool.Item => new Color(0.95f, 0.80f, 0.35f),
        MagicSchool.Creature => new Color(0.50f, 0.70f, 1.00f),
        MagicSchool.Void => new Color(0.72f, 0.45f, 0.95f),
        _ => Palette.TextDim,
    };
}
