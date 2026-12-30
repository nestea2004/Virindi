using AcClient.Core.Net;

namespace AcClient.Core.Dat.Spells;

/// <summary>What a spell component is, in the order the components panel lists them.</summary>
public enum ComponentKind { Scarab = 1, Herb, Powder, Potion, Talisman, Taper, Pea }

/// <param name="Id">Its number in spell formulas.</param>
/// <param name="Wcid">The item's class, as carried and sold (0 when the files don't say).</param>
public sealed record SpellComponentInfo(uint Id, uint Wcid, string Name, ComponentKind Kind, uint Icon)
{
    /// <summary>Where the game's own lists put it.</summary>
    public uint Category { get; init; }
    public uint Gesture { get; init; }
    public float GestureSpeed { get; init; }
    /// <summary>The word spoken for it.</summary>
    public string Word { get; init; } = "";
    public float BurnRate { get; init; }
}

/// <summary>
/// Every spell component: portal.dat 0x0E00000F (name, kind, icon), with the item each one is
/// from the mapper 0x27000002.
/// </summary>
public static class SpellComponents
{
    public const uint FileId = 0x0E00000F, MapperId = 0x27000002;

    /// <summary>The components that are items, in formula order; empty when the dat has none or they don't read.</summary>
    public static IReadOnlyList<SpellComponentInfo> Load(DatDatabase portal)
    {
        try
        {
            return portal.Read(FileId) is { } data && portal.Read(MapperId) is { } map ? Parse(data, map) : [];
        }
        catch (EndOfStreamException) { return []; }
    }

    public static IReadOnlyList<SpellComponentInfo> Parse(byte[] table, byte[] mapper)
    {
        var m = new PacketReader(mapper);
        m.Skip(5); // the file's id, and how its numbers are made
        int mapped = m.ReadByte();
        if ((mapped & 0x80) != 0) mapped = ((mapped & 0x7F) << 8) | m.ReadByte();
        var items = new Dictionary<uint, uint>(mapped);
        for (int i = 0; i < mapped; i++) items[m.ReadUInt32()] = m.ReadUInt32();

        var r = new PacketReader(table);
        r.ReadUInt32();
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var all = new List<SpellComponentInfo>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = r.ReadUInt32();
            string name = SpellTable.ReadObfuscated(ref r).Trim();
            uint category = r.ReadUInt32();
            uint icon = r.ReadUInt32(), type = r.ReadUInt32();
            uint gesture = r.ReadUInt32();
            float speed = r.ReadSingle();
            string word = SpellTable.ReadObfuscated(ref r);
            float burn = r.ReadSingle();
            // Talisman peas are filed under talismans: with the other peas is where one looks.
            var kind = name.EndsWith(" Pea", StringComparison.Ordinal) || type > (uint)ComponentKind.Pea ? ComponentKind.Pea : (ComponentKind)type;
            if (items.GetValueOrDefault(id) is > 0 and var wcid) all.Add(new SpellComponentInfo(id, wcid, name, kind, icon)
                { Category = category, Gesture = gesture, GestureSpeed = speed, Word = word, BurnRate = burn });
        }
        return all;
    }
}
