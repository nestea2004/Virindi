using AcClient.Core.Net;

namespace AcClient.Core.Dat.Sound;

/// <summary>One candidate wave for a sound: the Wave (0x0A) id and how to play it.</summary>
/// <param name="Probability">Chance this entry is picked; entries are tried in order with cumulative odds.</param>
public readonly record struct SoundEntry(uint WaveId, float Priority, float Probability, float Volume);

/// <summary>
/// A SoundTable (portal file 0x20xxxxxx): for each <see cref="SoundType"/>, the waves an object
/// may play. Creatures, players and doors point at one through their Setup or physics description.
/// </summary>
public sealed class SoundTable
{
    public uint Id { get; private init; }
    /// <summary>The leading entry list (the same in every table; kept for completeness).</summary>
    public IReadOnlyList<SoundEntry> Hash { get; private init; } = [];
    public IReadOnlyDictionary<SoundType, SoundEntry[]> Sounds { get; private init; } = new Dictionary<SoundType, SoundEntry[]>();

    /// <summary>
    /// Picks the wave to play for a sound: a roll in [0, 1) walks the entries' cumulative
    /// probabilities. Null when the table has no such sound or the roll lands past every entry.
    /// </summary>
    public SoundEntry? Pick(SoundType type, double roll)
    {
        if (!Sounds.TryGetValue(type, out var entries) || entries.Length == 0) return null;
        double sum = 0;
        foreach (var e in entries)
        {
            sum += e.Probability;
            if (roll < sum) return e;
        }
        return null;
    }

    /// <summary>Parses a SoundTable file. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static SoundTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        r.ReadUInt32(); // unknown, constant
        var hash = ReadEntries(ref r);

        // Packed hash table: ushort count, ushort bucket count, then key + value pairs.
        int count = r.ReadUInt16();
        r.ReadUInt16();
        var sounds = new Dictionary<SoundType, SoundEntry[]>(count);
        for (int i = 0; i < count; i++)
        {
            var type = (SoundType)r.ReadUInt32();
            sounds[type] = ReadEntries(ref r);
            r.ReadUInt32(); // unknown per-sound value
        }
        if (r.Remaining != 0) throw new InvalidDataException($"SoundTable 0x{id:X8}: {r.Remaining} bytes left over.");
        return new SoundTable { Id = id, Hash = hash, Sounds = sounds };
    }

    private static SoundEntry[] ReadEntries(ref PacketReader r)
    {
        uint n = r.ReadUInt32();
        if (n > (uint)r.Remaining / 16) throw new InvalidDataException($"Implausible sound entry count {n} at offset {r.Position - 4}.");
        var entries = new SoundEntry[n];
        for (int i = 0; i < entries.Length; i++)
            entries[i] = new SoundEntry(r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        return entries;
    }
}
