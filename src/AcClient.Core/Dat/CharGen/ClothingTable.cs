using AcClient.Core.Net;

namespace AcClient.Core.Dat.CharGen;

/// <summary>On one Setup part, the model to draw and the textures to swap.</summary>
public sealed record ClothingPart(uint PartIndex, uint Model, IReadOnlyList<(uint Old, uint New)> Textures);

/// <summary>A palette range (in colours) recoloured from a palette set.</summary>
public sealed record ClothingSubPalette(IReadOnlyList<(uint Offset, uint Count)> Ranges, uint PaletteSet);

/// <summary>One colour scheme (palette template) of a piece of clothing.</summary>
public sealed record ClothingColor(uint Icon, IReadOnlyList<ClothingSubPalette> SubPalettes);

/// <summary>
/// A clothing table (portal 0x10…): per body Setup, the parts a garment replaces; per palette
/// template, how it is coloured.
/// </summary>
public sealed record ClothingTable(uint Id, IReadOnlyDictionary<uint, IReadOnlyList<ClothingPart>> BySetup, IReadOnlyDictionary<uint, ClothingColor> Colors)
{
    public static ClothingTable? Load(DatDatabase portal, uint id) => portal.Read(id) is { } data ? Parse(data) : null;

    /// <summary>File id, then two packed hash tables (ushort count, ushort buckets): Setup → part effects, palette template → subpalettes.</summary>
    public static ClothingTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        var bySetup = new Dictionary<uint, IReadOnlyList<ClothingPart>>();
        int n = r.ReadUInt16(); r.ReadUInt16();
        for (int i = 0; i < n; i++)
        {
            uint setup = r.ReadUInt32();
            bySetup[setup] = List(ref r, static (ref PacketReader r) =>
                new ClothingPart(r.ReadUInt32(), r.ReadUInt32(), List(ref r, static (ref PacketReader r) => (r.ReadUInt32(), r.ReadUInt32()))));
        }
        var colors = new Dictionary<uint, ClothingColor>();
        n = r.ReadUInt16(); r.ReadUInt16();
        for (int i = 0; i < n; i++)
        {
            uint template = r.ReadUInt32();
            uint icon = r.ReadUInt32();
            colors[template] = new ClothingColor(icon, List(ref r, static (ref PacketReader r) =>
                new ClothingSubPalette(List(ref r, static (ref PacketReader r) => (r.ReadUInt32(), r.ReadUInt32())), r.ReadUInt32())));
        }
        return new ClothingTable(id, bySetup, colors);
    }

    private delegate T Item<T>(ref PacketReader r);

    private static List<T> List<T>(ref PacketReader r, Item<T> item)
    {
        int count = (int)r.ReadUInt32();
        var list = new List<T>(Math.Min(count, 1024));
        for (int i = 0; i < count; i++) list.Add(item(ref r));
        return list;
    }
}
