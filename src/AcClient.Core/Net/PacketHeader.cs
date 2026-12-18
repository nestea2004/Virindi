using System.Buffers.Binary;
using AcClient.Core.Crypto;

namespace AcClient.Core.Net;

/// <summary>The fixed 20-byte header at the front of every AC datagram.</summary>
public struct PacketHeader
{
    public const int Size = 20;

    /// <summary>Placeholder written into the checksum slot while the header is hashed.</summary>
    private const uint ChecksumPlaceholder = 0xBADD70DD;

    public uint Sequence;
    public PacketFlags Flags;
    public uint Checksum;
    public ushort Id;
    public ushort Time;
    public ushort DataSize;
    public ushort Iteration;

    public readonly bool Has(PacketFlags flag) => (Flags & flag) != 0;

    public static PacketHeader Read(ReadOnlySpan<byte> b) => new()
    {
        Sequence  = BinaryPrimitives.ReadUInt32LittleEndian(b),
        Flags     = (PacketFlags)BinaryPrimitives.ReadUInt32LittleEndian(b[4..]),
        Checksum  = BinaryPrimitives.ReadUInt32LittleEndian(b[8..]),
        Id        = BinaryPrimitives.ReadUInt16LittleEndian(b[12..]),
        Time      = BinaryPrimitives.ReadUInt16LittleEndian(b[14..]),
        DataSize  = BinaryPrimitives.ReadUInt16LittleEndian(b[16..]),
        Iteration = BinaryPrimitives.ReadUInt16LittleEndian(b[18..]),
    };

    public readonly void Write(Span<byte> b)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(b, Sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(b[4..], (uint)Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(b[8..], Checksum);
        BinaryPrimitives.WriteUInt16LittleEndian(b[12..], Id);
        BinaryPrimitives.WriteUInt16LittleEndian(b[14..], Time);
        BinaryPrimitives.WriteUInt16LittleEndian(b[16..], DataSize);
        BinaryPrimitives.WriteUInt16LittleEndian(b[18..], Iteration);
    }

    public readonly uint Hash()
    {
        Span<byte> buffer = stackalloc byte[Size];
        var copy = this;
        copy.Checksum = ChecksumPlaceholder;
        copy.Write(buffer);
        return Hash32.Calculate(buffer);
    }

    public override readonly string ToString() =>
        $"seq={Sequence} flags=[{Flags}] id=0x{Id:X4} size={DataSize}";
}
