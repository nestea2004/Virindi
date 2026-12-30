using System.Net;
using System.Net.Sockets;
using AcClient.Core.Crypto;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;

namespace AcClient.Core.Tests;

/// <summary>
/// Drives <see cref="GameClient"/> through a full login against a tiny in-process stand-in for
/// ACE on localhost: handshake on two ports, encrypted checksums both ways, DAT check,
/// character select, entering the world, and chat in both directions.
/// </summary>
public class LoopbackServerTests
{
    private const uint ServerSeed = 0x11223344, ClientSeed = 0x55667788;
    private const ulong Cookie = 0x0102030405060708;
    private const ushort ClientId = 7;
    private const uint CharacterId = 0x50000001;

    [Fact]
    public async Task Client_logs_in_enters_world_and_chats()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var heard = new TaskCompletionSource<ChatLine>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Chat += line => heard.TrySetResult(line);

        var login = client.LoginAsync("127.0.0.1", server.Port, "tester", "test-password");

        // 1. LoginRequest arrives on the base port with a plain checksum.
        var (loginPacket, clientEndpoint) = await server.ReceiveAsync(server.Login);
        Assert.True(loginPacket.Header.Has(PacketFlags.LoginRequest));
        Assert.True(loginPacket.HasValidPlainChecksum);
        var r = new PacketReader(loginPacket.LoginPayload!);
        Assert.Equal("1802", r.ReadString16L());
        r.Skip(16);
        Assert.Equal("tester", r.ReadString16L());

        // 2. ConnectRequest back; the ConnectResponse must come to base port + 1.
        await server.SendConnectRequestAsync(clientEndpoint);
        var (connectResponse, _) = await server.ReceiveAsync(server.Connect);
        Assert.True(connectResponse.Header.Has(PacketFlags.ConnectResponse));
        Assert.Equal(Cookie, connectResponse.ConnectCookie);

        // 3. Character list, server name and the DAT interrogation, from the +1 port.
        await server.SendMessageAsync(clientEndpoint, Opcode.CharacterList, w =>
        {
            w.Write(0u).Write(1).Write(CharacterId).WriteString16L("Tester").Write(0u);
            w.Write(0u).Write(11u).WriteString16L("tester").Write(0u).Write(1u);
        });
        await server.SendMessageAsync(clientEndpoint, Opcode.ServerName, w => w.Write(3).Write(100).WriteString16L("Loopback"));
        await server.SendMessageAsync(clientEndpoint, Opcode.DddInterrogation, w => w.Write(1u).Write(1u).Write(1u).Write(2u).Write(0u).Write(1u));

        Assert.Equal(Opcode.DddInterrogationResponse, (await server.ReceiveMessageAsync()).Opcode);
        await server.SendMessageAsync(clientEndpoint, Opcode.DddEndDdd);

        var characters = await login.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Tester", characters.Characters.Single().Name);
        Assert.Equal("Loopback", client.Server?.Name);

        // 4. Enter the world.
        var enter = client.EnterWorldAsync(CharacterId);
        Assert.Equal(Opcode.CharacterEnterWorldRequest, (await server.ReceiveMessageAsync()).Opcode);
        await server.SendMessageAsync(clientEndpoint, Opcode.CharacterEnterWorldServerReady);

        var enterWorld = await server.ReceiveMessageAsync();
        Assert.Equal(Opcode.CharacterEnterWorld, enterWorld.Opcode);
        var er = enterWorld.Reader();
        Assert.Equal(CharacterId, er.ReadUInt32());
        Assert.Equal("tester", er.ReadString16L());

        await server.SendMessageAsync(clientEndpoint, Opcode.PlayerCreate, w => w.Write(CharacterId));
        Assert.Equal(CharacterId, await enter.WaitAsync(TimeSpan.FromSeconds(5)));

        var loginComplete = await server.ReceiveMessageAsync();
        Assert.Equal(Opcode.GameAction, loginComplete.Opcode);
        var lr = loginComplete.Reader();
        lr.ReadUInt32();
        Assert.Equal((uint)GameActionType.LoginComplete, lr.ReadUInt32());
        // Then it asks for the allegiance, which ACE doesn't push at login.
        var ask = (await server.ReceiveMessageAsync()).Reader();
        ask.ReadUInt32();
        Assert.Equal((uint)GameActionType.AllegianceUpdateRequest, ask.ReadUInt32());
        Assert.Equal(1u, ask.ReadUInt32()); // all a stock server reads
        Assert.Equal("XP64"u8.ToArray(), BitConverter.GetBytes(ask.ReadUInt32()));

        // 5. Chat both ways.
        await server.SendMessageAsync(clientEndpoint, Opcode.HearSpeech, w =>
            w.WriteString16L("hello there").WriteString16L("Asheron").Write(0x50000099u).Write((uint)ChatMessageType.Speech));
        var line = await heard.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Asheron", line.Sender);
        Assert.Equal("hello there", line.Text);

        client.Say("hi back");
        var talk = await server.ReceiveMessageAsync();
        var tr = talk.Reader();
        tr.ReadUInt32();
        Assert.Equal((uint)GameActionType.Talk, tr.ReadUInt32());
        Assert.Equal("hi back", tr.ReadString16L());

        Assert.Equal(ClientStage.InWorld, client.Stage);
    }

    [Fact]
    public async Task Large_messages_are_split_and_reassembled()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var heard = new TaskCompletionSource<ChatLine>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Chat += line => heard.TrySetResult(line);

        _ = client.LoginAsync("127.0.0.1", server.Port, "tester", "test-password");
        var (_, endpoint) = await server.ReceiveAsync(server.Login);
        await server.SendConnectRequestAsync(endpoint);
        await server.ReceiveAsync(server.Connect);

        string longText = new string('x', 1200); // three fragments
        await server.SendMessageAsync(endpoint, Opcode.ServerMessage,
            w => w.WriteString16L(longText).Write((uint)ChatMessageType.System), split: true);

        var line = await heard.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(longText, line.Text);
    }

    /// <summary>Just enough of an ACE server to exercise the client's transport.</summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly Isaac _serverKeys = new(ServerSeed);
        private readonly Isaac _clientKeys = new(ClientSeed);
        private uint _sequence = 1, _fragmentSequence;

        public FakeServer()
        {
            // Find a pair of adjacent free ports, as ACE binds port and port + 1.
            for (int attempt = 0; ; attempt++)
            {
                Login = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                Port = ((IPEndPoint)Login.Client.LocalEndPoint!).Port;
                try
                {
                    Connect = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port + 1));
                    return;
                }
                catch (SocketException) when (attempt < 20)
                {
                    Login.Dispose();
                }
            }
        }

        public UdpClient Login { get; private set; }
        public UdpClient Connect { get; private set; } = null!;
        public int Port { get; private set; }

        public async Task<(Packet, IPEndPoint)> ReceiveAsync(UdpClient socket)
        {
            var result = await socket.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
            return (Packet.Parse(result.Buffer), result.RemoteEndPoint);
        }

        /// <summary>
        /// Waits for the next client packet carrying a message, checking every checksum on the
        /// way: acks are plain; message packets must use the client's next ISAAC key, in order.
        /// </summary>
        public async Task<GameMessage> ReceiveMessageAsync()
        {
            while (true)
            {
                var (packet, _) = await ReceiveAsync(Login);
                Assert.Equal(ClientId, packet.Header.Id);
                if (packet.Header.Has(PacketFlags.EncryptedChecksum))
                    Assert.Equal(_clientKeys.Next(), packet.ChecksumKey);
                else
                    Assert.True(packet.HasValidPlainChecksum);

                if (packet.Fragments.Count > 0)
                    return GameMessage.FromBytes(packet.Fragments[0].Data, packet.Fragments[0].Queue);
            }
        }

        public Task SendConnectRequestAsync(IPEndPoint client)
        {
            var body = new PacketWriter()
                .Write(12345.0).Write(Cookie).Write((uint)ClientId).Write(ServerSeed).Write(ClientSeed).Write(0u);
            return SendRawAsync(Login, client, PacketFlags.ConnectRequest, 0, body.ToArray(), Array.Empty<Fragment>(), key: 0);
        }

        public Task SendMessageAsync(IPEndPoint client, Opcode opcode, Action<PacketWriter>? body = null, bool split = false)
        {
            var w = new PacketWriter();
            w.Write((uint)opcode);
            body?.Invoke(w);
            byte[] data = w.ToArray();

            uint fragmentSequence = ++_fragmentSequence;
            int size = split ? Fragment.MaxDataSize : data.Length;
            int count = (data.Length + size - 1) / size;
            var fragments = Enumerable.Range(0, count).Select(i => new Fragment
            {
                Sequence = fragmentSequence, Id = fragmentSequence, Count = (ushort)count, Index = (ushort)i, Queue = 9,
                Data = data.AsSpan(i * size, Math.Min(size, data.Length - i * size)).ToArray(),
            }).ToList();

            // Send the pieces in reverse to prove reassembly does not depend on arrival order.
            fragments.Reverse();
            return Task.WhenAll(fragments.Select(f =>
                SendRawAsync(Connect, client, PacketFlags.BlobFragments | PacketFlags.EncryptedChecksum, ++_sequence,
                    Array.Empty<byte>(), new[] { f }, _serverKeys.Next())));
        }

        private static async Task SendRawAsync(UdpClient socket, IPEndPoint to, PacketFlags flags, uint sequence,
            byte[] optional, IReadOnlyList<Fragment> fragments, uint key)
        {
            var w = new PacketWriter();
            w.Zeros(PacketHeader.Size).Write(optional);
            uint payload = Hash32.Calculate(optional);
            foreach (var f in fragments) payload += f.Write(w);

            var bytes = w.ToArray();
            var header = new PacketHeader { Sequence = sequence, Flags = flags, Id = 0x0B, DataSize = (ushort)(bytes.Length - PacketHeader.Size) };
            header.Checksum = header.Hash() + (payload ^ key);
            header.Write(bytes);
            await socket.SendAsync(bytes, to);
        }

        public void Dispose()
        {
            Login.Dispose();
            Connect.Dispose();
        }
    }
}
