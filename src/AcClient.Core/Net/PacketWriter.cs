using System.Buffers.Binary;

namespace AcClient.Core.Net;

/// <summary>Growable little-endian writer with AC's string conventions.</summary>
public sealed class PacketWriter
{
    private byte[] _buffer;

    public PacketWriter(int capacity = 256) => _buffer = new byte[capacity];

    public int Length { get; private set; }
    public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, Length);
    public byte[] ToArray() => Span.ToArray();

    public PacketWriter Write(byte v) { Grow(1)[0] = v; return this; }
    public PacketWriter Write(ushort v) { BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v); return this; }
    public PacketWriter Write(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v); return this; }
    public PacketWriter Write(int v) { BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v); return this; }
    public PacketWriter Write(ulong v) { BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v); return this; }
    public PacketWriter Write(float v) { BinaryPrimitives.WriteSingleLittleEndian(Grow(4), v); return this; }
    public PacketWriter Write(double v) { BinaryPrimitives.WriteDoubleLittleEndian(Grow(8), v); return this; }
    public PacketWriter Write(ReadOnlySpan<byte> bytes) { bytes.CopyTo(Grow(bytes.Length)); return this; }

    /// <summary>16-bit length-prefixed Windows-1252 string, padded so (2 + length) is 4-aligned.</summary>
    public PacketWriter WriteString16L(string value)
    {
        var bytes = Text.Encoding.GetBytes(value);
        Write((ushort)bytes.Length);
        Write(bytes);
        return Zeros(Text.Pad(2 + bytes.Length));
    }

    /// <summary>
    /// 32-bit length-prefixed string whose payload starts with a packed character count
    /// (1 byte, or 2 bytes with the high bit set when over 127).
    /// </summary>
    public PacketWriter WriteString32L(string value)
    {
        var bytes = Text.Encoding.GetBytes(value);
        int header = bytes.Length > 127 ? 2 : 1;
        Write(header + bytes.Length);
        if (header == 2) { Write((byte)(0x80 | (bytes.Length >> 8))); Write((byte)bytes.Length); }
        else Write((byte)bytes.Length);
        Write(bytes);
        return Zeros(Text.Pad(4 + header + bytes.Length));
    }

    /// <summary>UTF-16 string with a packed character count, as used by Talk/Tell.</summary>
    public PacketWriter WriteUnicodeString(string value)
    {
        if (value.Length > 127) { Write((byte)(0x80 | (value.Length >> 8))); Write((byte)value.Length); }
        else Write((byte)value.Length);
        return Write(System.Text.Encoding.Unicode.GetBytes(value));
    }

    public PacketWriter Align() => Zeros(Text.Pad(Length));

    public PacketWriter Zeros(int count) { Grow(count).Clear(); return this; }

    private Span<byte> Grow(int count)
    {
        if (Length + count > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, Length + count));
        var span = _buffer.AsSpan(Length, count);
        Length += count;
        return span;
    }
}
