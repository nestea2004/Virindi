using AcClient.Core.Net;

namespace AcClient.Core.Dat.Effects;

/// <summary>A hook fired <see cref="StartTime"/> seconds after its script starts.</summary>
public readonly record struct TimedHook(double StartTime, EffectHook Hook);

/// <summary>
/// A physics script (portal file 0x33xxxxxx): a timeline of hooks, mostly particle emitters
/// being started and stopped, plus sounds, fades and calls to other scripts.
/// </summary>
public sealed class PhysicsScript
{
    public uint Id { get; private init; }
    /// <summary>Hooks in time order.</summary>
    public IReadOnlyList<TimedHook> Hooks { get; private init; } = [];
    /// <summary>When the last hook fires.</summary>
    public double Duration => Hooks.Count == 0 ? 0 : Hooks[^1].StartTime;
    /// <summary>Bytes left unread after parsing (0 for a well-understood file).</summary>
    internal int Trailing { get; private init; }

    /// <summary>Parses a script: id, uint count, then (double start time, hook) each.</summary>
    public static PhysicsScript Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        uint count = r.ReadUInt32();
        if (count > 4096) throw new InvalidDataException($"Implausible hook count {count} in script 0x{id:X8}.");
        var hooks = new TimedHook[count];
        for (int i = 0; i < hooks.Length; i++)
            hooks[i] = new TimedHook(r.ReadDouble(), EffectHooks.Read(ref r));
        // Ordered in the dat already; a stable sort keeps same-time hooks in dat order.
        return new PhysicsScript { Id = id, Hooks = hooks.OrderBy(h => h.StartTime).ToArray(), Trailing = r.Remaining };
    }
}

/// <summary>One choice in a script table: the script to play up to intensity <see cref="Mod"/>.</summary>
public readonly record struct ScriptAndMod(float Mod, uint ScriptId);

/// <summary>
/// A physics script table (portal file 0x34xxxxxx): for each script type (the server's
/// PlayScript enum: Create, Destroy, PortalEntry, spell colours…) a list of scripts by intensity.
/// </summary>
public sealed class PhysicsScriptTable
{
    public uint Id { get; private init; }
    public IReadOnlyDictionary<uint, IReadOnlyList<ScriptAndMod>> Scripts { get; private init; } = new Dictionary<uint, IReadOnlyList<ScriptAndMod>>();
    /// <summary>Bytes left unread after parsing (0 for a well-understood file).</summary>
    internal int Trailing { get; private init; }

    /// <summary>
    /// The script for <paramref name="type"/> at <paramref name="intensity"/>: the first whose
    /// Mod is at least the intensity, else the strongest; 0 when the table has no such type.
    /// </summary>
    public uint GetScript(uint type, float intensity)
    {
        if (!Scripts.TryGetValue(type, out var list) || list.Count == 0) return 0;
        foreach (var s in list)
            if (intensity <= s.Mod) return s.ScriptId;
        return list[^1].ScriptId;
    }

    /// <summary>Parses a table: id, uint count, then (uint type, uint count, (float mod, uint script) each) each.</summary>
    public static PhysicsScriptTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        uint types = r.ReadUInt32();
        if (types > 4096) throw new InvalidDataException($"Implausible type count {types} in script table 0x{id:X8}.");
        var scripts = new Dictionary<uint, IReadOnlyList<ScriptAndMod>>();
        for (uint t = 0; t < types; t++)
        {
            uint type = r.ReadUInt32();
            uint count = r.ReadUInt32();
            if (count > 4096) throw new InvalidDataException($"Implausible script count {count} in script table 0x{id:X8}.");
            var list = new ScriptAndMod[count];
            for (int i = 0; i < list.Length; i++) list[i] = new ScriptAndMod(r.ReadSingle(), r.ReadUInt32());
            scripts[type] = list;
        }
        return new PhysicsScriptTable { Id = id, Scripts = scripts, Trailing = r.Remaining };
    }
}

/// <summary>A few PlayScript types (the server's script-type enum) used by the client.</summary>
public static class PlayScriptType
{
    public const uint Launch = 0x04, Explode = 0x05, Fizzle = 0x51, PortalEntry = 0x52, PortalExit = 0x53,
        Create = 0x58, Destroy = 0x59, ProjectileCollision = 0x5A, PortalStorm = 0x73, Hide = 0x74, UnHide = 0x75,
        LevelUp = 0x8A, RestrictionBlue = 0x98, RestrictionGold = 0x9A;

    /// <summary>The glow on whoever walks into a private house's barrier (blue, green or gold).</summary>
    public static bool IsBarrier(uint type) => type is >= RestrictionBlue and <= RestrictionGold;
}
