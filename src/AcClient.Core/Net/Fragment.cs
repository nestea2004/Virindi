using System.Buffers.Binary;
using AcClient.Core.Crypto;

namespace AcClient.Core.Net;

/// <summary>
/// A piece of a game message. Messages larger than <see cref="MaxDataSize"/> are split into
/// several fragments sharing an <see cref="Id"/>, numbered by <see cref="Index"/> of <see cref="Count"/>.
/// </summary>
public sealed class Fragment
{
    public const int HeaderSize = 16;
    public const int MaxSize = 464;
    public const int MaxDataSize = MaxSize - HeaderSize;

    public uint Sequence { get; init; }
    public uint Id { get; init; }
    public ushort Count { get; init; }
    public ushort Index { get; init; }
    public ushort Queue { get; init; }
    public required byte[] Data { get; init; }

    public int WireSize => HeaderSize + Data.Length;

    public static Fragment Read(ref PacketReader reader)
    {
        uint sequence = reader.ReadUInt32();
        uint id = reader.ReadUInt32();
        ushort count = reader.ReadUInt16();
        ushort size = reader.ReadUInt16();
        ushort index = reader.ReadUInt16();
        ushort queue = reader.ReadUInt16();

        if (size < HeaderSize || size > MaxSize)
            throw new InvalidDataException($"Fragment size {size} out of range.");

        int dataLength = Math.Min(size - HeaderSize, reader.Remaining);
        return new Fragment
        {
            Sequence = sequence, Id = id, Count = count, Index = index, Queue = queue,
            Data = reader.ReadBytes(dataLength).ToArray(),
        };
    }

    /// <summary>Writes the fragment and returns its contribution to the packet checksum.</summary>
    public uint Write(PacketWriter writer)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, Sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], Id);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..], Count);
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..], (ushort)WireSize);
        BinaryPrimitives.WriteUInt16LittleEndian(header[12..], Index);
        BinaryPrimitives.WriteUInt16LittleEndian(header[14..], Queue);
        writer.Write(header).Write(Data);
        return Hash32.Calculate(header) + Hash32.Calculate(Data);
    }

    public uint Hash()
    {
        var w = new PacketWriter(WireSize);
        return Write(w);
    }
}
