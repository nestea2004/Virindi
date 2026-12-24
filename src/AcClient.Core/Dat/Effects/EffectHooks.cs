using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Effects;

/// <summary>Animation hook types (shared by animation frames, placements and physics scripts).</summary>
public enum HookType : uint
{
    NoOp = 0, Sound = 1, SoundTable = 2, Attack = 3, AnimationDone = 4, ReplaceObject = 5, Ethereal = 6,
    TransparentPart = 7, Luminous = 8, LuminousPart = 9, Diffuse = 10, DiffusePart = 11, Scale = 12,
    CreateParticle = 13, DestroyParticle = 14, StopParticle = 15, NoDraw = 16, DefaultScript = 17,
    DefaultScriptPart = 18, CallPES = 19, Transparent = 20, SoundTweaked = 21, SetOmega = 22,
    TextureVelocity = 23, TextureVelocityPart = 24, SetLight = 25, CreateBlockingParticle = 26,
}

/// <summary>A hook: its type and direction (forward, backward or both). Types without a subclass carry nothing we use.</summary>
public record EffectHook(HookType Type, int Direction);

/// <summary>Starts a particle emitter (0x32…) on a part, at an offset; <see cref="EmitterId"/> names it for Stop/Destroy (0 = anonymous).</summary>
public sealed record CreateParticleHook(HookType Type, int Direction, uint EmitterInfoId, int PartIndex, PartFrame Offset, uint EmitterId)
    : EffectHook(Type, Direction);

/// <summary>DestroyParticle (remove at once) or StopParticle (stop emitting, let live particles finish).</summary>
public sealed record ParticleControlHook(HookType Type, int Direction, uint EmitterId) : EffectHook(Type, Direction);

/// <summary>CallPES: plays another physics script after a pause (seconds).</summary>
public sealed record CallScriptHook(HookType Type, int Direction, uint ScriptId, float Pause) : EffectHook(Type, Direction);

/// <summary>Sound or SoundTweaked: a wave (0x0A…) with its volume and the chance it plays (both 1 for plain Sound).</summary>
public sealed record SoundHook(HookType Type, int Direction, uint SoundId, float Volume, float Probability = 1f) : EffectHook(Type, Direction);

/// <summary>SoundTable: a sound type (SoundType) played through the object's own sound table (spells' casting sounds).</summary>
public sealed record SoundTableHook(HookType Type, int Direction, uint SoundType) : EffectHook(Type, Direction);

/// <summary>Transparent / Luminous / Diffuse, whole object (Part = -1) or one part: fades from Start to End over Time seconds.</summary>
public sealed record FadeHook(HookType Type, int Direction, int Part, float Start, float End, float Time) : EffectHook(Type, Direction);

/// <summary>Scales the object to End over Time seconds.</summary>
public sealed record ScaleHook(HookType Type, int Direction, float End, float Time) : EffectHook(Type, Direction);

/// <summary>SetOmega: the object spins about a world axis at this rate (AC axes, radians a second).</summary>
public sealed record SpinHook(HookType Type, int Direction, System.Numerics.Vector3 Omega) : EffectHook(Type, Direction);

/// <summary>Reads hooks. Every known type is decoded or stepped over; unknown types throw.</summary>
public static class EffectHooks
{
    /// <summary>Reads one hook. Throws <see cref="InvalidDataException"/> on an unknown type.</summary>
    public static EffectHook Read(ref PacketReader r)
    {
        var type = (HookType)r.ReadUInt32();
        int dir = r.ReadInt32();
        switch (type)
        {
            case HookType.AnimationDone or HookType.DefaultScript or HookType.NoOp:
                return new EffectHook(type, dir);
            case HookType.Sound:
                return new SoundHook(type, dir, r.ReadUInt32(), 1f);
            case HookType.SoundTweaked:
            {
                uint id = r.ReadUInt32();
                r.ReadSingle(); // priority
                float probability = r.ReadSingle();
                return new SoundHook(type, dir, id, r.ReadSingle(), probability);
            }
            case HookType.CreateParticle or HookType.CreateBlockingParticle:
                return new CreateParticleHook(type, dir, r.ReadUInt32(), (int)r.ReadUInt32(), r.ReadFrame(), r.ReadUInt32());
            case HookType.DestroyParticle or HookType.StopParticle:
                return new ParticleControlHook(type, dir, r.ReadUInt32());
            case HookType.CallPES:
                return new CallScriptHook(type, dir, r.ReadUInt32(), r.ReadSingle());
            case HookType.Transparent or HookType.Luminous or HookType.Diffuse:
                return new FadeHook(type, dir, -1, r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            case HookType.TransparentPart or HookType.LuminousPart or HookType.DiffusePart:
                return new FadeHook(type, dir, (int)r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            case HookType.Scale:
                return new ScaleHook(type, dir, r.ReadSingle(), r.ReadSingle());
            case HookType.SoundTable:
                return new SoundTableHook(type, dir, r.ReadUInt32());
            case HookType.Ethereal or HookType.NoDraw or HookType.DefaultScriptPart or HookType.SetLight:
                r.Skip(4); return new EffectHook(type, dir);
            case HookType.TextureVelocity:
                r.Skip(8); return new EffectHook(type, dir);
            case HookType.SetOmega:
                return new SpinHook(type, dir, new System.Numerics.Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            case HookType.TextureVelocityPart:
                r.Skip(12); return new EffectHook(type, dir);
            case HookType.Attack:
                r.Skip(28); return new EffectHook(type, dir);
            case HookType.ReplaceObject:
                r.ReadUInt16();
                r.ReadPackedDword();
                return new EffectHook(type, dir);
            default:
                throw new InvalidDataException($"Unknown hook type {(uint)type} at offset {r.Position - 8}.");
        }
    }
}
