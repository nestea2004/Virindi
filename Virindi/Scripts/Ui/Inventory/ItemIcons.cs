using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// Item icons as Godot textures: full square tiles (a backing glowing in the item's effect
/// colour, then underlay, icon and overlay from the portal dat), like the spell bar's spell
/// tiles; built once per combination. Main thread only.
/// </summary>
public sealed class ItemIcons
{
    private readonly TextureLibrary _library;
    private readonly Dictionary<(uint Icon, uint Under, uint Over, UiEffects Effects), Texture2D?> _cache = new();

    public ItemIcons(DatCollection dats) => _library = new TextureLibrary(dats.Portal, dats.HighRes);

    /// <summary>The icon of an item, or null when it has none or it cannot be read.</summary>
    public Texture2D? For(WorldObject item) => For(item.Details);

    public Texture2D? For(ItemDetails d)
    {
        var key = (d.IconId, d.IconUnderlayId, d.IconOverlayId, d.UiEffects);
        if (_cache.TryGetValue(key, out var cached)) return cached;
        var rgba = IconCompositor.Tile(_library, d);
        Texture2D? texture = null;
        if (rgba is not null)
        {
            var image = Image.CreateFromData(rgba.Width, rgba.Height, false, Image.Format.Rgba8, rgba.Pixels);
            texture = ImageTexture.CreateFromImage(image);
        }
        return _cache[key] = texture;
    }
}
