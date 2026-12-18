using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Animation;

/// <summary>
/// An Animation (portal file 0x03xxxxxx): keyframes giving every part of a Setup a frame
/// (object-relative origin and orientation), optionally with a root-motion frame per keyframe.
/// </summary>
public sealed class PartAnimation
{
    private const uint HasPosFrames = 0x1;

    public uint Id { get; private init; }
    public int PartCount { get; private init; }
    /// <summary>Keyframes, each holding <see cref="PartCount"/> part frames.</summary>
    public IReadOnlyList<PartFrame[]> Frames { get; private init; } = [];
    /// <summary>Root motion per keyframe; empty unless the file carries it. Not used for drawing.</summary>
    public IReadOnlyList<PartFrame> PosFrames { get; private init; } = [];

    public int FrameCount => Frames.Count;

    /// <summary>Bytes left unread after the known fields (0 for a well-formed file).</summary>
    internal int TrailingBytes { get; private init; }

    /// <summary>Parses an Animation file. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static PartAnimation Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        uint flags = r.ReadUInt32();
        int parts = r.CheckedCount(r.ReadUInt32(), 0);
        int frames = r.CheckedCount(r.ReadUInt32(), 4);
        if (parts > 256) throw new InvalidDataException($"Implausible part count {parts}.");

        var pos = new PartFrame[(flags & HasPosFrames) != 0 ? frames : 0];
        for (int i = 0; i < pos.Length; i++) pos[i] = r.ReadFrame();

        var keyframes = new PartFrame[frames][];
        for (int f = 0; f < frames; f++)
        {
            r.CheckedCount((uint)parts, 28);
            var frame = new PartFrame[parts];
            for (int p = 0; p < parts; p++) frame[p] = r.ReadFrame();
            keyframes[f] = frame;
            AnimationHooks.SkipList(ref r);
        }

        return new PartAnimation { Id = id, PartCount = parts, Frames = keyframes, PosFrames = pos, TrailingBytes = r.Remaining };
    }
}
