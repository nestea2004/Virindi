using System.Text;

namespace AcClient.Core.Dat.Strings;

/// <summary>
/// Character title names: the portal's EnumMapper 0x22000041 maps a title id to a key
/// ("ID_CharacterTitle_Bearer_of_Darkness"), and the English string table 0x2300000E holds the
/// text under the key's hash ("Bearer of Darkness").
/// </summary>
public sealed class CharacterTitles
{
    public const uint EnumMapperId = 0x22000041;
    public const uint StringTableId = 0x2300000E;
    private const string KeyPrefix = "ID_CharacterTitle_";

    private readonly Dictionary<uint, string> _names;

    public CharacterTitles(IReadOnlyDictionary<uint, string> names) => _names = new(names);

    public int Count => _names.Count;

    /// <summary>The title's display text; for an unknown id, "Title n".</summary>
    public string Name(uint id) => _names.TryGetValue(id, out var name) ? name : $"Title {id}";

    public bool Contains(uint id) => _names.ContainsKey(id);

    /// <summary>Reads both tables from the dats; null when the portal has no title map.</summary>
    public static CharacterTitles? Load(DatDatabase portal, DatDatabase? local)
    {
        if (portal.Read(EnumMapperId) is not { } map) return null;
        var keys = ReadEnumMapper(map);
        var text = local?.Read(StringTableId) is { } table ? ReadStringTable(table) : new Dictionary<uint, string>();
        var names = new Dictionary<uint, string>();
        foreach (var (id, key) in keys)
        {
            if (id == 0) continue; // "Invalid"
            names[id] = text.TryGetValue(Hash(key), out var s) && s != "" ? s : FromKey(key);
        }
        return new CharacterTitles(names);
    }

    /// <summary>EnumMapper: id, base map id, numbering type, then a count and (uint id, short string) pairs.</summary>
    public static Dictionary<uint, string> ReadEnumMapper(byte[] data)
    {
        int at = 8;
        at++; // numbering type
        int count = Compressed(data, ref at);
        var map = new Dictionary<uint, string>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = BitConverter.ToUInt32(data, at); at += 4;
            int length = Compressed(data, ref at);
            map[id] = Encoding.Latin1.GetString(data, at, length);
            at += length;
        }
        return map;
    }

    /// <summary>
    /// StringTable: id, language, a byte, a count, then per entry the key hash, variable names and
    /// values (counts), the strings (UTF-16, compressed length), comments and a trailing byte.
    /// Keeps the first string of each entry.
    /// </summary>
    public static Dictionary<uint, string> ReadStringTable(byte[] data)
    {
        int at = 9;
        int count = Compressed(data, ref at);
        var table = new Dictionary<uint, string>(count);
        for (int i = 0; i < count; i++)
        {
            uint hash = BitConverter.ToUInt32(data, at); at += 4;
            int varNames = BitConverter.ToUInt16(data, at); at += 2;
            for (int v = 0; v < varNames; v++) SkipUnicode(data, ref at);
            int vars = BitConverter.ToUInt16(data, at); at += 2;
            for (int v = 0; v < vars; v++) SkipUnicode(data, ref at);
            int strings = BitConverter.ToInt32(data, at); at += 4;
            string first = "";
            for (int s = 0; s < strings; s++)
            {
                int length = Compressed(data, ref at);
                string text = Encoding.Unicode.GetString(data, at, length * 2);
                at += length * 2;
                if (s == 0) first = text;
            }
            int comments = BitConverter.ToInt32(data, at); at += 4 + comments * 4;
            at += 1;
            table[hash] = first;
        }
        if (at != data.Length) throw new InvalidDataException($"String table ended at {at} of {data.Length}.");
        return table;
    }

    /// <summary>The client's string hash (the same one spell and string-table keys use).</summary>
    public static uint Hash(string key)
    {
        long result = 0;
        foreach (sbyte c in Encoding.Latin1.GetBytes(key))
        {
            result = c + (result << 4);
            if ((result & 0xF0000000) != 0) result = (result ^ ((result & 0xF0000000) >> 24)) & 0x0FFFFFFF;
        }
        return (uint)result;
    }

    /// <summary>A readable name from a key alone: "ID_CharacterTitle_Bearer_of_Darkness" → "Bearer of Darkness".</summary>
    public static string FromKey(string key) =>
        (key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? key[KeyPrefix.Length..] : key).Replace('_', ' ').Trim();

    private static void SkipUnicode(byte[] data, ref int at) => at += Compressed(data, ref at) * 2;

    /// <summary>A length that takes one byte below 0x80, else two (high bit set, big-endian).</summary>
    private static int Compressed(byte[] data, ref int at)
    {
        int b = data[at++];
        return (b & 0x80) == 0 ? b : ((b & 0x7F) << 8) | data[at++];
    }
}
