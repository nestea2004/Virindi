using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Sound;

/// <summary>Which way an animation must be playing for a hook to fire.</summary>
public enum HookDirection
{
    Backward = -1,
    Both = 0,
    Forward = 1,
}

/// <summary>How a sound hook names its sound.</summary>
public enum SoundHookKind
{
    /// <summary>A Wave (0x0A) played directly (hook type 1).</summary>
    Wave,
    /// <summary>A <see cref="SoundType"/> looked up in the object's sound table (hook type 2).</summary>
    Table,
    /// <summary>A Wave with its own priority, probability and volume (hook type 21).</summary>
    TweakedWave,
}

/// <summary>A sound hook on one keyframe of an Animation (0x03).</summary>
/// <param name="Id">The wave id (Wave, TweakedWave) or the <see cref="SoundType"/> (Table).</param>
public readonly record struct SoundHook(int Frame, HookDirection Direction, SoundHookKind Kind, uint Id,
    float Priority = 0, float Probability = 1, float Volume = 1)
{
    public SoundType SoundType => (SoundType)Id;
}

/// <summary>Reads the sound hooks out of an Animation file, stepping over everything else.</summary>
public static class SoundHooks
{
    private const uint HasPosFrames = 0x1;

    /// <summary>Every sound hook of the animation, in frame order. Throws <see cref="InvalidDataException"/> on bad data.</summary>
    public static SoundHook[] Read(byte[] animation)
    {
        var r = new PacketReader(animation);
        r.ReadUInt32(); // id
        uint flags = r.ReadUInt32();
        int parts = r.CheckedCount(r.ReadUInt32(), 0);
        int frames = r.CheckedCount(r.ReadUInt32(), 4);
        if ((flags & HasPosFrames) != 0) r.Skip(frames * 28);

        var hooks = new List<SoundHook>();
        for (int f = 0; f < frames; f++)
        {
            r.Skip(parts * 28);
            uint count = r.ReadUInt32();
            if (count > 4096) throw new InvalidDataException($"Implausible hook count {count} at offset {r.Position - 4}.");
            for (uint h = 0; h < count; h++)
            {
                var start = r;
                uint type = r.ReadUInt32();
                var direction = (HookDirection)r.ReadInt32();
                switch (type)
                {
                    case 1: hooks.Add(new SoundHook(f, direction, SoundHookKind.Wave, r.ReadUInt32())); break;
                    case 2: hooks.Add(new SoundHook(f, direction, SoundHookKind.Table, r.ReadUInt32())); break;
                    case 21:
                        hooks.Add(new SoundHook(f, direction, SoundHookKind.TweakedWave, r.ReadUInt32(),
                            Priority: r.ReadSingle(), Probability: r.ReadSingle(), Volume: r.ReadSingle()));
                        break;
                    default:
                        r = start;
                        AnimationHooks.Skip(ref r);
                        break;
                }
            }
        }
        return hooks.ToArray();
    }
}
