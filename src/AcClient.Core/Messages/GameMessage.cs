using AcClient.Core.Net;

namespace AcClient.Core.Messages;

/// <summary>A reassembled game message: an opcode and the bytes after it.</summary>
public sealed class GameMessage
{
    public GameMessage(Opcode opcode, byte[] payload, MessageQueue queue = MessageQueue.UI)
    {
        Opcode = opcode;
        Payload = payload;
        Queue = queue;
    }

    public Opcode Opcode { get; }
    public byte[] Payload { get; }
    public MessageQueue Queue { get; }

    public PacketReader Reader() => new(Payload);

    /// <summary>The full wire form: opcode followed by payload.</summary>
    public byte[] ToBytes()
    {
        var w = new PacketWriter(4 + Payload.Length);
        w.Write((uint)Opcode).Write(Payload);
        return w.ToArray();
    }

    public static GameMessage FromBytes(byte[] data, ushort queue)
    {
        var r = new PacketReader(data);
        var opcode = (Opcode)r.ReadUInt32();
        return new GameMessage(opcode, r.Rest.ToArray(), (MessageQueue)queue);
    }

    public override string ToString() =>
        $"{(Enum.IsDefined(Opcode) ? Opcode.ToString() : "0x" + ((uint)Opcode).ToString("X4"))} ({Payload.Length} bytes)";
}
