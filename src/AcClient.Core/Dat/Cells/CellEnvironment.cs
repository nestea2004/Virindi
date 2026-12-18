using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Cells;

/// <summary>
/// An Environment (portal dat 0x0D…): a set of reusable room shapes, keyed by index, that
/// indoor cells pick from with <see cref="EnvCell.CellStructure"/>.
/// </summary>
public sealed class CellEnvironment
{
    public uint Id { get; private init; }
    public IReadOnlyDictionary<uint, CellStruct> Structures { get; private init; } = new Dictionary<uint, CellStruct>();
    /// <summary>Bytes left unread after the known fields (0 for a well-formed file).</summary>
    internal int TrailingBytes { get; private init; }

    /// <summary>Parses an Environment. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static CellEnvironment Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        int count = r.CheckedCount(r.ReadUInt32(), 4 + 12);
        var structures = new Dictionary<uint, CellStruct>(count);
        for (int i = 0; i < count; i++)
        {
            uint key = r.ReadUInt32();
            structures[key] = CellStruct.Read(ref r);
        }
        return new CellEnvironment { Id = id, Structures = structures, TrailingBytes = r.Remaining };
    }
}
