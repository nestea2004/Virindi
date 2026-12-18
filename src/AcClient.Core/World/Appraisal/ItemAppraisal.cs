using AcClient.Core.Net;

namespace AcClient.Core.World.Appraisal;

/// <summary>Which sections an appraisal (IdentifyObjectResponse) carries.</summary>
[Flags]
public enum AppraisalFlags : uint
{
    None = 0,
    IntStats = 0x0001,
    BoolStats = 0x0002,
    FloatStats = 0x0004,
    StringStats = 0x0008,
    SpellBook = 0x0010,
    WeaponProfile = 0x0020,
    HookProfile = 0x0040,
    ArmorProfile = 0x0080,
    CreatureProfile = 0x0100,
    ArmorEnchantments = 0x0200,
    ResistEnchantments = 0x0400,
    WeaponEnchantments = 0x0800,
    DataIdStats = 0x1000,
    Int64Stats = 0x2000,
    ArmorLevels = 0x4000,
}

/// <summary>An armour piece's protection against each damage type (multipliers of its armour level).</summary>
public sealed record ArmorProfile(float Slash, float Pierce, float Bludgeon, float Cold, float Fire, float Acid, float Nether, float Lightning);

/// <summary>A weapon's numbers as the server works them out (with enchantments).</summary>
public sealed record WeaponProfile(uint DamageType, uint Speed, uint Skill, uint Damage, double Variance, double DamageMod, double Length, double MaxVelocity, double Offense);

/// <summary>A creature's health and, when the appraisal succeeded, its attributes.</summary>
public sealed record CreatureProfile(uint Health, uint MaxHealth, uint[]? Attributes);

/// <summary>
/// What the server says about an object when it is appraised (GameEvent 0x00C9): property tables
/// keyed by the server's property ids, its spells, and profiles for weapons, armour and creatures.
/// </summary>
public sealed class ItemAppraisal
{
    /// <summary>Spell ids with this bit are enchantments currently on the item, not spells it casts.</summary>
    public const uint ActiveEnchantment = 0x80000000;

    public uint Guid { get; init; }
    public bool Success { get; init; }
    public AppraisalFlags Flags { get; init; }
    public Dictionary<uint, int> Ints { get; } = new();
    public Dictionary<uint, long> Int64s { get; } = new();
    public Dictionary<uint, bool> Bools { get; } = new();
    public Dictionary<uint, double> Floats { get; } = new();
    public Dictionary<uint, string> Strings { get; } = new();
    public Dictionary<uint, uint> DataIds { get; } = new();
    public List<uint> Spells { get; } = new();
    public ArmorProfile? Armor { get; private set; }
    public WeaponProfile? Weapon { get; private set; }
    public CreatureProfile? Creature { get; private set; }

    /// <summary>Highlight bits: which stats are raised (or lowered) by enchantments, per profile.</summary>
    public ushort ArmorHighlight { get; private set; }
    public ushort ArmorColor { get; private set; }
    public ushort WeaponHighlight { get; private set; }
    public ushort WeaponColor { get; private set; }

    /// <summary>Sets the profiles of an appraisal built by hand (previews and tests); the server's arrive through <see cref="Read"/>.</summary>
    public ItemAppraisal WithProfiles(ArmorProfile? armor = null, WeaponProfile? weapon = null, CreatureProfile? creature = null)
    {
        Armor = armor ?? Armor;
        Weapon = weapon ?? Weapon;
        Creature = creature ?? Creature;
        return this;
    }

    public int? Int(uint key) => Ints.TryGetValue(key, out var v) ? v : null;
    public double? Float(uint key) => Floats.TryGetValue(key, out var v) ? v : null;
    public string? String(uint key) => Strings.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
    public uint? DataId(uint key) => DataIds.TryGetValue(key, out var v) ? v : null;

    /// <summary>Reads the event's payload (after the event type).</summary>
    public static ItemAppraisal Read(ref PacketReader r)
    {
        uint guid = r.ReadUInt32();
        var flags = (AppraisalFlags)r.ReadUInt32();
        var a = new ItemAppraisal { Guid = guid, Flags = flags, Success = r.ReadUInt32() != 0 };
        if (flags.HasFlag(AppraisalFlags.IntStats)) ReadTable(ref r, a.Ints, (ref PacketReader x) => x.ReadInt32());
        if (flags.HasFlag(AppraisalFlags.Int64Stats)) ReadTable(ref r, a.Int64s, (ref PacketReader x) => (long)x.ReadUInt64());
        if (flags.HasFlag(AppraisalFlags.BoolStats)) ReadTable(ref r, a.Bools, (ref PacketReader x) => x.ReadUInt32() != 0);
        if (flags.HasFlag(AppraisalFlags.FloatStats)) ReadTable(ref r, a.Floats, (ref PacketReader x) => x.ReadDouble());
        if (flags.HasFlag(AppraisalFlags.StringStats)) ReadTable(ref r, a.Strings, (ref PacketReader x) => x.ReadString16L());
        if (flags.HasFlag(AppraisalFlags.DataIdStats)) ReadTable(ref r, a.DataIds, (ref PacketReader x) => x.ReadUInt32());
        if (flags.HasFlag(AppraisalFlags.SpellBook))
        {
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++) a.Spells.Add(r.ReadUInt32());
        }
        if (flags.HasFlag(AppraisalFlags.ArmorProfile))
            a.Armor = new ArmorProfile(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        if (flags.HasFlag(AppraisalFlags.CreatureProfile))
        {
            uint creatureFlags = r.ReadUInt32();
            uint health = r.ReadUInt32(), max = r.ReadUInt32();
            uint[]? attributes = null;
            if ((creatureFlags & 0x8) != 0)
            {
                attributes = new uint[10];
                for (int i = 0; i < 10; i++) attributes[i] = r.ReadUInt32();
            }
            if ((creatureFlags & 0x1) != 0) r.Skip(4);
            a.Creature = new CreatureProfile(health, max, attributes);
        }
        if (flags.HasFlag(AppraisalFlags.WeaponProfile))
        {
            a.Weapon = new WeaponProfile(r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(),
                r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
            r.ReadUInt32(); // max velocity estimated, unused
        }
        if (flags.HasFlag(AppraisalFlags.HookProfile)) r.Skip(12);
        if (flags.HasFlag(AppraisalFlags.ArmorEnchantments)) { a.ArmorHighlight = r.ReadUInt16(); a.ArmorColor = r.ReadUInt16(); }
        if (flags.HasFlag(AppraisalFlags.WeaponEnchantments)) { a.WeaponHighlight = r.ReadUInt16(); a.WeaponColor = r.ReadUInt16(); }
        if (flags.HasFlag(AppraisalFlags.ResistEnchantments)) r.Skip(4);
        // ArmorLevels (9 body-part totals, for people) are not needed for items.
        return a;
    }

    private delegate T ReadValue<T>(ref PacketReader r);

    private static void ReadTable<T>(ref PacketReader r, Dictionary<uint, T> into, ReadValue<T> read)
    {
        int count = r.ReadUInt16();
        r.ReadUInt16(); // bucket count
        for (int i = 0; i < count; i++)
        {
            uint key = r.ReadUInt32();
            into[key] = read(ref r);
        }
    }
}

/// <summary>The server's property ids an appraisal uses (ACE's PropertyInt / Float / String / DataId numbers).</summary>
public static class Prop
{
    public static class Int
    {
        public const uint ItemType = 1, CreatureType = 2, EncumbranceVal = 5, ValidLocations = 9, MaxStackSize = 11, StackSize = 12,
            Value = 19, ArmorType = 27, ArmorLevel = 28, Bonded = 33, ResistMagic = 36, NumDeaths = 43, Damage = 44, DamageType = 45,
            WeaponSkill = 48, WeaponTime = 49, AmmoType = 50, MinLevel = 86, MaxLevel = 87, MaxStructure = 91, Structure = 92,
            ItemWorkmanship = 105, ItemSpellcraft = 106, ItemCurMana = 107, ItemMaxMana = 108, ItemDifficulty = 109,
            ItemAllegianceRankLimit = 110, Attuned = 114, ItemSkillLevelLimit = 115, MaterialType = 131,
            WieldRequirements = 158, WieldSkillType = 159, WieldDifficulty = 160, NumItemsInMaterial = 170, NumTimesTinkered = 171,
            AppraisalItemSkill = 176, ImbuedEffect = 179, HeritageGroup = 188, ElementalDamageBonus = 204, EquipmentSetId = 265,
            Lifespan = 267, RemainingLifespan = 268, WieldRequirements2 = 270, WieldSkillType2 = 271, WieldDifficulty2 = 272,
            Unique = 279, DamageRating = 307, DamageResistRating = 308, CritRating = 313, CritDamageRating = 314,
            CritResistRating = 315, CritDamageResistRating = 316, ItemMaxLevel = 319, HealingBoostRating = 323,
            CloakWeaveProc = 352, WeaponType = 353, GearDamage = 370, GearDamageResist = 371, GearCrit = 372, GearCritResist = 373,
            GearCritDamage = 374, GearCritDamageResist = 375, GearHealingBoost = 376, GearMaxHealth = 379;
    }

    public static class Float
    {
        public const uint ManaRate = 5, ArmorModVsSlash = 13, ArmorModVsPierce = 14, ArmorModVsBludgeon = 15, ArmorModVsCold = 16,
            ArmorModVsFire = 17, ArmorModVsAcid = 18, ArmorModVsElectric = 19, WeaponLength = 21, DamageVariance = 22,
            MaximumVelocity = 26, WeaponDefense = 29, WeaponOffense = 62, DamageMod = 63, HealkitMod = 100, CriticalMultiplier = 136,
            ManaStoneDestroyChance = 137, SlayerDamageBonus = 138, ManaConversionMod = 144, CriticalFrequency = 147,
            WeaponMissileDefense = 149, WeaponMagicDefense = 150, IgnoreShield = 151, ElementalDamageMod = 152, IgnoreArmor = 155,
            ProcSpellRate = 156, AbsorbMagicDamage = 159, ArmorModVsNether = 165, CooldownDuration = 167;
    }

    public static class Str
    {
        public const uint Name = 1, Inscription = 7, ScribeName = 8, Use = 14, ShortDesc = 15, LongDesc = 16,
            HeritageRestriction = 19, CraftsmanName = 25, TinkerName = 39, ImbuerName = 40;
    }

    public static class Did
    {
        public const uint Spell = 28, ItemSkillLimit = 37, ProcSpell = 55;
    }
}
