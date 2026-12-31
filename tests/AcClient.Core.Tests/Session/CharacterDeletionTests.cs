using System.Net;
using System.Net.Sockets;
using AcClient.Core.Crypto;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;

namespace AcClient.Core.Tests.Session;

/// <summary>Deleting and restoring from character select, against a stand-in that answers as ACE's CharacterHandler does.</summary>
[Collection("Stand-in server")] // in turn: side by side they can land on each other's ports
public class CharacterDeletionTests
{
    private const uint First = 0x50000001, Second = 0x50000002, Third = 0x50000003;

    [Fact]
    public async Task Delete_names_the_slot_and_finishes_with_the_new_list()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        await server.LogInAsync(client);

        var deleting = client.DeleteCharacterAsync(Second);
        var ask = await server.ReceiveMessageAsync();
        Assert.Equal(0xF655u, (uint)ask.Opcode);
        var r = ask.Reader();
        Assert.Equal("tester", r.ReadString16L());
        Assert.Equal(1u, r.ReadUInt32()); // the second in the list
        Assert.Equal(0, r.Remaining);

        await server.SendAsync(Opcode.CharacterDelete);
        await Task.Delay(100);
        Assert.False(deleting.IsCompleted); // accepted, not done yet
        await server.SendListAsync(0, 1, 0);

        Assert.True((await deleting).Ok);
        Assert.Equal([false, true, false], client.Characters!.Characters.Select(c => c.PendingDeletion));
        Assert.Equal(ClientStage.CharacterSelect, client.Stage);
    }

    [Fact]
    public async Task Restore_sends_the_guid_and_makes_the_character_playable()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        await server.LogInAsync(client, pendingThird: 1);

        var restoring = client.RestoreCharacterAsync(Third);
        var ask = await server.ReceiveMessageAsync();
        Assert.Equal(0xF7D9u, (uint)ask.Opcode);
        var r = ask.Reader();
        Assert.Equal(Third, r.ReadUInt32());
        Assert.Equal(0, r.Remaining);
        await server.SendAsync(CharacterCreation.ResponseOpcode, w => w.Write(1u).Write(Third).WriteString16L("Three").Write(0u));

        Assert.True((await restoring).Ok);
        Assert.Equal(3, client.Characters!.Characters.Count); // not added again, as a created one would be
        Assert.False(client.Characters.Characters[2].PendingDeletion);
    }

    [Theory]
    [InlineData(0x06u)]
    [InlineData(0x15u)]
    public async Task A_refused_delete_leaves_the_connection_usable(uint error)
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        await server.LogInAsync(client);

        var deleting = client.DeleteCharacterAsync(First);
        await server.ReceiveMessageAsync();
        await server.SendAsync(Opcode.CharacterError, w => w.Write(error));
        Assert.False((await deleting).Ok);
        Assert.DoesNotContain(client.Characters!.Characters, c => c.PendingDeletion);

        var again = client.DeleteCharacterAsync(First);
        Assert.Equal(Opcode.CharacterDelete, (await server.ReceiveMessageAsync()).Opcode);
        await server.SendListAsync(1, 0, 0);
        Assert.True((await again).Ok);
    }

    [Fact]
    public async Task A_refused_restore_says_why()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        await server.LogInAsync(client, pendingThird: 1);

        var late = client.RestoreCharacterAsync(Third);
        await server.ReceiveMessageAsync();
        await server.SendAsync(Opcode.CharacterError, w => w.Write(0x0Fu));
        Assert.Contains("too late", (await late).Problem);

        var taken = client.RestoreCharacterAsync(Third);
        await server.ReceiveMessageAsync();
        await server.SendAsync(CharacterCreation.ResponseOpcode, w => w.Write(3u));
        Assert.Contains("taken its name", (await taken).Problem);
        Assert.True(client.Characters!.Characters[2].PendingDeletion);
    }

    [Fact]
    public async Task An_unknown_character_is_never_sent()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        await server.LogInAsync(client);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await client.DeleteCharacterAsync(0x50000099));
    }

    internal sealed class FakeServer : IDisposable
    {
        private readonly Isaac _keys = new(0x11223344);
        private readonly UdpClient _login, _connect;
        private readonly int _port;
        private IPEndPoint _client = null!;
        private uint _sequence = 1, _fragments;

        public FakeServer()
        {
            for (int attempt = 0; ; attempt++)
            {
                _login = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                _port = ((IPEndPoint)_login.Client.LocalEndPoint!).Port;
                try { _connect = new UdpClient(new IPEndPoint(IPAddress.Loopback, _port + 1)); return; }
                catch (SocketException) when (attempt < 20) { _login.Dispose(); }
            }
        }

        public async Task LogInAsync(GameClient client, uint pendingThird = 0)
        {
            var login = client.LoginAsync("127.0.0.1", _port, "tester", "test-password");
            _client = (await _login.ReceiveAsync().WaitAsync(Wait)).RemoteEndPoint;
            var body = new PacketWriter().Write(12345.0).Write(0x0102030405060708ul).Write(7u).Write(0x11223344u).Write(0x55667788u).Write(0u);
            await SendRawAsync(_login, PacketFlags.ConnectRequest, 0, body.ToArray(), [], 0);
            await _connect.ReceiveAsync().WaitAsync(Wait);
            await SendListAsync(0, 0, pendingThird);
            await SendAsync(Opcode.DddInterrogation, w => w.Write(1u).Write(1u).Write(1u).Write(2u).Write(0u).Write(1u));
            await ReceiveMessageAsync();
            await SendAsync(Opcode.DddEndDdd);
            await login.WaitAsync(Wait);
        }

        public Task SendListAsync(uint first, uint second, uint third) => SendAsync(Opcode.CharacterList, w =>
        {
            w.Write(0u).Write(3);
            w.Write(First).WriteString16L("One").Write(first);
            w.Write(Second).WriteString16L("Two").Write(second);
            w.Write(Third).WriteString16L("Three").Write(third);
            w.Write(0u).Write(11u).WriteString16L("tester").Write(0u).Write(1u);
        });

        public async Task<GameMessage> ReceiveMessageAsync()
        {
            while (true)
            {
                var packet = Packet.Parse((await _login.ReceiveAsync().WaitAsync(Wait)).Buffer);
                if (packet.Fragments.Count > 0) return GameMessage.FromBytes(packet.Fragments[0].Data, packet.Fragments[0].Queue);
            }
        }

        public Task SendAsync(Opcode opcode, Action<PacketWriter>? body = null)
        {
            var w = new PacketWriter();
            w.Write((uint)opcode);
            body?.Invoke(w);
            uint id = ++_fragments;
            var fragment = new Fragment { Sequence = id, Id = id, Count = 1, Index = 0, Queue = 9, Data = w.ToArray() };
            return SendRawAsync(_connect, PacketFlags.BlobFragments | PacketFlags.EncryptedChecksum, ++_sequence, [], [fragment], _keys.Next());
        }

        private async Task SendRawAsync(UdpClient socket, PacketFlags flags, uint sequence, byte[] optional, Fragment[] fragments, uint key)
        {
            var w = new PacketWriter();
            w.Zeros(PacketHeader.Size).Write(optional);
            uint payload = Hash32.Calculate(optional);
            foreach (var f in fragments) payload += f.Write(w);
            var bytes = w.ToArray();
            var header = new PacketHeader { Sequence = sequence, Flags = flags, Id = 0x0B, DataSize = (ushort)(bytes.Length - PacketHeader.Size) };
            header.Checksum = header.Hash() + (payload ^ key);
            header.Write(bytes);
            await socket.SendAsync(bytes, _client);
        }

        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

        public void Dispose() { _login.Dispose(); _connect.Dispose(); }
    }
}
