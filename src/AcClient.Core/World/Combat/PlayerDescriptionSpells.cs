using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Combat;

/// <summary>The spell parts of a PlayerDescription: learned spells and the eight spell bars.</summary>
public sealed record SpellbookSnapshot(IReadOnlyList<uint> Known, IReadOnlyList<IReadOnlyList<uint>> Bars)
{
    /// <summary>The spells in effect on the player at login (empty when none).</summary>
    public IReadOnlyList<Enchantment> Enchantments { get; init; } = Array.Empty<Enchantment>();

    /// <summary>The character's first options word (CharacterOptions1), kept on the server.</summary>
    public uint CharacterOptions1 { get; init; }
    /// <summary>The second options word (Use Fast Missiles and others); null when the server left it out.</summary>
    public uint? CharacterOptions2 { get; init; }

    /// <summary>Where the character's corpse fell the last time they died outdoors; null when never.</summary>
    public Position? LastOutsideDeath { get; init; }

    /// <summary>How many of each spell component to keep, by item class (empty when none are set).</summary>
    public IReadOnlyDictionary<uint, int> DesiredComponents { get; init; } = new Dictionary<uint, int>();

    /// <summary>The shortcut bar at login (empty when none).</summary>
    public IReadOnlyList<Shortcuts.Entry> Shortcuts { get; init; } = Array.Empty<Shortcuts.Entry>();
}

/// <summary>
/// Walks a whole PlayerDescription (0x0013) to the spell book and spell bars. The layout, in order:
/// property tables (int, int64, bool, double, string, did, iid, position), the vector flags and
/// "has health", attributes and vitals, skills, the spell book, enchantments, then the option
/// flags, options 1, shortcuts, the spell bars and the components to keep. Everything else is skipped.
/// </summary>
public static class PlayerDescriptionSpells
{
    [Flags]
    private enum Vectors : uint { Attribute = 0x1, Skill = 0x2, Spell = 0x100, Enchantment = 0x200 }

    [Flags]
    private enum Options : uint { Shortcut = 0x1, MultiSpellList = 0x4, DesiredComponents = 0x8, CharacterOptions2 = 0x40, SpellLists8 = 0x400 }

    private const int SkillEntrySize = 4 + 2 + 2 + 4 + 4 + 4 + 4 + 8; // id, ranks, 1, training, xp, init, resistance, last used

    /// <summary>Reads from just after the GameEvent header.</summary>
    public static SpellbookSnapshot Read(ref PacketReader r)
    {
        uint tables = r.ReadUInt32();
        r.ReadUInt32(); // weenie type
        if ((tables & 0x01) != 0) SkipTable(ref r, 8);       // int
        if ((tables & 0x80) != 0) SkipTable(ref r, 12);      // int64
        if ((tables & 0x02) != 0) SkipTable(ref r, 8);       // bool
        if ((tables & 0x04) != 0) SkipTable(ref r, 12);      // double
        if ((tables & 0x10) != 0)                            // string
        {
            int count = TableCount(ref r);
            for (int i = 0; i < count; i++) { r.ReadUInt32(); r.ReadString16L(); }
        }
        if ((tables & 0x08) != 0) SkipTable(ref r, 8);       // data id
        if ((tables & 0x40) != 0) SkipTable(ref r, 8);       // instance id
        Position? lastDeath = null;
        if ((tables & 0x20) != 0)                            // position
        {
            int count = TableCount(ref r);
            for (int i = 0; i < count; i++)
                if (WorldMessages.ReadKeptPosition(ref r) is (WorldMessages.LastOutsideDeath, var at)) lastDeath = at;
        }

        var vectors = (Vectors)r.ReadUInt32();
        r.ReadUInt32(); // has health
        if ((vectors & Vectors.Attribute) != 0)
        {
            uint attributes = r.ReadUInt32();
            for (int i = 0; i < 6; i++) if ((attributes & (1u << i)) != 0) r.Skip(12);
            for (int i = 6; i < 9; i++) if ((attributes & (1u << i)) != 0) r.Skip(16);
        }
        if ((vectors & Vectors.Skill) != 0) SkipTable(ref r, SkillEntrySize);

        var known = new List<uint>();
        if ((vectors & Vectors.Spell) != 0)
        {
            int count = TableCount(ref r);
            for (int i = 0; i < count; i++)
            {
                known.Add(r.ReadUInt32());
                r.ReadSingle(); // always 2: "new spell configuration"
            }
        }
        IReadOnlyList<Enchantment> enchantments = (vectors & Vectors.Enchantment) != 0 ? Enchantment.ReadRegistry(ref r) : Array.Empty<Enchantment>();

        var options = (Options)r.ReadUInt32();
        uint options1 = r.ReadUInt32();
        var shortcuts = new List<Shortcuts.Entry>();
        if ((options & Options.Shortcut) != 0)
        {
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++) // index, object, spell + layer
                shortcuts.Add(new Shortcuts.Entry((int)r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt16(), r.ReadUInt16()));
        }

        var bars = new List<IReadOnlyList<uint>>();
        int barCount = (options & Options.SpellLists8) != 0 ? Spellbook.BarCount : 1;
        for (int bar = 0; bar < barCount; bar++)
        {
            int count = r.ReadInt32();
            var spells = new uint[count];
            for (int i = 0; i < count; i++) spells[i] = r.ReadUInt32();
            bars.Add(spells);
        }
        var desired = new Dictionary<uint, int>();
        if ((options & Options.DesiredComponents) != 0)
        {
            int count = TableCount(ref r);
            for (int i = 0; i < count; i++) desired[r.ReadUInt32()] = r.ReadInt32();
        }
        // The spellbook filters, then the second options word: looked at only, the reader stays at the filters.
        uint? options2 = null;
        if ((options & Options.CharacterOptions2) != 0 && r.Remaining >= 8)
        {
            var rest = r;
            rest.ReadUInt32();
            options2 = rest.ReadUInt32();
        }
        return new SpellbookSnapshot(known, bars) { DesiredComponents = desired, Enchantments = enchantments, Shortcuts = shortcuts, CharacterOptions1 = options1, CharacterOptions2 = options2, LastOutsideDeath = lastDeath };
    }

    private static int TableCount(ref PacketReader r)
    {
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        return count;
    }

    private static void SkipTable(ref PacketReader r, int entrySize) => r.Skip(TableCount(ref r) * entrySize);
}

/// <summary>Picks the combat stance to ask for from what the player wields.</summary>
public static class CombatStance
{
    /// <summary>
    /// Missile with a bow, crossbow or thrown weapon in hand, Magic with a wand or orb, otherwise
    /// Melee (unarmed included). Arrows and bolts are missile weapons too, but ammunition alone
    /// in the ammo slot is no launcher: the server refuses missile mode without one.
    /// </summary>
    public static Messages.CombatMode ForEquipment(IEnumerable<WorldObject> objects, uint player)
    {
        var wielded = objects.Where(o => o.WielderId == player).ToList();
        if (wielded.Any(o => (o.Type & ItemType.MissileWeapon) != 0 && !IsAmmo(o))) return Messages.CombatMode.Missile;
        if (wielded.Any(o => (o.Type & ItemType.Caster) != 0)) return Messages.CombatMode.Magic;
        return Messages.CombatMode.Melee;
    }

    private static bool IsAmmo(WorldObject o) =>
        ((o.Details.CurrentWieldedLocation | o.Details.ValidLocations) & Inventory.EquipMask.MissileAmmo) != 0;
}
