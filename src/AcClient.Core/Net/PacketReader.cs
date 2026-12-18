using System.Buffers.Binary;
using System.Text;

namespace AcClient.Core.Net;

/// <summary>Little-endian cursor over a byte buffer, with AC's string conventions.</summary>
public ref struct PacketReader
{
    private readonly ReadOnlySpan<byte> _data;

    public PacketReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        Position = 0;
    }

    public int Position { get; private set; }
    public int Remaining => _data.Length - Position;
    public ReadOnlySpan<byte> Rest => _data[Position..];

    public byte ReadByte() => _data[Position++];

    public ushort ReadUInt16() { var v = BinaryPrimitives.ReadUInt16LittleEndian(Take(2)); return v; }
    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
    public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));
    public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    public ReadOnlySpan<byte> ReadBytes(int count) => Take(count);
    public void Skip(int count) => Take(count);

    /// <summary>16-bit length-prefixed Windows-1252 string, padded so (2 + length) is 4-aligned.</summary>
    public string ReadString16L()
    {
        int length = ReadUInt16();
        string value = Text.Encoding.GetString(Take(length));
        Skip(Text.Pad(2 + length));
        return value;
    }

    /// <summary>
    /// 32-bit length-prefixed string. The length counts a leading 1- or 2-byte "packed" size
    /// that precedes the characters (the format AC uses for login account names).
    /// </summary>
    public string ReadString32L()
    {
        int length = ReadInt32();
        if (length == 0) return string.Empty;
        var block = Take(length);
        int header = (block[0] & 0x80) != 0 ? 2 : 1;
        string value = Text.Encoding.GetString(block[header..]);
        Skip(Text.Pad(4 + length));
        return value;
    }

    /// <summary>UTF-16 string with a packed (1 or 2 byte) character count, as used by Talk/Tell.</summary>
    public string ReadUnicodeString()
    {
        int count = ReadByte();
        if ((count & 0x80) != 0) count = ((count & 0x7F) << 8) | ReadByte();
        return Encoding.Unicode.GetString(Take(count * 2));
    }

    /// <summary>Skips bytes so the cursor sits on a 4-byte boundary.</summary>
    public void Align() => Skip(Text.Pad(Position));

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining)
            throw new EndOfStreamException($"Needed {count} bytes at offset {Position}, only {Remaining} left.");
        var slice = _data.Slice(Position, count);
        Position += count;
        return slice;
    }
}

public static class PacketReaderExtensions
{
    /// <summary>
    /// A "packed dword": one ushort for values up to 0x7FFF, otherwise two, the first with its
    /// high bit set and holding the upper half. Ids of a known type are sent minus that type.
    /// </summary>
    public static uint ReadPackedDword(ref this PacketReader r, uint knownType = 0)
    {
        uint first = r.ReadUInt16();
        uint value = (first & 0x8000) == 0 ? first : ((first & 0x7FFF) << 16) | r.ReadUInt16();
        return value == 0 ? 0 : value + knownType;
    }
}
