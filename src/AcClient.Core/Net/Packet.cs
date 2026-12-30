using AcClient.Core.Crypto;

namespace AcClient.Core.Net;

/// <summary>
/// One AC datagram: header, the optional fields its flags announce (in flag-bit order),
/// then zero or more message fragments.
/// </summary>
public sealed class Packet
{
    public PacketHeader Header;

    // Optional fields. Only the ones whose flag is set are meaningful.
    public uint AckSequence { get; set; }
    public List<uint> RetransmitRequests { get; } = new();
    /// <summary>Packets we asked for that the sender no longer has.</summary>
    public List<uint> RetransmitRejects { get; } = new();
    public ulong ConnectCookie { get; set; }
    public ConnectRequestData? ConnectRequest { get; set; }
    public double TimeSync { get; set; }
    public float EchoRequestTime { get; set; }
    public float EchoResponseTime { get; set; }
    public float EchoResponseHoldingTime { get; set; }
    public uint FlowBytes { get; set; }
    public ushort FlowInterval { get; set; }
    public uint NetErrorId { get; set; }
    public uint NetErrorTable { get; set; }

    /// <summary>Raw body for LoginRequest packets, which carry no fragments.</summary>
    public byte[]? LoginPayload { get; set; }

    public List<Fragment> Fragments { get; } = new();

    /// <summary>The key recovered from an encrypted checksum on receipt, for verification.</summary>
    public uint ChecksumKey { get; private set; }

    // ---------------------------------------------------------------- reading

    public static Packet Parse(ReadOnlySpan<byte> datagram)
    {
        if (datagram.Length < PacketHeader.Size)
            throw new InvalidDataException($"Datagram of {datagram.Length} bytes is shorter than a header.");

        var packet = new Packet { Header = PacketHeader.Read(datagram) };
        var body = datagram.Slice(PacketHeader.Size, Math.Min(packet.Header.DataSize, datagram.Length - PacketHeader.Size));
        var reader = new PacketReader(body);

        packet.ReadOptional(ref reader);
        int optionalLength = reader.Position;

        if (packet.Header.Has(PacketFlags.BlobFragments))
            while (reader.Remaining >= Fragment.HeaderSize)
                packet.Fragments.Add(Fragment.Read(ref reader));

        uint payload = Hash32.Calculate(body[..optionalLength]);
        foreach (var f in packet.Fragments) payload += f.Hash();
        packet.ChecksumKey = (packet.Header.Checksum - packet.Header.Hash()) ^ payload;

        return packet;
    }

    /// <summary>
    /// True when the checksum is a plain sum. Encrypted checksums are instead checked by
    /// the session against its inbound ISAAC stream, using <see cref="ChecksumKey"/>.
    /// </summary>
    public bool HasValidPlainChecksum => ChecksumKey == 0;

    private void ReadOptional(ref PacketReader r)
    {
        var h = Header;
        if (h.Has(PacketFlags.ServerSwitch)) r.Skip(Math.Min(8, r.Remaining));
        if (h.Has(PacketFlags.RequestRetransmit))
        {
            uint count = r.ReadUInt32();
            for (uint i = 0; i < count; i++) RetransmitRequests.Add(r.ReadUInt32());
        }
        if (h.Has(PacketFlags.RejectRetransmit))
        {
            uint count = r.ReadUInt32();
            for (uint i = 0; i < count; i++) RetransmitRejects.Add(r.ReadUInt32());
        }
        if (h.Has(PacketFlags.AckSequence)) AckSequence = r.ReadUInt32();
        if (h.Has(PacketFlags.LoginRequest)) { LoginPayload = r.Rest.ToArray(); r.Skip(r.Remaining); }
        if (h.Has(PacketFlags.WorldLoginRequest)) r.Skip(8);
        if (h.Has(PacketFlags.ConnectRequest)) ConnectRequest = ConnectRequestData.Read(ref r);
        if (h.Has(PacketFlags.ConnectResponse)) ConnectCookie = r.ReadUInt64();
        if (h.Has(PacketFlags.NetError)) { NetErrorId = r.ReadUInt32(); NetErrorTable = r.ReadUInt32(); }
        if (h.Has(PacketFlags.NetErrorDisconnect)) { NetErrorId = r.ReadUInt32(); NetErrorTable = r.ReadUInt32(); }
        if (h.Has(PacketFlags.CICMDCommand)) r.Skip(8);
        if (h.Has(PacketFlags.TimeSync)) TimeSync = r.ReadDouble();
        if (h.Has(PacketFlags.EchoRequest)) EchoRequestTime = r.ReadSingle();
        if (h.Has(PacketFlags.EchoResponse)) { EchoResponseTime = r.ReadSingle(); EchoResponseHoldingTime = r.ReadSingle(); }
        if (h.Has(PacketFlags.Flow)) { FlowBytes = r.ReadUInt32(); FlowInterval = r.ReadUInt16(); }
    }

    // ---------------------------------------------------------------- writing

    /// <summary>
    /// Serialises the packet. <paramref name="checksumKey"/> is the next outbound ISAAC value
    /// when the EncryptedChecksum flag is set, otherwise 0.
    /// </summary>
    public byte[] Serialize(uint checksumKey = 0)
    {
        var w = new PacketWriter(PacketHeader.Size + 64);
        w.Zeros(PacketHeader.Size);

        WriteOptional(w);
        uint payload = Hash32.Calculate(w.Span[PacketHeader.Size..]);

        foreach (var fragment in Fragments)
            payload += fragment.Write(w);

        var bytes = w.ToArray();
        Header.DataSize = (ushort)(bytes.Length - PacketHeader.Size);
        Header.Checksum = Header.Hash() + (payload ^ checksumKey);
        Header.Write(bytes);
        return bytes;
    }

    private void WriteOptional(PacketWriter w)
    {
        var h = Header;
        if (h.Has(PacketFlags.RequestRetransmit))
        {
            w.Write((uint)RetransmitRequests.Count);
            foreach (var seq in RetransmitRequests) w.Write(seq);
        }
        if (h.Has(PacketFlags.AckSequence)) w.Write(AckSequence);
        if (h.Has(PacketFlags.LoginRequest) && LoginPayload is not null) w.Write(LoginPayload);
        if (h.Has(PacketFlags.ConnectResponse)) w.Write(ConnectCookie);
        if (h.Has(PacketFlags.TimeSync)) w.Write(TimeSync);
        if (h.Has(PacketFlags.EchoRequest)) w.Write(EchoRequestTime);
        if (h.Has(PacketFlags.Flow)) { w.Write(FlowBytes); w.Write(FlowInterval); }
    }

    public override string ToString() =>
        Fragments.Count == 0 ? Header.ToString() : $"{Header} fragments={Fragments.Count}";
}

/// <summary>The server's half of the handshake: who we are now, and the checksum seeds.</summary>
public sealed record ConnectRequestData(double ServerTime, ulong Cookie, uint ClientId, uint ServerSeed, uint ClientSeed)
{
    public static ConnectRequestData Read(ref PacketReader r)
    {
        var data = new ConnectRequestData(r.ReadDouble(), r.ReadUInt64(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
        r.Skip(Math.Min(4, r.Remaining)); // trailing alignment word
        return data;
    }
}
