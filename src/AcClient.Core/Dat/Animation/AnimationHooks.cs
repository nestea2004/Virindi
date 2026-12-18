using AcClient.Core.Net;

namespace AcClient.Core.Dat.Animation;

/// <summary>
/// Animation hooks (sounds, particles, attack frames…) attached to animation and placement
/// frames. Nothing renders them yet, so they are only stepped over; each has a uint type and an
/// int direction, then a type-specific payload.
/// </summary>
public static class AnimationHooks
{
    /// <summary>Reads a uint hook count and skips that many hooks. Throws <see cref="InvalidDataException"/> on an unknown type.</summary>
    public static void SkipList(ref PacketReader r)
    {
        uint count = r.ReadUInt32();
        if (count > 4096) throw new InvalidDataException($"Implausible hook count {count} at offset {r.Position - 4}.");
        for (uint i = 0; i < count; i++) Skip(ref r);
    }

    /// <summary>Skips one hook.</summary>
    public static void Skip(ref PacketReader r)
    {
        uint type = r.ReadUInt32();
        r.ReadInt32(); // direction: forward, backward or both
        switch (type)
        {
            case 4 or 17: break;                       // AnimationDone, DefaultScript
            case 1 or 2 or 6 or 14 or 15 or 16 or 18 or 25: r.Skip(4); break; // Sound, SoundTable, Ethereal, Destroy/StopParticle, NoDraw, DefaultScriptPart, SetLight
            case 12 or 19 or 23: r.Skip(8); break;     // Scale, CallPES, TextureVelocity
            case 8 or 10 or 20 or 22 or 24: r.Skip(12); break; // Luminous, Diffuse, Transparent, SetOmega, TextureVelocityPart
            case 7 or 9 or 11 or 21: r.Skip(16); break; // Transparent/Luminous/DiffusePart, SoundTweaked
            case 3: r.Skip(28); break;                  // Attack: part index and attack cone
            case 13 or 26: r.Skip(4 + 4 + 28 + 4); break; // Create(Blocking)Particle: emitter info, part, offset frame, emitter id
            case 5:                                    // ReplaceObject: ushort part index, packed GfxObj id
                r.ReadUInt16();
                r.ReadPackedDword();
                break;
            default: throw new InvalidDataException($"Unknown animation hook type {type} at offset {r.Position - 8}.");
        }
    }
}
