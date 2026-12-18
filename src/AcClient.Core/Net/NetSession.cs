using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using AcClient.Core.Crypto;
using AcClient.Core.Messages;

namespace AcClient.Core.Net;

public enum NetState { Idle, LoggingIn, Connected, Disconnected }

/// <summary>
/// The transport half of an AC connection: the three-way handshake, packet sequencing,
/// checksums, acks, retransmission and fragment (re)assembly. It knows nothing about what
/// the messages mean; it hands complete <see cref="GameMessage"/>s up and takes them down.
/// </summary>
/// <remarks>
/// One UDP socket is used throughout. The client sends to the server's base port, except the
/// ConnectResponse, which goes to base port + 1; the server then answers from that port.
/// </remarks>
public sealed class NetSession : IAsyncDisposable
{
    private static readonly TimeSpan AckInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ServerSilenceTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ConnectResponseDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan GapRetransmitDelay = TimeSpan.FromSeconds(1);
    private const int SentPacketHistory = 256;

    private readonly IPEndPoint _loginEndpoint;
    private readonly IPEndPoint _connectEndpoint;
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _sendLock = new();
    private readonly IClientLog _log;

    // Outbound state
    private ushort _clientId;
    private uint _sequence = 1;          // ack-only packets carry this; the next real packet takes ++
    private uint _fragmentSequence;      // one per outgoing message, starting at 1
    private uint _fragmentId = 0x80000000;
    private Isaac? _outboundKeys;
    private readonly ConcurrentDictionary<uint, (Packet Packet, uint Key)> _sent = new();

    // Inbound state
    private Isaac? _inboundKeys;
    private readonly HashSet<uint> _pendingInboundKeys = new();
    private uint _highestContiguous;     // the sequence we acknowledge
    private readonly SortedSet<uint> _receivedAhead = new();
    private DateTime _gapSince = DateTime.MaxValue;
    private readonly Dictionary<uint, PartialMessage> _partial = new();
    private bool _ackOwed;
    private DateTime _lastAckSent = DateTime.UtcNow;
    private DateTime _lastSent = DateTime.UtcNow;
    private DateTime _lastHeard = DateTime.UtcNow;

    private TaskCompletionSource? _connected;
    private Task? _receiveLoop, _timerLoop;

    public NetSession(IPEndPoint server, IClientLog? log = null)
    {
        _loginEndpoint = server;
        _connectEndpoint = new IPEndPoint(server.Address, server.Port + 1);
        _udp = new UdpClient(new IPEndPoint(server.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
        if (OperatingSystem.IsWindows())
        {
            // Stop Windows reporting ICMP "port unreachable" as a receive error that kills the socket.
            const int SIO_UDP_CONNRESET = -1744830452;
            _udp.Client.IOControl(SIO_UDP_CONNRESET, new byte[4], null);
        }
        _log = log ?? IClientLog.Null;
    }

    public NetState State { get; private set; } = NetState.Idle;
    public uint ChecksumFailures { get; private set; }

    // Last server clock reading (ConnectRequest / TimeSync header) and when it arrived.
    private double _serverTimeBase = double.NaN;
    private long _serverTimeStamp;

    /// <summary>
    /// The server's game clock in seconds (ACE: Portal Year ticks), from the ConnectRequest and
    /// TimeSync headers, advanced locally since the last reading. NaN until the server has sent one.
    /// </summary>
    public double ServerTime
    {
        get
        {
            double baseTime = Volatile.Read(ref _serverTimeBase);
            if (double.IsNaN(baseTime)) return double.NaN;
            return baseTime + System.Diagnostics.Stopwatch.GetElapsedTime(Volatile.Read(ref _serverTimeStamp)).TotalSeconds;
        }
    }

    private void SyncServerTime(double serverTime)
    {
        if (serverTime <= 0 || double.IsNaN(serverTime) || double.IsInfinity(serverTime)) return;
        Volatile.Write(ref _serverTimeStamp, System.Diagnostics.Stopwatch.GetTimestamp());
        Volatile.Write(ref _serverTimeBase, serverTime);
    }

    /// <summary>Raised on the receive thread for every complete message from the server.</summary>
    public event Action<GameMessage>? MessageReceived;

    /// <summary>Raised once when the session ends, with a human-readable reason.</summary>
    public event Action<string>? Disconnected;

    // ------------------------------------------------------------------ connect

    /// <summary>
    /// Sends the LoginRequest and completes the handshake. Returns once the server has
    /// accepted the ConnectResponse; account errors arrive afterwards as messages.
    /// </summary>
    public async Task ConnectAsync(string account, string password, CancellationToken ct = default)
    {
        if (State != NetState.Idle) throw new InvalidOperationException("Session already used.");
        State = NetState.LoggingIn;
        _connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _receiveLoop = Task.Run(ReceiveLoopAsync);

        var login = new Packet
        {
            Header = { Flags = PacketFlags.LoginRequest },
            LoginPayload = ClientMessages.LoginRequest(account, password, (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        };
        var datagram = login.Serialize();

        // The server expects the client to repeat the LoginRequest every two seconds until it answers.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        timeout.CancelAfter(LoginTimeout);
        try
        {
            while (!_connected.Task.IsCompleted)
            {
                _log.Debug($"-> LoginRequest to {_loginEndpoint}");
                await _udp.SendAsync(datagram, _loginEndpoint, timeout.Token);
                await Task.WhenAny(_connected.Task, Task.Delay(TimeSpan.FromSeconds(2), timeout.Token));
            }
            await _connected.Task;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Close("the server did not answer the login request");
            throw new TimeoutException($"No answer from {_loginEndpoint} within {LoginTimeout.TotalSeconds:0}s.");
        }

        _timerLoop = Task.Run(TimerLoopAsync);
    }

    private async Task CompleteHandshakeAsync(ConnectRequestData request)
    {
        _clientId = (ushort)request.ClientId;
        _inboundKeys = new Isaac(request.ServerSeed);
        _outboundKeys = new Isaac(request.ClientSeed);

        // The retail client pauses briefly before answering; answering instantly can race the server.
        await Task.Delay(ConnectResponseDelay);

        var response = new Packet
        {
            Header = { Flags = PacketFlags.ConnectResponse, Id = _clientId },
            ConnectCookie = request.Cookie,
        };
        _log.Debug($"-> ConnectResponse to {_connectEndpoint} (client id {_clientId})");
        await _udp.SendAsync(response.Serialize(), _connectEndpoint);

        State = NetState.Connected;
        _connected?.TrySetResult();
    }

    // ------------------------------------------------------------------ sending

    /// <summary>Queues a game message for delivery, splitting it into fragments if needed.</summary>
    public void Send(GameMessage message)
    {
        if (State != NetState.Connected) throw new InvalidOperationException($"Cannot send while {State}.");

        byte[] data = message.ToBytes();
        lock (_sendLock)
        {
            uint fragmentSequence = ++_fragmentSequence;
            uint id = _fragmentId++;
            int count = (data.Length + Fragment.MaxDataSize - 1) / Fragment.MaxDataSize;

            for (int index = 0; index < count; index++)
            {
                int offset = index * Fragment.MaxDataSize;
                var fragment = new Fragment
                {
                    Sequence = fragmentSequence,
                    Id = id,
                    Count = (ushort)count,
                    Index = (ushort)index,
                    Queue = (ushort)message.Queue,
                    Data = data.AsSpan(offset, Math.Min(Fragment.MaxDataSize, data.Length - offset)).ToArray(),
                };

                var packet = new Packet { Header = { Flags = PacketFlags.BlobFragments | PacketFlags.EncryptedChecksum } };
                packet.Fragments.Add(fragment);
                SendSequenced(packet);
            }
        }
        _log.Debug($"-> {message}");
    }

    /// <summary>Sends a packet that takes a new sequence number (and a checksum key).</summary>
    private void SendSequenced(Packet packet)
    {
        lock (_sendLock)
        {
            if (_ackOwed)
            {
                packet.Header.Flags |= PacketFlags.AckSequence;
                packet.AckSequence = _highestContiguous;
                _ackOwed = false;
                _lastAckSent = DateTime.UtcNow;
            }

            packet.Header.Sequence = ++_sequence;
            packet.Header.Id = _clientId;
            uint key = packet.Header.Has(PacketFlags.EncryptedChecksum) ? _outboundKeys!.Next() : 0;

            _sent[packet.Header.Sequence] = (packet, key);
            _sent.TryRemove(packet.Header.Sequence - SentPacketHistory, out _);

            Transmit(packet.Serialize(key));
        }
    }

    /// <summary>Sends a control packet that reuses the current sequence number (acks, NAKs).</summary>
    private void SendControl(Packet packet)
    {
        lock (_sendLock)
        {
            packet.Header.Sequence = _sequence;
            packet.Header.Id = _clientId;
            Transmit(packet.Serialize());
        }
    }

    private void SendAck()
    {
        lock (_sendLock)
        {
            SendControl(new Packet { Header = { Flags = PacketFlags.AckSequence }, AckSequence = _highestContiguous });
            _ackOwed = false;
            _lastAckSent = DateTime.UtcNow;
        }
    }

    private void Transmit(byte[] datagram)
    {
        try
        {
            _udp.Send(datagram, datagram.Length, _loginEndpoint);
            _lastSent = DateTime.UtcNow;
        }
        catch (SocketException ex)
        {
            Close($"send failed: {ex.Message}");
        }
        catch (ObjectDisposedException) { }
    }

    private void Retransmit(uint sequence)
    {
        lock (_sendLock)
        {
            if (!_sent.TryGetValue(sequence, out var entry))
            {
                _log.Debug($"server asked for packet {sequence}, which is no longer held");
                return;
            }
            entry.Packet.Header.Flags |= PacketFlags.Retransmission;
            _log.Debug($"-> retransmit {sequence}");
            Transmit(entry.Packet.Serialize(entry.Key));
        }
    }

    // ------------------------------------------------------------------ receiving

    private async Task ReceiveLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udp.ReceiveAsync(_cts.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException ex)
            {
                _log.Debug($"receive error: {ex.SocketErrorCode}");
                continue;
            }

            if (!result.RemoteEndPoint.Address.Equals(_loginEndpoint.Address)) continue;

            try
            {
                Handle(Packet.Parse(result.Buffer));
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or ArgumentOutOfRangeException)
            {
                _log.Debug($"dropped malformed packet ({result.Buffer.Length} bytes): {ex.Message}");
            }
        }
    }

    private void Handle(Packet packet)
    {
        _lastHeard = DateTime.UtcNow;
        var h = packet.Header;

        if (!VerifyChecksum(packet))
        {
            ChecksumFailures++;
            _log.Debug($"<- checksum mismatch on {packet}");
        }

        if (h.Has(PacketFlags.ConnectRequest) && packet.ConnectRequest is { } request && State == NetState.LoggingIn)
        {
            _log.Debug($"<- ConnectRequest (client id {request.ClientId})");
            SyncServerTime(request.ServerTime);
            _ = CompleteHandshakeAsync(request);
            return;
        }

        if (h.Has(PacketFlags.Disconnect) || h.Has(PacketFlags.NetErrorDisconnect))
        {
            Close(h.Has(PacketFlags.NetErrorDisconnect)
                ? $"the server ended the session (net error 0x{packet.NetErrorId:X8})"
                : "the server closed the connection");
            return;
        }

        if (h.Has(PacketFlags.TimeSync)) SyncServerTime(packet.TimeSync);

        if (h.Has(PacketFlags.RequestRetransmit))
            foreach (uint seq in packet.RetransmitRequests)
                Retransmit(seq);

        if (h.Has(PacketFlags.AckSequence))
            foreach (var key in _sent.Keys.Where(k => k < packet.AckSequence))
                _sent.TryRemove(key, out _);

        // Only packets that carry new data take a sequence number worth acknowledging.
        bool sequenced = h.Sequence != 0 && h.Flags != PacketFlags.AckSequence && !h.Has(PacketFlags.RequestRetransmit);
        if (sequenced && !TrackSequence(h.Sequence)) return; // duplicate

        foreach (var fragment in packet.Fragments)
            AddFragment(fragment);
    }

    /// <summary>Records an inbound sequence number. Returns false for one already seen.</summary>
    private bool TrackSequence(uint sequence)
    {
        lock (_sendLock)
        {
            if (_highestContiguous == 0) _highestContiguous = sequence - 1; // first sequenced packet
            if (sequence <= _highestContiguous || !_receivedAhead.Add(sequence)) return false;

            while (_receivedAhead.Remove(_highestContiguous + 1))
                _highestContiguous++;

            _gapSince = _receivedAhead.Count > 0 ? (_gapSince == DateTime.MaxValue ? DateTime.UtcNow : _gapSince) : DateTime.MaxValue;
            _ackOwed = true;
            return true;
        }
    }

    private bool VerifyChecksum(Packet packet)
    {
        if (!packet.Header.Has(PacketFlags.EncryptedChecksum))
            return packet.HasValidPlainChecksum;
        if (_inboundKeys is null) return false;

        // The server spends one key per new sequence number, but packets can arrive out of
        // order, so keep a small window of keys drawn ahead and match against any of them.
        lock (_pendingInboundKeys)
        {
            while (_pendingInboundKeys.Count < 64) _pendingInboundKeys.Add(_inboundKeys.Next());
            return _pendingInboundKeys.Remove(packet.ChecksumKey);
        }
    }

    private void AddFragment(Fragment fragment)
    {
        if (fragment.Count == 0) return;
        if (fragment.Count == 1)
        {
            Deliver(fragment.Data, fragment.Queue);
            return;
        }

        if (!_partial.TryGetValue(fragment.Sequence, out var partial))
            _partial[fragment.Sequence] = partial = new PartialMessage(fragment.Count, fragment.Queue);

        if (partial.Add(fragment) && partial.IsComplete)
        {
            _partial.Remove(fragment.Sequence);
            Deliver(partial.Assemble(), partial.Queue);
        }
    }

    private void Deliver(byte[] data, ushort queue)
    {
        if (data.Length < 4) return;
        var message = GameMessage.FromBytes(data, queue);
        _log.Debug($"<- {message}");
        try
        {
            MessageReceived?.Invoke(message);
        }
        catch (Exception ex)
        {
            _log.Error($"handler for {message} failed: {ex}");
        }
    }

    // ------------------------------------------------------------------ timers

    private async Task TimerLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token))
            {
                var now = DateTime.UtcNow;

                if (now - _lastHeard > ServerSilenceTimeout)
                {
                    Close($"nothing heard from the server for {ServerSilenceTimeout.TotalSeconds:0}s");
                    return;
                }

                if ((_ackOwed && now - _lastAckSent > AckInterval) || now - _lastSent > KeepAliveInterval)
                    SendAck();

                RequestMissingPackets(now);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void RequestMissingPackets(DateTime now)
    {
        List<uint> missing;
        lock (_sendLock)
        {
            if (_receivedAhead.Count == 0 || now - _gapSince < GapRetransmitDelay) return;
            missing = new List<uint>();
            for (uint seq = _highestContiguous + 1; seq < _receivedAhead.Max && missing.Count < 64; seq++)
                if (!_receivedAhead.Contains(seq)) missing.Add(seq);
            _gapSince = now;
        }

        if (missing.Count == 0) return;
        _log.Debug($"-> requesting retransmit of {string.Join(",", missing)}");
        var nak = new Packet { Header = { Flags = PacketFlags.RequestRetransmit } };
        nak.RetransmitRequests.AddRange(missing);
        SendControl(nak);
    }

    // ------------------------------------------------------------------ shutdown

    /// <summary>Tells the server we are leaving and closes the socket.</summary>
    public void Disconnect()
    {
        if (State == NetState.Connected)
            SendControl(new Packet { Header = { Flags = PacketFlags.Disconnect } });
        Close("disconnected");
    }

    private void Close(string reason)
    {
        if (State == NetState.Disconnected) return;
        State = NetState.Disconnected;
        _cts.Cancel();
        _connected?.TrySetException(new IOException(reason));
        Disconnected?.Invoke(reason);
    }

    public async ValueTask DisposeAsync()
    {
        Disconnect();
        foreach (var task in new[] { _receiveLoop, _timerLoop })
            if (task is not null)
                try { await task; } catch { /* already reported */ }
        _udp.Dispose();
        _cts.Dispose();
    }

    private sealed class PartialMessage
    {
        private readonly byte[]?[] _pieces;
        private int _received;

        public PartialMessage(int count, ushort queue)
        {
            _pieces = new byte[count][];
            Queue = queue;
        }

        public ushort Queue { get; }
        public bool IsComplete => _received == _pieces.Length;

        public bool Add(Fragment f)
        {
            if (f.Index >= _pieces.Length || _pieces[f.Index] is not null) return false;
            _pieces[f.Index] = f.Data;
            _received++;
            return true;
        }

        public byte[] Assemble() => _pieces.SelectMany(p => p!).ToArray();
    }
}
