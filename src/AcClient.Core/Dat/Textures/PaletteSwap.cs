namespace AcClient.Core.Dat.Textures;

/// <summary>One range of a palette swap: entries [<see cref="FirstColor"/>, +<see cref="ColorCount"/>) come from palette <see cref="PaletteId"/>, at the same indices.</summary>
public readonly record struct PaletteRange(uint PaletteId, int FirstColor, int ColorCount);

/// <summary>
/// Palette replacements applied, in order, to an indexed texture's palette before decoding: how
/// skin, hair, eye and clothing colours are given to shared textures. Compares by content, so it
/// can key caches.
/// </summary>
public sealed class PaletteSwap : IEquatable<PaletteSwap>
{
    private readonly int _hash;

    public PaletteSwap(IEnumerable<PaletteRange> ranges)
    {
        Ranges = ranges.ToArray();
        var hash = new HashCode();
        foreach (var r in Ranges) hash.Add(r);
        _hash = hash.ToHashCode();
    }

    public IReadOnlyList<PaletteRange> Ranges { get; }

    /// <summary>A copy of <paramref name="baseColors"/> with every range replaced. Missing palettes and out-of-range entries are skipped.</summary>
    public uint[] Apply(uint[] baseColors, Func<uint, Palette?> palettes)
    {
        var colors = (uint[])baseColors.Clone();
        foreach (var range in Ranges)
        {
            if (palettes(range.PaletteId) is not { } source) continue;
            int end = Math.Min(range.FirstColor + range.ColorCount, Math.Min(colors.Length, source.Colors.Length));
            for (int i = Math.Max(range.FirstColor, 0); i < end; i++) colors[i] = source.Colors[i];
        }
        return colors;
    }

    public bool Equals(PaletteSwap? other) =>
        other is not null && _hash == other._hash && Ranges.SequenceEqual(other.Ranges);

    public override bool Equals(object? obj) => Equals(obj as PaletteSwap);
    public override int GetHashCode() => _hash;
}
