using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.Tests;

public class WireFormatTests
{
    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abc")]
    [InlineData("Holtburg")]
    public void String16L_is_padded_to_four_bytes_and_round_trips(string value)
    {
        var w = new PacketWriter();
        w.WriteString16L(value);
        Assert.Equal(0, w.Length % 4);

        var r = new PacketReader(w.Span);
        Assert.Equal(value, r.ReadString16L());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void String32L_carries_a_packed_length_prefix()
    {
        var w = new PacketWriter();
        w.WriteString32L("secret");
        var bytes = w.ToArray();

        Assert.Equal(7u, BitConverter.ToUInt32(bytes, 0)); // packed byte + 6 chars
        Assert.Equal(6, bytes[4]);
        Assert.Equal("secret", System.Text.Encoding.ASCII.GetString(bytes, 5, 6));

        var r = new PacketReader(bytes);
        Assert.Equal("secret", r.ReadString32L());
    }

    [Fact]
    public void Plain_packet_checksum_verifies_after_round_trip()
    {
        var packet = new Packet { Header = { Sequence = 5, Flags = PacketFlags.AckSequence, Id = 3 }, AckSequence = 42 };
        var parsed = Packet.Parse(packet.Serialize());

        Assert.True(parsed.HasValidPlainChecksum);
        Assert.Equal(42u, parsed.AckSequence);
        Assert.Equal(5u, parsed.Header.Sequence);
    }

    [Fact]
    public void Encrypted_checksum_recovers_the_key()
    {
        var packet = new Packet { Header = { Sequence = 9, Flags = PacketFlags.BlobFragments | PacketFlags.EncryptedChecksum } };
        packet.Fragments.Add(new Fragment { Sequence = 1, Id = 0x80000000, Count = 1, Queue = 9, Data = new byte[] { 0xC8, 0xF7, 0, 0 } });

        var parsed = Packet.Parse(packet.Serialize(checksumKey: 0xCAFEBABE));

        Assert.Equal(0xCAFEBABEu, parsed.ChecksumKey);
        Assert.Single(parsed.Fragments);
        Assert.Equal((uint)Opcode.CharacterEnterWorldRequest, BitConverter.ToUInt32(parsed.Fragments[0].Data));
    }

    [Fact]
    public void Login_request_matches_the_layout_ace_reads()
    {
        var body = ClientMessages.LoginRequest("tester", "pw", timestamp: 1234);
        var r = new PacketReader(body);

        Assert.Equal("1802", r.ReadString16L());
        uint rest = r.ReadUInt32();
        Assert.Equal((uint)r.Remaining, rest);
        Assert.Equal(2u, r.ReadUInt32());       // NetAuthType.AccountPassword
        Assert.Equal(0u, r.ReadUInt32());       // auth flags
        Assert.Equal(1234u, r.ReadUInt32());    // timestamp
        Assert.Equal("tester", r.ReadString16L());
        Assert.Equal("", r.ReadString16L());
        Assert.Equal("pw", r.ReadString32L());
    }

    [Fact]
    public void Character_list_parses()
    {
        var w = new PacketWriter();
        w.Write(0u).Write(2);
        w.Write(0x50000001u).WriteString16L("Alpha").Write(0u);
        w.Write(0x50000002u).WriteString16L("+Beta").Write(3600u);
        w.Write(0u).Write(11u).WriteString16L("acct").Write(1u).Write(1u);

        var list = ServerMessages.ReadCharacterList(new GameMessage(Opcode.CharacterList, w.ToArray()));

        Assert.Equal(2, list.Characters.Count);
        Assert.Equal("Alpha", list.Characters[0].Name);
        Assert.True(list.Characters[1].PendingDeletion);
        Assert.Equal(11u, list.SlotCount);
        Assert.Equal("acct", list.Account);
        Assert.True(list.UseTurbineChat);
    }
}
