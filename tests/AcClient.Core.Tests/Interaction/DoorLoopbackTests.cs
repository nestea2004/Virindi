using System.Net;
using System.Net.Sockets;
using AcClient.Core.Crypto;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.Interaction;

/// <summary>
/// A door through a real <see cref="GameClient"/> against an in-process fake ACE: the client
/// uses it, the server swings it open (UpdateMotion On, SetState Ethereal), refuses a locked
/// one, and answers a key with an error and then an unlock.
/// </summary>
public class DoorLoopbackTests
{
    private const uint ServerSeed = 0x11223344, ClientSeed = 0x55667788;
    private const ulong Cookie = 0x0102030405060708;
    private const ushort ClientId = 7;
    private const uint CharacterId = 0x50000001, DoorGuid = 0x7A9B4001, KeyGuid = 0x80000042;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Door_opens_refuses_when_locked_and_unlocks_with_a_key()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);

        var added = Signal<WorldObject>(h => client.ObjectAdded += h);
        await server.SendMessageAsync(endpoint, InteractionMessageTests.DoorCreate(DoorGuid, "Door", open: false));
        var door = await added.WaitAsync(Wait);
        Assert.False(door.IsEthereal);
        Assert.Equal(DoorState.Closed, Interactions.GetDoorState(door, client.Motions[DoorGuid]));

        // Use: the action carries the door's guid.
        client.Use(DoorGuid);
        var use = (await server.ReceiveMessageAsync()).Reader();
        use.ReadUInt32();
        Assert.Equal((uint)GameActionType.Use, use.ReadUInt32());
        Assert.Equal(DoorGuid, use.ReadUInt32());

        // ACE opens it: motion On, then the physics state with Ethereal, then UseDone.
        var moved = Signal<MotionState>(h => client.ObjectMotionChanged += (g, s) => { if (g == DoorGuid) h(s); });
        await server.SendMessageAsync(endpoint, Opcode.UpdateMotion, w =>
        {
            w.Write(DoorGuid).Write((ushort)1).Write((ushort)2).Write((ushort)0).Write((byte)0).Align();
            w.Write((byte)0).Write((byte)0).Write((ushort)0x3D).Write(0x2u).Write((ushort)0x000B).Align();
        });
        Assert.Equal(Interactions.DoorOpenMotion, (await moved.WaitAsync(Wait)).ForwardCommand);

        var state = Signal<WorldObject>(h => client.ObjectStateChanged += h);
        await server.SendMessageAsync(endpoint, Opcode.SetState, w => w.Write(DoorGuid).Write(0x1u | 0x4 | 0x10000).Write((ushort)1).Write((ushort)1));
        Assert.True((await state.WaitAsync(Wait)).IsEthereal);
        Assert.Equal(DoorState.Open, Interactions.GetDoorState(door, client.Motions[DoorGuid]));

        var done = Signal<uint>(h => client.UseDone += h);
        await server.SendMessageAsync(endpoint, Opcode.GameEvent, w => w.Write(CharacterId).Write(1u).Write((uint)GameEventType.UseDone).Write(0u));
        Assert.Equal(0u, await done.WaitAsync(Wait));

        // A locked door: ACE says so in a transient string; the client remembers.
        client.Use(DoorGuid);
        await server.ReceiveMessageAsync();
        var locked = Signal<WorldObject>(h => client.ObjectStateChanged += h);
        await server.SendMessageAsync(endpoint, Opcode.GameEvent, w =>
            w.Write(CharacterId).Write(2u).Write((uint)GameEventType.CommunicationTransientString).WriteString16L("The Door is locked!"));
        Assert.True((await locked.WaitAsync(Wait)).IsLocked);

        // A key that does not fit: UseDone with KeyDoesntFitThisLock, shown as chat.
        client.UseWithTarget(KeyGuid, DoorGuid);
        var keyUse = (await server.ReceiveMessageAsync()).Reader();
        keyUse.ReadUInt32();
        Assert.Equal((uint)GameActionType.UseWithTarget, keyUse.ReadUInt32());
        Assert.Equal(KeyGuid, keyUse.ReadUInt32());
        Assert.Equal(DoorGuid, keyUse.ReadUInt32());

        var said = Signal<ChatLine>(h => client.Chat += h);
        var failed = Signal<uint>(h => client.UseDone += h);
        await server.SendMessageAsync(endpoint, Opcode.GameEvent, w => w.Write(CharacterId).Write(3u).Write((uint)GameEventType.UseDone).Write(0x04B2u));
        Assert.Equal(0x04B2u, await failed.WaitAsync(Wait));
        Assert.Equal("The key doesn't fit this lock.", (await said.WaitAsync(Wait)).Text);

        // The right key: the Locked property goes false.
        var unlocked = Signal<WorldObject>(h => client.ObjectStateChanged += h);
        await server.SendMessageAsync(endpoint, Opcode.PublicUpdatePropertyBool, w => w.Write((byte)1).Write(DoorGuid).Write(3u).Write(0u));
        Assert.False((await unlocked.WaitAsync(Wait)).IsLocked);
    }

    [Fact]
    public async Task An_object_described_anew_changes_in_place()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        var endpoint = await EnterWorldAsync(server, client);
        var added = Signal<WorldObject>(h => client.ObjectAdded += h);
        await server.SendMessageAsync(endpoint, InteractionMessageTests.DoorCreate(DoorGuid, "Coalesced Aetheria", open: false));
        var thing = await added.WaitAsync(Wait);

        // UpdateObject carries the same description as ObjectCreate.
        var changed = Signal<WorldObject>(h => client.ObjectStateChanged += h);
        await server.SendMessageAsync(endpoint, new GameMessage(Opcode.UpdateObject, InteractionMessageTests.DoorCreate(DoorGuid, "Aetheria", open: false).Payload));
        Assert.Same(thing, await changed.WaitAsync(Wait));
        Assert.Equal("Aetheria", thing.Name);
        Assert.True(thing.IsInWorld);

        // Or only its name changes.
        var renamed = Signal<WorldObject>(h => client.ObjectStateChanged += h);
        await server.SendMessageAsync(endpoint, Opcode.PublicUpdatePropertyString, w => w.Write((byte)1).Write(1u).Write(DoorGuid).Align().WriteString16L("Blue Aetheria"));
        Assert.Equal("Blue Aetheria", (await renamed.WaitAsync(Wait)).Name);
    }

    /// <summary>Loading saved spell bars: every change reaches the server, in order, and leaves its bars as ours.</summary>
    [Fact]
    public async Task Loading_saved_spell_bars_tells_the_server()
    {
        using var server = new FakeServer();
        await using var client = new GameClient();
        await EnterWorldAsync(server, client);
        client.Spellbook.Reset([1, 2, 3, 4, 5], [[1, 2, 3], [4]]);
        var servers = new List<uint>[] { [1, 2, 3], [4], [] };

        var set = new AcClient.Core.World.Combat.SpellBarSet("x", [[1, 3, 5, 2], [], [4, 1]]);
        var plan = AcClient.Core.World.Combat.SpellBarPlan.For(set, client.Spellbook, null);
        client.ChangeSpellBars(plan.Steps);
        for (int i = 0; i < plan.Steps.Count; i++)
        {
            var m = (await server.ReceiveMessageAsync()).Reader();
            m.ReadUInt32();
            var type = (GameActionType)m.ReadUInt32();
            uint spell = m.ReadUInt32();
            if (type == GameActionType.AddSpellFavorite)
            {
                int at = (int)m.ReadUInt32();
                servers[m.ReadUInt32()].Insert(at, spell);
            }
            else
            {
                Assert.Equal(GameActionType.RemoveSpellFavorite, type);
                Assert.True(servers[m.ReadUInt32()].Remove(spell));
            }
        }
        for (int bar = 0; bar < 3; bar++)
        {
            Assert.Equal(set.Bars[bar], servers[bar]);
            Assert.Equal(set.Bars[bar], client.Spellbook.Bar(bar));
        }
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

    /// <summary>The fake ACE from the movement loopback tests (copied: theirs is private).</summary>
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
