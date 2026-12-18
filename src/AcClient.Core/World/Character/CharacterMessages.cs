using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Character;

/// <summary>
/// Parsers for the server messages that describe and update the character sheet, builders for
/// the client's raise/train actions, and <see cref="Apply"/>, which feeds any message to a
/// <see cref="CharacterStats"/>. Opcodes are kept here so the shared enums need no changes.
/// </summary>
public static class CharacterMessages
{
    // Top-level opcodes (all carry a leading sequence byte).
    public const uint PrivateUpdatePropertyInt = 0x02CD;
    public const uint PrivateUpdatePropertyInt64 = 0x02CF;
    public const uint PrivateUpdateSkill = 0x02DD;
    public const uint PrivateUpdateAttribute = 0x02E3;
    public const uint PrivateUpdateVital = 0x02E7;
    public const uint PrivateUpdateVitalCurrent = 0x02E9;
    public const uint GameEvent = 0xF7B0;
    public const uint PlayerDescriptionEvent = 0x0013;

    // Game actions.
    public const uint RaiseVitalAction = 0x0044;
    public const uint RaiseAttributeAction = 0x0045;
    public const uint RaiseSkillAction = 0x0046;
    public const uint TrainSkillAction = 0x0047;

    /// <summary>
    /// Applies <paramref name="m"/> to the sheet if it is one of the character messages, and
    /// raises <see cref="CharacterStats.CharacterChanged"/>. Returns false for anything else.
    /// Bad payloads are ignored (false).
    /// </summary>
    public static bool Apply(GameMessage m, CharacterStats stats)
    {
        try
        {
            bool changed;
            lock (stats.SyncRoot) changed = ApplyLocked(m, stats);
            if (changed) stats.NotifyChanged();
            return changed;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }

    private static bool ApplyLocked(GameMessage m, CharacterStats stats)
    {
        switch ((uint)m.Opcode)
        {
            case PrivateUpdatePropertyInt:
            {
                var (key, value) = ReadUpdatePropertyInt(m);
                return stats.SetPropertyInt(key, value);
            }
            case PrivateUpdatePropertyInt64:
            {
                var (key, value) = ReadUpdatePropertyInt64(m);
                return stats.SetPropertyInt64(key, value);
            }
            case PrivateUpdateSkill:
            {
                var u = ReadUpdateSkill(m);
                stats.SetSkill(u.Skill, u.Ranks, u.Training, u.XpSpent, u.InitLevel, u.Resistance, u.LastUsed);
                return true;
            }
            case PrivateUpdateAttribute:
            {
                var u = ReadUpdateAttribute(m);
                stats.SetAttribute(u.Attribute, u.Ranks, u.Start, u.XpSpent);
                return true;
            }
            case PrivateUpdateVital:
            {
                var u = ReadUpdateVital(m);
                stats.SetVital(u.Vital, u.Ranks, u.Start, u.XpSpent, u.Current);
                return true;
            }
            case PrivateUpdateVitalCurrent:
            {
                var r = m.Reader();
                r.ReadByte();
                uint vital = r.ReadUInt32();
                stats.SetVitalCurrent(vital, r.ReadUInt32());
                return true;
            }
            case GameEvent:
            {
                var r = m.Reader();
                var header = GameEventHeader.Read(ref r);
                if ((uint)header.Type != PlayerDescriptionEvent) return false;
                ReadPlayerDescription(ref r, stats);
                return true;
            }
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------ server → client

    public readonly record struct AttributeUpdate(AttributeId Attribute, uint Ranks, uint Start, uint XpSpent);
    public readonly record struct VitalUpdate(uint Vital, uint Ranks, uint Start, uint XpSpent, uint Current);
    public readonly record struct SkillUpdate(uint Skill, ushort Ranks, SkillTraining Training, uint XpSpent, uint InitLevel, uint Resistance, double LastUsed);

    /// <summary>PrivateUpdateAttribute (0x02E3): sequence byte, attribute, ranks, start, xp spent.</summary>
    public static AttributeUpdate ReadUpdateAttribute(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return new((AttributeId)r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
    }

    /// <summary>PrivateUpdateVital (0x02E7): sequence byte, vital (1/3/5), ranks, start, xp spent, current.</summary>
    public static VitalUpdate ReadUpdateVital(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return new(r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
    }

    /// <summary>PrivateUpdateSkill (0x02DD): sequence byte, then the 32-byte skill record.</summary>
    public static SkillUpdate ReadUpdateSkill(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return ReadSkill(ref r);
    }

    /// <summary>PrivateUpdatePropertyInt (0x02CD): sequence byte, property, int value.</summary>
    public static (uint Property, int Value) ReadUpdatePropertyInt(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return (r.ReadUInt32(), r.ReadInt32());
    }

    /// <summary>PrivateUpdatePropertyInt64 (0x02CF): sequence byte, property, long value.</summary>
    public static (uint Property, long Value) ReadUpdatePropertyInt64(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return (r.ReadUInt32(), (long)r.ReadUInt64());
    }

    /// <summary>skill id, ushort ranks, ushort 1 ("adjust PP"), training, xp spent, init level, resistance, double last used.</summary>
    private static SkillUpdate ReadSkill(ref PacketReader r)
    {
        uint id = r.ReadUInt32();
        ushort ranks = r.ReadUInt16();
        r.ReadUInt16();
        var training = (SkillTraining)r.ReadUInt32();
        uint xp = r.ReadUInt32(), init = r.ReadUInt32(), resistance = r.ReadUInt32();
        return new(id, ranks, training, xp, init, resistance, r.ReadDouble());
    }

    /// <summary>
    /// The character parts of PlayerDescription (event 0x0013), read from just after the event
    /// header: the property tables (int, int64, bool, double, string, data id, instance id,
    /// position), then the vector flags, attributes, vitals and skills. Spells, enchantments,
    /// options and inventory that follow are left unread.
    /// </summary>
    public static void ReadPlayerDescription(ref PacketReader r, CharacterStats stats)
    {
        const uint Int32 = 0x1, Bool = 0x2, Double = 0x4, Did = 0x8, Str = 0x10, Pos = 0x20, Iid = 0x40, Int64 = 0x80;
        const uint VectorAttribute = 0x1, VectorSkill = 0x2;

        uint tables = r.ReadUInt32();
        r.ReadUInt32(); // weenie type
        if ((tables & Int32) != 0)
            for (int i = 0, n = Count(ref r); i < n; i++) stats.SetPropertyInt(r.ReadUInt32(), r.ReadInt32());
        if ((tables & Int64) != 0)
            for (int i = 0, n = Count(ref r); i < n; i++) stats.SetPropertyInt64(r.ReadUInt32(), (long)r.ReadUInt64());
        if ((tables & Bool) != 0) r.Skip(Count(ref r) * 8);
        if ((tables & Double) != 0) r.Skip(Count(ref r) * 12);
        if ((tables & Str) != 0)
            for (int i = 0, n = Count(ref r); i < n; i++)
            {
                uint key = r.ReadUInt32();
                string value = r.ReadString16L();
                if (key == CharacterStats.PropName) stats.Name = value;
            }
        if ((tables & Did) != 0) r.Skip(Count(ref r) * 8);
        if ((tables & Iid) != 0) r.Skip(Count(ref r) * 8);
        if ((tables & Pos) != 0) r.Skip(Count(ref r) * (4 + 32));

        uint vectors = r.ReadUInt32();
        r.ReadUInt32(); // has health
        if ((vectors & VectorAttribute) != 0)
        {
            uint mask = r.ReadUInt32();
            for (uint a = 1; a <= 6; a++)
            {
                if ((mask & (1u << (int)(a - 1))) == 0) continue;
                stats.SetAttribute((AttributeId)a, r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
            }
            for (int i = 0; i < 3; i++)
            {
                if ((mask & (0x40u << i)) == 0) continue;
                uint ranks = r.ReadUInt32(), start = r.ReadUInt32(), xp = r.ReadUInt32(), current = r.ReadUInt32();
                stats.SetVital((uint)(1 + 2 * i), ranks, start, xp, current);
            }
        }
        if ((vectors & VectorSkill) != 0)
        {
            stats.ClearSkills();
            for (int i = 0, n = Count(ref r); i < n; i++)
            {
                var s = ReadSkill(ref r);
                stats.SetSkill(s.Skill, s.Ranks, s.Training, s.XpSpent, s.InitLevel, s.Resistance, s.LastUsed);
            }
        }
        stats.Loaded = true;
    }

    private static int Count(ref PacketReader r)
    {
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        return count;
    }

    // ------------------------------------------------------------------ client → server

    /// <summary>RaiseAttribute (0x0045): attribute, experience to spend.</summary>
    public static GameMessage RaiseAttribute(uint sequence, AttributeId attribute, uint xp) =>
        ClientMessages.GameAction(sequence, (GameActionType)RaiseAttributeAction, w => w.Write((uint)attribute).Write(xp));

    /// <summary>RaiseVital (0x0044): vital (1 health, 3 stamina, 5 mana), experience to spend.</summary>
    public static GameMessage RaiseVital(uint sequence, VitalId vital, uint xp) =>
        ClientMessages.GameAction(sequence, (GameActionType)RaiseVitalAction, w => w.Write((uint)vital).Write(xp));

    /// <summary>RaiseSkill (0x0046): skill, experience to spend.</summary>
    public static GameMessage RaiseSkill(uint sequence, uint skill, uint xp) =>
        ClientMessages.GameAction(sequence, (GameActionType)RaiseSkillAction, w => w.Write(skill).Write(xp));

    /// <summary>TrainSkill (0x0047): skill, skill credits to spend (the skill's trained cost).</summary>
    public static GameMessage TrainSkill(uint sequence, uint skill, int credits) =>
        ClientMessages.GameAction(sequence, (GameActionType)TrainSkillAction, w => w.Write(skill).Write(credits));
}
