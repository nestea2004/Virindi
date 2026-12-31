using AcClient.Core.Net;

namespace AcClient.Core.Dat.Spells;

/// <summary>The five schools of magic (MagicSchool).</summary>
public enum MagicSchool : uint
{
    None = 0,
    War = 1,
    Life = 2,
    Item = 3,
    Creature = 4,
    Void = 5,
}

/// <summary>Spell behaviour bits (SpellBase bitfield).</summary>
[Flags]
public enum SpellFlags : uint
{
    None = 0,
    Resistable = 0x1,
    PkSensitive = 0x2,
    Beneficial = 0x4,
    SelfTargeted = 0x8,
    Reversed = 0x10,
    NotIndoor = 0x20,
    NotOutdoor = 0x40,
    NotResearchable = 0x80,
    Projectile = 0x100,
    CreatureSpell = 0x200,
    ExcludedFromItemDescriptions = 0x400,
    IgnoresManaConversion = 0x800,
    NonTrackingProjectile = 0x1000,
    FellowshipSpell = 0x2000,
    FastCast = 0x4000,
    IndoorLongRange = 0x8000,
    DamageOverTime = 0x10000,
}

/// <summary>What a spell does (SpellType); only the ones that change the dat layout matter here.</summary>
public enum SpellType : uint
{
    Undefined = 0,
    Enchantment = 1,
    Projectile = 2,
    Boost = 3,
    Transfer = 4,
    PortalLink = 5,
    PortalRecall = 6,
    PortalSummon = 7,
    PortalSending = 8,
    Dispel = 9,
    LifeProjectile = 10,
    FellowBoost = 11,
    FellowEnchantment = 12,
    FellowPortalSending = 13,
    FellowDispel = 14,
    EnchantmentProjectile = 15,
}

/// <summary>One spell from the spell table: what the spellbook and action bar show, and how to cast it.</summary>
public sealed record SpellInfo(
    uint Id,
    string Name,
    string Description,
    MagicSchool School,
    uint IconId,
    uint Category,
    SpellFlags Flags,
    uint BaseMana,
    uint Power,
    SpellType Type,
    uint TargetMask,
    uint DisplayOrder,
    int Level,
    IReadOnlyList<uint> Formula)
{
    public const uint CreatureTarget = 0x10;

    /// <summary>How far it reaches in metres: this, plus <see cref="RangePerSkill"/> for each point of the school's skill (0: not known).</summary>
    public float BaseRange { get; init; }
    public float RangePerSkill { get; init; }

    /// <summary>Seconds an enchantment lasts, or a summoned portal stands (0: neither).</summary>
    public double Duration { get; init; }
    public float Economy { get; init; }
    public uint FormulaVersion { get; init; }
    public uint CasterEffect { get; init; }
    public uint TargetEffect { get; init; }

    /// <summary>
    /// True for spells cast without a target (recalls, portal summons, rings), sent as
    /// CastUntargetedSpell: no target type, or self-only spells that don't act on a creature.
    /// </summary>
    public bool IsUntargeted => TargetMask == 0 || ((Flags & SpellFlags.SelfTargeted) != 0 && (TargetMask & CreatureTarget) == 0);

    /// <summary>
    /// True for "Self" spells that act on a creature (Heal Self, Strength Self): cast as a targeted
    /// spell at the caster, whatever is selected. ACE refuses them sent untargeted (TargetNotAcquired).
    /// </summary>
    public bool IsSelf => (Flags & SpellFlags.SelfTargeted) != 0 && !IsUntargeted;

    public bool IsBeneficial => (Flags & SpellFlags.Beneficial) != 0;

    /// <summary>The highest level of the retail spells. Some servers add level IX ones of their own.</summary>
    public const int TopRetailLevel = 8;

    /// <summary>
    /// Whether a "highest level to cast" setting allows this spell. The setting's top choice, VIII,
    /// means no limit, so a server's own level IX spells are used too.
    /// </summary>
    public bool IsWithin(int maxLevel) => maxLevel >= TopRetailLevel || Level <= maxLevel;

    /// <summary>
    /// Whether an active enchantment of the same kind (its power, and its spell if known) makes
    /// casting this one needless. Added level IX spells have the power of a level VIII, so between
    /// equals the level decides for them.
    /// </summary>
    public bool IsCoveredBy(uint power, SpellInfo? active) =>
        power > Power || (power == Power && (Level <= TopRetailLevel || active is null || active.Level >= Level));

    /// <summary>
    /// True for spells that take you somewhere: the recalls (Lifestone Recall and Sending, Portal
    /// Recall, Primary and Secondary Portal Recall) and the sendings (town recalls such as Aerlinthe
    /// Recall, quest sendings, the fellowship ones). Not the ties or portal summons.
    /// </summary>
    public bool IsRecall => Type is SpellType.PortalRecall or SpellType.PortalSending or SpellType.FellowPortalSending;

    /// <summary>
    /// True for spells that reach the caster's whole fellowship. Most have both the flag and a Fellow
    /// type; a few of the game's own have only one (Lesser Corrosive Ward the type, Inferno Ward the flag).
    /// </summary>
    public bool IsFellowship => (Flags & SpellFlags.FellowshipSpell) != 0
        || Type is SpellType.FellowBoost or SpellType.FellowEnchantment or SpellType.FellowDispel or SpellType.FellowPortalSending;

    public override string ToString() => $"{Name} ({School} {Level}, {Id})";
}

/// <summary>
/// The spell table (portal.dat 0x0E00000E): every spell's name, description, school, icon,
/// mana cost and component formula. Strings are stored with each byte's nibbles swapped.
/// </summary>
public sealed class SpellTable
{
    public const uint FileId = 0x0E00000E;

    private readonly Dictionary<uint, SpellInfo> _spells;

    private SpellTable(Dictionary<uint, SpellInfo> spells) => _spells = spells;

    public IReadOnlyDictionary<uint, SpellInfo> Spells => _spells;
    public int Count => _spells.Count;

    public SpellInfo? Get(uint id) => _spells.GetValueOrDefault(id);

    /// <summary>Reads the table from the portal dat; null if it is missing.</summary>
    public static SpellTable? Load(DatDatabase portal) => portal.Read(FileId) is { } data ? Parse(data) : null;

    /// <summary>
    /// The spells of the server with this name: this table with Tethana's own on Tethana, and without them
    /// anywhere else (a file its patcher changed has them). A new table; this one stays as the file has it.
    /// </summary>
    public SpellTable For(string? world) => new(Servers.Tethana.SpellsFor(world, _spells));

    public static SpellTable Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // file id
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var spells = new Dictionary<uint, SpellInfo>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = r.ReadUInt32();
            spells[id] = ReadSpell(ref r, id);
        }
        // The spell sets (equipment set bonuses) follow; not needed.
        return new SpellTable(spells);
    }

    private static SpellInfo ReadSpell(ref PacketReader r, uint id)
    {
        string name = ReadObfuscated(ref r);
        string description = ReadObfuscated(ref r);
        var school = (MagicSchool)r.ReadUInt32();
        uint icon = r.ReadUInt32();
        uint category = r.ReadUInt32();
        var flags = (SpellFlags)r.ReadUInt32();
        uint mana = r.ReadUInt32();
        float range = r.ReadSingle(), rangePerSkill = r.ReadSingle();
        uint power = r.ReadUInt32();
        float economy = r.ReadSingle();
        uint formulaVersion = r.ReadUInt32();
        r.ReadSingle(); // component loss
        var type = (SpellType)r.ReadUInt32();
        r.ReadUInt32(); // the spell id again

        double duration = 0;
        if (type is SpellType.Enchantment or SpellType.FellowEnchantment)
        {
            duration = r.ReadDouble();
            r.Skip(4 + 4); // degrade modifier, degrade limit
        }
        else if (type == SpellType.PortalSummon) duration = r.ReadDouble(); // portal lifetime

        Span<uint> raw = stackalloc uint[8];
        for (int i = 0; i < 8; i++) raw[i] = r.ReadUInt32();
        var formula = DecryptFormula(raw, name, description);

        uint casterEffect = r.ReadUInt32(), targetEffect = r.ReadUInt32();
        r.ReadUInt32(); // fizzle effect
        r.Skip(8 + 4); // recovery interval and amount
        uint displayOrder = r.ReadUInt32();
        uint targetMask = r.ReadUInt32();
        r.ReadUInt32(); // extra mana per target

        return new SpellInfo(id, name, description, school, icon, category, flags, mana, power, type,
            targetMask, displayOrder, LevelOf(name, formula, power), formula)
            {
                BaseRange = range, RangePerSkill = rangePerSkill, Duration = duration, Economy = economy,
                FormulaVersion = formulaVersion, CasterEffect = casterEffect, TargetEffect = targetEffect,
            };
    }

    /// <summary>A ushort length, then bytes whose nibbles are swapped (0xAB stored as 0xBA), then 4-byte alignment.</summary>
    internal static string ReadObfuscated(ref PacketReader r)
    {
        int length = r.ReadUInt16();
        var bytes = r.ReadBytes(length).ToArray();
        for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)((bytes[i] >> 4) | (bytes[i] << 4));
        r.Align();
        return Text.Encoding.GetString(bytes);
    }

    // ------------------------------------------------------------------ formula and level

    private const uint HighestComponentId = 198;

    /// <summary>Components are stored offset by a key hashed from the spell's name and description.</summary>
    private static uint[] DecryptFormula(ReadOnlySpan<uint> raw, string name, string description)
    {
        uint key = Hash(name) % 0x12107680 + Hash(description) % 0xBEADCF45;
        var comps = new List<uint>(8);
        foreach (uint value in raw)
        {
            if (value == 0) continue;
            uint comp = unchecked(value - key);
            if (comp > HighestComponentId) comp &= 0xFF; // spells with extended characters
            comps.Add(comp);
        }
        return comps.ToArray();
    }

    /// <summary>The client's string hash (signed bytes, shift by four, fold the top nibble).</summary>
    internal static uint Hash(string text)
    {
        long result = 0;
        foreach (byte b in Text.Encoding.GetBytes(text))
        {
            result = (sbyte)b + (result << 4);
            if ((result & 0xF0000000) != 0)
                result = (result ^ ((result & 0xF0000000) >> 24)) & 0x0FFFFFFF;
        }
        return (uint)result;
    }

    /// <summary>
    /// Spell level as the client shows it: from the first component when it is a scarab
    /// (lead 1 .. mana 8), otherwise from the spell's power. A spell named "... IX" with a level VIII's
    /// formula is a level IX one added by the server (Tethana's, 9001 and up).
    /// </summary>
    internal static int LevelOf(string name, IReadOnlyList<uint> formula, uint power)
    {
        int level = LevelOf(formula, power);
        return level == SpellInfo.TopRetailLevel && name.EndsWith(" IX", StringComparison.Ordinal) ? level + 1 : level;
    }

    private static int LevelOf(IReadOnlyList<uint> formula, uint power)
    {
        if (formula.Count > 0)
        {
            int scarab = formula[0] switch
            {
                1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 5, 6 => 6, // lead, iron, copper, silver, gold, pyreal
                110 => 6, 112 => 7, 192 => 7, 193 => 8,          // diamond, platinum, dark, mana
                _ => 0,
            };
            if (scarab > 0) return scarab;
        }
        uint[] minPower = { 1, 50, 100, 150, 200, 250, 300, 400 };
        for (int level = minPower.Length; level > 0; level--)
            if (power >= minPower[level - 1]) return level;
        return 0;
    }
}
