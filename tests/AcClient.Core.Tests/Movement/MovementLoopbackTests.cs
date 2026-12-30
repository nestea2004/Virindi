using System.Net;
using System.Net.Sockets;
using System.Numerics;
using AcClient.Core.Crypto;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Movement;

/// <summary>
/// Movement through a real <see cref="GameClient"/> against an in-process fake server: sequence
/// echoing, motion updates, teleports and health queries.
/// </summary>
public class MovementLoopbackTests
{
    private const uint ServerSeed = 0x11223344, ClientSeed = 0x55667788;
    private const ulong Cookie = 0x0102030405060708;
    private const ushort ClientId = 7;
    private const uint CharacterId = 0x50000001;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static readonly Position Spot = new(0xA9B40017, new Vector3(84.5f, 36.25f, 94f), new Quaternion(0, 0, 0, 1));

    [Fact]
    public async Task Movement_echoes_sequences_tracks_motion_and_survives_a_teleport()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);

        // The player's ObjectCreate carries the physics timestamps.
        var added = Signal<WorldObject>(h => client.ObjectAdded += h);
        await server.SendMessageAsync(endpoint, MovementMessageTests.ObjectCreate(CharacterId, Spot,
            new ushort[] { 10, 11, 12, 13, 14, 15, 16, 17, 18 }, withMotion: false));
        await added.WaitAsync(Wait);
        Assert.Equal(new MotionSequences(18, 15, 14, 16), client.PlayerSequences);
        Assert.Equal(MotionState.Idle, client.Motions[CharacterId]);

        client.SendAutonomousPosition(Spot);
        var auto = (await server.ReceiveMessageAsync()).Reader();
        auto.ReadUInt32();
        Assert.Equal((uint)GameActionType.AutonomousPosition, auto.ReadUInt32());
        auto.Skip(32);
        Assert.Equal(18, auto.ReadUInt16());
        Assert.Equal(15, auto.ReadUInt16());
        Assert.Equal(14, auto.ReadUInt16());
        Assert.Equal(16, auto.ReadUInt16());

        // The server's motion for the player: running, with a new server-control stamp.
        var motion = Signal<(uint, MotionState)>(h => client.ObjectMotionChanged += (g, s) => h((g, s)));
        await server.SendMessageAsync(endpoint, Opcode.UpdateMotion, w =>
        {
            w.Write(CharacterId).Write((ushort)18).Write((ushort)1).Write((ushort)20).Write((byte)0).Align();
            w.Write((byte)0).Write((byte)0).Write((ushort)0x3D).Write(0x2u | 0x4).Write((ushort)0x7).Write(2.4f).Align();
        });
        var (guid, state) = await motion.WaitAsync(Wait);
        Assert.Equal(CharacterId, guid);
        Assert.Equal(MotionCommands.RunForward, state.ForwardCommand);
        Assert.Equal(2.4f, state.ForwardSpeed);
        Assert.Equal(20, client.PlayerSequences.ServerControl);

        // Teleport: movement is held back until the arrival UpdatePosition, which is answered
        // with LoginComplete (the server's "left portal space").
        var started = Signal<bool>(h => client.PlayerTeleportStarted += () => h(true));
        await server.SendMessageAsync(endpoint, Opcode.PlayerTeleport, w => w.Write((ushort)30).Write((ushort)0));
        await started.WaitAsync(Wait);
        Assert.True(client.IsTeleporting);
        client.SendMoveToState(new RawMotionState { ForwardCommand = MotionCommands.WalkForward }, Spot); // dropped

        var ended = Signal<Position>(h => client.PlayerTeleportEnded += h);
        await server.SendMessageAsync(endpoint, Opcode.UpdatePosition, w =>
        {
            w.Write(CharacterId).Write(0x8u | 0x10 | 0x20);
            w.Write(0x7D640013u).Write(10f).Write(20f).Write(30f).Write(1f);
            w.Write((ushort)19).Write((ushort)2).Write((ushort)31).Write((ushort)17);
        });
        var arrived = await ended.WaitAsync(Wait);
        Assert.Equal(0x7D640013u, arrived.Cell);

        var complete = (await server.ReceiveMessageAsync()).Reader();
        complete.ReadUInt32();
        Assert.Equal((uint)GameActionType.LoginComplete, complete.ReadUInt32());
        Assert.False(client.IsTeleporting);
        Assert.Equal(new MotionSequences(19, 20, 31, 17), client.PlayerSequences);

        client.SendMoveToState(new RawMotionState { CurrentHoldKey = HoldKey.Run, ForwardCommand = MotionCommands.WalkForward }, arrived);
        var move = (await server.ReceiveMessageAsync()).Reader();
        move.ReadUInt32();
        Assert.Equal((uint)GameActionType.MoveToState, move.ReadUInt32());
    }

    [Fact]
    public async Task A_position_from_before_a_teleport_does_not_end_it()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);
        await server.SendMessageAsync(endpoint, MovementMessageTests.ObjectCreate(CharacterId, Spot,
            new ushort[] { 10, 11, 12, 13, 14, 15, 16, 17, 18 }, withMotion: false));
        await server.SendMessageAsync(endpoint, Landing(cell: 0xA9B40018, position: 11, teleport: 14, force: 16));
        await server.SendMessageAsync(endpoint, Opcode.PlayerTeleport, w => w.Write((ushort)15).Write((ushort)0));

        // Late: sent before the teleport, or before the last forced move.
        int ends = 0;
        client.PlayerTeleportEnded += _ => ends++;
        await server.SendMessageAsync(endpoint, Landing(cell: 0xA9B40019, position: 12, teleport: 14, force: 16));
        await server.SendMessageAsync(endpoint, Landing(cell: 0xA9B4001A, position: 12, teleport: 15, force: 15));
        await SettleAsync(server, client, endpoint);
        Assert.True(client.IsTeleporting);
        Assert.Equal(0, ends);
        Assert.Equal(0xA9B40018u, client.Player!.Position!.Value.Cell);
        Assert.Equal(new MotionSequences(18, 15, 15, 16), client.PlayerSequences);

        await server.SendMessageAsync(endpoint, Landing(cell: 0x7D640013, position: 13, teleport: 15, force: 16));
        // Overtaken by the one that landed us.
        await server.SendMessageAsync(endpoint, Landing(cell: 0x7D640014, position: 12, teleport: 15, force: 16));
        await SettleAsync(server, client, endpoint);
        Assert.False(client.IsTeleporting);
        Assert.Equal(1, ends);
        Assert.Equal(0x7D640013u, client.Player!.Position!.Value.Cell);
    }

    [Fact]
    public async Task Lost_and_reordered_packets_are_delivered_in_order()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);
        var heard = new System.Collections.Concurrent.ConcurrentQueue<string>();
        client.Chat += line => heard.Enqueue(line.Text);

        var packets = Enumerable.Range(0, 6).Select(i => server.Prepare(Speech($"{i}"))).ToArray();
        await server.SendAsync(endpoint, packets[1]); // swapped with 0
        await server.SendAsync(endpoint, packets[0]);
        await server.SendAsync(endpoint, packets[1]); // a second copy
        await server.SendAsync(endpoint, packets[3]); // 2 is damaged on the way, 4 is lost
        var damaged = (byte[])packets[2].Bytes.Clone();
        damaged[^1] ^= 0x40;
        await server.SendAsync(endpoint, (packets[2].Sequence, damaged));
        await server.SendAsync(endpoint, packets[5]);

        var asked = await server.ReceiveRequestAsync();
        Assert.Equal([packets[2].Sequence, packets[4].Sequence], asked);
        Assert.Equal(["0", "1"], heard);

        await server.SendAsync(endpoint, packets[2]);
        await server.RejectAsync(endpoint, packets[4].Sequence);
        await SettleAsync(server, client, endpoint);
        Assert.Equal(["0", "1", "2", "3", "5"], heard.Where(t => t != "settled"));
    }

    [Fact]
    public async Task A_forged_disconnect_is_ignored()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);
        await server.SendForgedDisconnectAsync(endpoint);
        await SettleAsync(server, client, endpoint);
        Assert.Equal(ClientStage.InWorld, client.Stage);
    }

    [Fact]
    public async Task Objects_can_be_read_while_the_server_changes_them()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _ = client.Objects.Values.ToList();
                foreach (var (_, o) in client.Objects) _ = o.Position;
            }
        });
        for (uint i = 0; i < 1500; i++)
        {
            await server.SendMessageAsync(endpoint, MovementMessageTests.ObjectCreate(0x80000000 + i, Spot, new ushort[9], withMotion: false));
            if (i % 100 == 99) await SettleAsync(server, client, endpoint);
        }
        stop.Cancel();
        await reader.WaitAsync(Wait);
        Assert.Equal(1500, client.Objects.Count);
    }

    private static GameMessage Landing(uint cell, ushort position, ushort teleport, ushort force)
    {
        var w = new PacketWriter();
        w.Write(CharacterId).Write(0x8u | 0x10 | 0x20);
        w.Write(cell).Write(10f).Write(20f).Write(30f).Write(1f);
        w.Write((ushort)18).Write(position).Write(teleport).Write(force);
        return new GameMessage(Opcode.UpdatePosition, w.ToArray());
    }

    private static GameMessage Speech(string text)
    {
        var w = new PacketWriter();
        w.WriteString16L(text).WriteString16L("Asheron").Write(0x50000099u).Write((uint)ChatMessageType.Speech);
        return new GameMessage(Opcode.HearSpeech, w.ToArray());
    }

    /// <summary>Returns once the client has dealt with everything sent so far.</summary>
    private static async Task SettleAsync(FakeServer server, GameClient client, IPEndPoint endpoint)
    {
        var done = Signal<bool>(h => client.Chat += line => { if (line.Text == "settled") h(true); });
        await server.SendMessageAsync(endpoint, Speech("settled"));
        await done.WaitAsync(Wait);
    }

    [Fact]
    public async Task Health_queries_are_sent_and_answered()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);

        client.QueryHealth(0x80000123);
        var query = (await server.ReceiveMessageAsync()).Reader();
        query.ReadUInt32();
        Assert.Equal((uint)GameActionType.QueryHealth, query.ReadUInt32());
        Assert.Equal(0x80000123u, query.ReadUInt32());

        var health = Signal<(uint, float)>(h => client.HealthUpdated += (g, f) => h((g, f)));
        await server.SendMessageAsync(endpoint, Opcode.GameEvent, w =>
            w.Write(CharacterId).Write(1u).Write((uint)GameEventType.UpdateHealth).Write(0x80000123u).Write(0.25f));
        Assert.Equal((0x80000123u, 0.25f), await health.WaitAsync(Wait));
    }

    private static Task<T> Signal<T>(Action<Action<T>> subscribe)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        subscribe(v => tcs.TrySetResult(v));
        return tcs.Task;
    }

    /// <summary>Handshake, character list, DAT check and world entry, as briefly as the client allows.</summary>
    private static async Task<IPEndPoint> EnterWorldAsync(FakeServer server, GameClient client)
    {
        var login = client.LoginAsync("127.0.0.1", server.Port, "tester", "test-password");
        var (_, endpoint) = await server.ReceiveAsync(server.Login);
        await server.SendConnectRequestAsync(endpoint);
        await server.ReceiveAsync(server.Connect);

        await server.SendMessageAsync(endpoint, Opcode.CharacterList, w =>
        {
            w.Write(0u).Write(1).Write(CharacterId).WriteString16L("Tester").Write(0u);
            w.Write(0u).Write(11u).WriteString16L("tester").Write(0u).Write(1u);
        });
        await server.SendMessageAsync(endpoint, Opcode.DddInterrogation, w => w.Write(1u).Write(1u).Write(1u).Write(2u).Write(0u).Write(1u));
        Assert.Equal(Opcode.DddInterrogationResponse, (await server.ReceiveMessageAsync()).Opcode);
        await server.SendMessageAsync(endpoint, Opcode.DddEndDdd);
        await login.WaitAsync(Wait);

        var enter = client.EnterWorldAsync(CharacterId);
        Assert.Equal(Opcode.CharacterEnterWorldRequest, (await server.ReceiveMessageAsync()).Opcode);
        await server.SendMessageAsync(endpoint, Opcode.CharacterEnterWorldServerReady);
        Assert.Equal(Opcode.CharacterEnterWorld, (await server.ReceiveMessageAsync()).Opcode);
        await server.SendMessageAsync(endpoint, Opcode.PlayerCreate, w => w.Write(CharacterId));
        await enter.WaitAsync(Wait);
        Assert.Equal(Opcode.GameAction, (await server.ReceiveMessageAsync()).Opcode); // LoginComplete
        Assert.Equal(Opcode.GameAction, (await server.ReceiveMessageAsync()).Opcode); // AllegianceUpdateRequest
        return endpoint;
    }

    /// <summary>The fake ACE from <see cref="LoopbackServerTests"/>, trimmed to what these tests need.</summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly Isaac _serverKeys = new(ServerSeed);
        private readonly Isaac _clientKeys = new(ClientSeed);
        private uint _sequence = 1, _fragmentSequence;

        public FakeServer()
        {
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
            var result = await socket.ReceiveAsync().WaitAsync(Wait);
            return (Packet.Parse(result.Buffer), result.RemoteEndPoint);
        }

        public async Task<GameMessage> ReceiveMessageAsync()
        {
            while (true)
            {
                var (packet, _) = await ReceiveAsync(Login);
                if (packet.Header.Has(PacketFlags.EncryptedChecksum))
                    Assert.Equal(_clientKeys.Next(), packet.ChecksumKey);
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

        public Task SendMessageAsync(IPEndPoint client, Opcode opcode, Action<PacketWriter>? body = null)
        {
            var w = new PacketWriter();
            body?.Invoke(w);
            return SendMessageAsync(client, new GameMessage(opcode, w.ToArray()));
        }

        public Task SendMessageAsync(IPEndPoint client, GameMessage message)
        {
            uint fragmentSequence = ++_fragmentSequence;
            var fragment = new Fragment
            {
                Sequence = fragmentSequence, Id = fragmentSequence, Count = 1, Index = 0, Queue = 9, Data = message.ToBytes(),
            };
            return SendRawAsync(Connect, client, PacketFlags.BlobFragments | PacketFlags.EncryptedChecksum, ++_sequence,
                Array.Empty<byte>(), new[] { fragment }, _serverKeys.Next());
        }

        /// <summary>The next packet, ready to send whenever the test likes.</summary>
        public (uint Sequence, byte[] Bytes) Prepare(GameMessage message)
        {
            uint n = ++_fragmentSequence;
            var fragment = new Fragment { Sequence = n, Id = n, Count = 1, Index = 0, Queue = 9, Data = message.ToBytes() };
            return (++_sequence, Raw(PacketFlags.BlobFragments | PacketFlags.EncryptedChecksum, _sequence, [], [fragment], _serverKeys.Next()));
        }

        public async Task SendAsync(IPEndPoint client, (uint Sequence, byte[] Bytes) packet) => await Connect.SendAsync(packet.Bytes, client);

        /// <summary>Tells the client a packet is gone, as ACE does: a plain packet with a number of its own.</summary>
        public Task RejectAsync(IPEndPoint client, params uint[] sequences)
        {
            var body = new PacketWriter().Write((uint)sequences.Length);
            foreach (uint s in sequences) body.Write(s);
            return SendRawAsync(Connect, client, PacketFlags.RejectRetransmit, ++_sequence, body.ToArray(), [], key: 0);
        }

        public Task SendForgedDisconnectAsync(IPEndPoint client) =>
            SendRawAsync(Connect, client, PacketFlags.Disconnect, _sequence + 1, [], [], key: 0xBAD);

        /// <summary>The sequence numbers in the client's next request for lost packets.</summary>
        public async Task<List<uint>> ReceiveRequestAsync()
        {
            while (true)
            {
                var (packet, _) = await ReceiveAsync(Login);
                if (packet.Header.Has(PacketFlags.RequestRetransmit)) return packet.RetransmitRequests;
            }
        }

        private static async Task SendRawAsync(UdpClient socket, IPEndPoint to, PacketFlags flags, uint sequence,
            byte[] optional, IReadOnlyList<Fragment> fragments, uint key) =>
            await socket.SendAsync(Raw(flags, sequence, optional, fragments, key), to);

        private static byte[] Raw(PacketFlags flags, uint sequence, byte[] optional, IReadOnlyList<Fragment> fragments, uint key)
        {
            var w = new PacketWriter();
            w.Zeros(PacketHeader.Size).Write(optional);
            uint payload = Hash32.Calculate(optional);
            foreach (var f in fragments) payload += f.Write(w);

            var bytes = w.ToArray();
            var header = new PacketHeader { Sequence = sequence, Flags = flags, Id = 0x0B, DataSize = (ushort)(bytes.Length - PacketHeader.Size) };
            header.Checksum = header.Hash() + (payload ^ key);
            header.Write(bytes);
            return bytes;
        }

        public void Dispose()
        {
            Login.Dispose();
            Connect.Dispose();
        }
    }
}
