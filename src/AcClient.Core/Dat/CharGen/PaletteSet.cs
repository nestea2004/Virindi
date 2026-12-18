using AcClient.Core.Net;

namespace AcClient.Core.Dat.CharGen;

/// <summary>A palette set (portal 0x0F…): a run of palettes from light to dark, picked by a hue (shade) of 0..1.</summary>
public sealed record PaletteSet(uint Id, IReadOnlyList<uint> Palettes)
{
    public static PaletteSet? Load(DatDatabase portal, uint id) => portal.Read(id) is { } data ? Parse(data) : null;

    /// <summary>File id, then a uint count of palette ids.</summary>
    public static PaletteSet Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        int count = (int)r.ReadUInt32();
        var list = new uint[count];
        for (int i = 0; i < count; i++) list[i] = r.ReadUInt32();
        return new PaletteSet(id, list);
    }

    /// <summary>The palette for a shade, as the server picks it: index = (count − 0.000001) × hue, clamped; 0 for a bad hue or empty set.</summary>
    public uint ForHue(double hue)
    {
        if (Palettes.Count == 0 || hue < 0 || hue > 1) return 0;
        int index = Math.Clamp((int)((Palettes.Count - 0.000001) * hue), 0, Palettes.Count - 1);
        return Palettes[index];
    }
}
