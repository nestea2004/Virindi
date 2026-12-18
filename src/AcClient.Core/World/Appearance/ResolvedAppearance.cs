using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;

namespace AcClient.Core.World.Appearance;

/// <summary>
/// A Setup as one object wears it: the GfxObj drawn for each part after part changes, the
/// SurfaceTexture replacements on each part, and the palette swap for its indexed textures.
/// </summary>
public sealed class ResolvedAppearance
{
    private static readonly IReadOnlyDictionary<uint, uint> NoChanges = new System.Collections.ObjectModel.ReadOnlyDictionary<uint, uint>(new Dictionary<uint, uint>());

    private readonly IReadOnlyDictionary<uint, uint>[] _textures;

    private ResolvedAppearance(uint[] parts, IReadOnlyDictionary<uint, uint>[] textures, PaletteSwap? palette)
    {
        Parts = parts;
        _textures = textures;
        Palette = palette;
    }

    /// <summary>GfxObj id (0x01…) per Setup part; 0 for a part that draws nothing.</summary>
    public IReadOnlyList<uint> Parts { get; }

    /// <summary>Colour changes for indexed textures, or null for none.</summary>
    public PaletteSwap? Palette { get; }

    /// <summary>Old SurfaceTexture → new SurfaceTexture on one part (empty when unchanged).</summary>
    public IReadOnlyDictionary<uint, uint> TextureChanges(int part) =>
        part >= 0 && part < _textures.Length ? _textures[part] : NoChanges;

    /// <summary>The SurfaceTexture to draw on <paramref name="part"/> in place of <paramref name="original"/>: the replacement, or 0 if unchanged.</summary>
    public uint TextureOverride(int part, uint original) => TextureChanges(part).GetValueOrDefault(original);

    /// <summary>
    /// Applies <paramref name="desc"/> to a Setup's parts. Changes naming a part index beyond the
    /// Setup are ignored. A bare GfxObj id (0x01…) counts as a one-part Setup.
    /// </summary>
    public static ResolvedAppearance Resolve(IReadOnlyList<uint> setupParts, ObjDesc desc)
    {
        var parts = setupParts.ToArray();
        foreach (var change in desc.PartChanges)
            if (change.PartIndex < parts.Length) parts[change.PartIndex] = change.GfxObjId;

        var textures = new IReadOnlyDictionary<uint, uint>[parts.Length];
        Array.Fill(textures, NoChanges);
        foreach (var change in desc.TextureChanges)
        {
            if (change.PartIndex >= parts.Length) continue;
            if (textures[change.PartIndex] is not Dictionary<uint, uint> map)
                textures[change.PartIndex] = map = new Dictionary<uint, uint>();
            map[change.OldTexture] = change.NewTexture; // later changes win
        }

        return new ResolvedAppearance(parts, textures, ToPaletteSwap(desc));
    }

    /// <inheritdoc cref="Resolve(IReadOnlyList{uint}, ObjDesc)"/>
    public static ResolvedAppearance Resolve(Setup setup, ObjDesc desc) => Resolve(setup.Parts, desc);

    /// <summary>
    /// The palette swap an ObjDesc describes, or null if it has no subpalettes. Each subpalette
    /// replaces its range of the texture's own palette, as ACViewer does; the base palette
    /// id is not needed for that.
    /// </summary>
    public static PaletteSwap? ToPaletteSwap(ObjDesc desc) =>
        desc.SubPalettes.Count == 0 ? null
            : new PaletteSwap(desc.SubPalettes.Select(p => new PaletteRange(p.PaletteId, p.FirstColor, p.ColorCount)));
}
