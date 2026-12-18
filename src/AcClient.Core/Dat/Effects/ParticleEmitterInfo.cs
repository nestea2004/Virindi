using System.Numerics;
using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Effects;

/// <summary>How an emitter paces its births: <see cref="ParticleEmitterInfo.Birthrate"/> is seconds or metres between particles.</summary>
public enum EmitterType { Unknown = 0, BirthratePerSec = 1, BirthratePerMeter = 2 }

/// <summary>
/// How particles move. LV/GV = local/global velocity (A), LA/GA = local/global acceleration (B),
/// GR/LR = global/local spin (C, only turns the particle).
/// </summary>
public enum ParticleType
{
    Unknown = 0, Still = 1, LocalVelocity = 2, ParabolicLVGA = 3, ParabolicLVGAGR = 4, Swarm = 5,
    Explode = 6, Implode = 7, ParabolicLVLA = 8, ParabolicLVLALR = 9, ParabolicGVGA = 10,
    ParabolicGVGAGR = 11, GlobalVelocity = 12,
}

/// <summary>
/// A particle emitter description (portal file 0x32xxxxxx): what each particle looks like
/// (a GfxObj), how often they are born and how long they live, where they start (a random
/// offset perpendicular to <see cref="OffsetDir"/>), how they move (vectors A, B, C scaled by a
/// random factor in their min..max), and how their scale and transparency change over life.
/// Vectors are in AC axes (x east, y north, z up).
/// </summary>
public sealed class ParticleEmitterInfo
{
    public uint Id { get; private init; }
    public EmitterType EmitterType { get; private init; }
    public ParticleType ParticleType { get; private init; }
    public uint GfxObjId { get; private init; }
    /// <summary>The hardware-rendered GfxObj, often the same picture; 0 when there is none.</summary>
    public uint HwGfxObjId { get; private init; }
    /// <summary>Seconds (or metres) between births.</summary>
    public double Birthrate { get; private init; }
    public int MaxParticles { get; private init; }
    public int InitialParticles { get; private init; }
    /// <summary>Particles emitted before the emitter stops; 0 = no limit.</summary>
    public int TotalParticles { get; private init; }
    /// <summary>Seconds the emitter runs; 0 = forever.</summary>
    public double TotalSeconds { get; private init; }
    public double Lifespan { get; private init; }
    public double LifespanRand { get; private init; }
    public Vector3 OffsetDir { get; private init; }
    public float MinOffset { get; private init; }
    public float MaxOffset { get; private init; }
    public Vector3 A { get; private init; }
    public float MinA { get; private init; }
    public float MaxA { get; private init; }
    public Vector3 B { get; private init; }
    public float MinB { get; private init; }
    public float MaxB { get; private init; }
    public Vector3 C { get; private init; }
    public float MinC { get; private init; }
    public float MaxC { get; private init; }
    public float StartScale { get; private init; }
    public float FinalScale { get; private init; }
    public float ScaleRand { get; private init; }
    /// <summary>Transparency, 0 = opaque, 1 = invisible.</summary>
    public float StartTrans { get; private init; }
    public float FinalTrans { get; private init; }
    public float TransRand { get; private init; }
    /// <summary>True when live particles follow the emitter as it moves; otherwise they stay where they were born.</summary>
    public bool IsParentLocal { get; private init; }

    /// <summary>Bytes left unread after parsing (0 for a well-understood file).</summary>
    internal int Trailing { get; private init; }

    /// <summary>The GfxObj to draw: the hardware one when present, else the software one.</summary>
    public uint DrawGfxObjId => HwGfxObjId != 0 ? HwGfxObjId : GfxObjId;

    /// <summary>Parses an emitter file. Throws <see cref="EndOfStreamException"/> on short data.</summary>
    public static ParticleEmitterInfo Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        r.ReadUInt32(); // unknown, always 0
        return new ParticleEmitterInfo
        {
            Id = id,
            EmitterType = (EmitterType)r.ReadInt32(),
            ParticleType = (ParticleType)r.ReadInt32(),
            GfxObjId = r.ReadUInt32(),
            HwGfxObjId = r.ReadUInt32(),
            Birthrate = r.ReadDouble(),
            MaxParticles = r.ReadInt32(),
            InitialParticles = r.ReadInt32(),
            TotalParticles = r.ReadInt32(),
            TotalSeconds = r.ReadDouble(),
            Lifespan = r.ReadDouble(),
            LifespanRand = r.ReadDouble(),
            OffsetDir = r.ReadVector3(), MinOffset = r.ReadSingle(), MaxOffset = r.ReadSingle(),
            A = r.ReadVector3(), MinA = r.ReadSingle(), MaxA = r.ReadSingle(),
            B = r.ReadVector3(), MinB = r.ReadSingle(), MaxB = r.ReadSingle(),
            C = r.ReadVector3(), MinC = r.ReadSingle(), MaxC = r.ReadSingle(),
            StartScale = r.ReadSingle(), FinalScale = r.ReadSingle(), ScaleRand = r.ReadSingle(),
            StartTrans = r.ReadSingle(), FinalTrans = r.ReadSingle(), TransRand = r.ReadSingle(),
            IsParentLocal = r.ReadInt32() != 0,
            Trailing = r.Remaining, // initialisers run in order: this is what is left after the last field
        };
    }
}
