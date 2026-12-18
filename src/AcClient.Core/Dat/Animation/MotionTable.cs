using System.Numerics;
using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Animation;

/// <summary>One stretch of an animation: frames <see cref="LowFrame"/>..<see cref="HighFrame"/> (−1 = last) at <see cref="Framerate"/> frames per second (negative plays backwards).</summary>
public readonly record struct AnimSegment(uint AnimId, int LowFrame, int HighFrame, float Framerate);

/// <summary>What a motion plays: animation segments in order, plus the movement it implies.</summary>
public sealed record MotionData(IReadOnlyList<AnimSegment> Anims, Vector3 Velocity, Vector3 Omega);

/// <summary>
/// A MotionTable (portal file 0x09xxxxxx): which animations an object plays for each stance
/// ("style", e.g. NonCombat) and motion (e.g. WalkForward). Cycles loop, links are the one-shot
/// transitions (and actions) played going from one motion to another, modifiers overlay others.
/// Keys combine the two: (style &lt;&lt; 16) | (motion &amp; 0xFFFFFF).
/// </summary>
public sealed class MotionTable
{
    public uint Id { get; private init; }
    public uint DefaultStyle { get; private init; }
    /// <summary>The motion an object rests in for each style (usually Ready).</summary>
    public IReadOnlyDictionary<uint, uint> StyleDefaults { get; private init; } = new Dictionary<uint, uint>();
    public IReadOnlyDictionary<uint, MotionData> Cycles { get; private init; } = new Dictionary<uint, MotionData>();
    public IReadOnlyDictionary<uint, MotionData> Modifiers { get; private init; } = new Dictionary<uint, MotionData>();
    /// <summary>Keyed by (style, from motion), then by the motion being moved to.</summary>
    public IReadOnlyDictionary<uint, IReadOnlyDictionary<uint, MotionData>> Links { get; private init; } = new Dictionary<uint, IReadOnlyDictionary<uint, MotionData>>();

    public static uint Key(uint style, uint motion) => (style << 16) | (motion & 0xFFFFFF);

    /// <summary>The looping animation for a motion in a style, or null if the table has none.</summary>
    public MotionData? GetCycle(uint style, uint motion) => Cycles.GetValueOrDefault(Key(style, motion));

    /// <summary>The transition from one motion to another in a style, or null.</summary>
    public MotionData? GetLink(uint style, uint from, uint to) =>
        Links.TryGetValue(Key(style, from), out var links) ? links.GetValueOrDefault(to) : null;

    /// <summary>Bytes left unread after the known fields (0 for a well-formed file).</summary>
    internal int TrailingBytes { get; private init; }

    /// <summary>Parses a MotionTable file. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static MotionTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        uint defaultStyle = r.ReadUInt32();

        int styleCount = r.CheckedCount(r.ReadUInt32(), 8);
        var styles = new Dictionary<uint, uint>(styleCount);
        for (int i = 0; i < styleCount; i++) styles[r.ReadUInt32()] = r.ReadUInt32();

        var cycles = ReadMotions(ref r);
        var modifiers = ReadMotions(ref r);

        int linkCount = r.CheckedCount(r.ReadUInt32(), 8);
        var links = new Dictionary<uint, IReadOnlyDictionary<uint, MotionData>>(linkCount);
        for (int i = 0; i < linkCount; i++)
        {
            uint key = r.ReadUInt32();
            links[key] = ReadMotions(ref r);
        }

        return new MotionTable { Id = id, DefaultStyle = defaultStyle, StyleDefaults = styles, Cycles = cycles, Modifiers = modifiers, Links = links, TrailingBytes = r.Remaining };
    }

    /// <summary>uint count, then (uint key, MotionData) each.</summary>
    private static Dictionary<uint, MotionData> ReadMotions(ref PacketReader r)
    {
        int count = r.CheckedCount(r.ReadUInt32(), 8);
        var motions = new Dictionary<uint, MotionData>(count);
        for (int i = 0; i < count; i++)
        {
            uint key = r.ReadUInt32();
            motions[key] = ReadMotionData(ref r);
        }
        return motions;
    }

    /// <summary>byte anim count, byte bitfield, byte flags, align; the anims; velocity (flag 1) and omega (flag 2).</summary>
    private static MotionData ReadMotionData(ref PacketReader r)
    {
        int count = r.ReadByte();
        r.ReadByte(); // bitfield
        byte flags = r.ReadByte();
        r.ReadByte(); // pad to 4 (the struct starts aligned)

        var anims = new AnimSegment[count];
        for (int i = 0; i < count; i++)
            anims[i] = new AnimSegment(r.ReadUInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadSingle());
        var velocity = (flags & 0x1) != 0 ? r.ReadVector3() : Vector3.Zero;
        var omega = (flags & 0x2) != 0 ? r.ReadVector3() : Vector3.Zero;
        return new MotionData(anims, velocity, omega);
    }
}
