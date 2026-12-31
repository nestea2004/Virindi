namespace AcClient.Core.World.Character;

/// <summary>The six primary attributes (PropertyAttribute), as the server numbers them.</summary>
public enum AttributeId : uint
{
    Strength = 1,
    Endurance = 2,
    Quickness = 3,
    Coordination = 4,
    Focus = 5,
    Self = 6,
}

/// <summary>The three vitals, by their "maximum" ids (PropertyAttribute2nd): what RaiseVital names.</summary>
public enum VitalId : uint
{
    Health = 1,
    Stamina = 3,
    Mana = 5,
}

/// <summary>A skill's training (SkillAdvancementClass).</summary>
public enum SkillTraining : uint
{
    // The server's SkillAdvancementClass, as sent in PlayerDescription and PrivateUpdateSkill.
    Undefined = 0,
    Untrained = 1,
    Trained = 2,
    Specialized = 3,
}

/// <summary>A primary attribute: innate (starting) points plus ranks bought with experience.</summary>
public sealed class AttributeStat(AttributeId id)
{
    public AttributeId Id { get; } = id;
    public uint Ranks { get; internal set; }
    public uint Start { get; internal set; }
    public uint XpSpent { get; internal set; }
    public uint Base => Start + Ranks;
}

/// <summary>A vital: the maximum comes from attributes plus starting points and ranks; Current is the live value.</summary>
public sealed class VitalStat(VitalId id)
{
    public VitalId Id { get; } = id;
    public uint Ranks { get; internal set; }
    public uint Start { get; internal set; }
    public uint XpSpent { get; internal set; }
    public uint Current { get; internal set; }
}

/// <summary>A skill as the server describes it (Skill struct in PlayerDescription / PrivateUpdateSkill).</summary>
public sealed class SkillStat(uint id)
{
    public uint Id { get; } = id;
    public ushort Ranks { get; internal set; }
    public SkillTraining Training { get; internal set; }
    public uint XpSpent { get; internal set; }
    /// <summary>Free points from training/specialising (5 trained, 10 specialised in ACE) and augmentations.</summary>
    public uint InitLevel { get; internal set; }
    public uint ResistanceAtLastCheck { get; internal set; }
    public double LastUsed { get; internal set; }
}

/// <summary>
/// The player's full character sheet for the character window: attributes, vitals and skills
/// with their ranks and experience, plus level, experience and skill credits. Filled from
/// PlayerDescription and kept current by the PrivateUpdate* messages (see <see cref="CharacterMessages"/>).
/// Written on the network thread; readers on another thread should take <see cref="SyncRoot"/>.
/// </summary>
public sealed class CharacterStats
{
    // PropertyInt / PropertyInt64 ids the sheet tracks.
    public const uint PropTotalSkillCredits = 23, PropAvailableSkillCredits = 24, PropLevel = 25,
        PropGender = 113, PropAge = 125, PropHeritage = 188, PropCharacterTitle = 261, PropNumTitles = 262,
        PropDeaths = 43, PropContainersCapacity = 7;
    public const uint PropTotalXp = 1, PropAvailableXp = 2, PropAvailableLuminance = 6, PropMaximumLuminance = 7;
    public const uint PropPlayerKillerStatus = 134;
    /// <summary>ACE's own count of the experience passed up to the patron (AllegianceXPGenerated). Servers keep it to themselves unless changed to send it.</summary>
    public const uint PropPassedUpXp = 9001;
    public const uint PropName = 1; // PropertyString

    private readonly AttributeStat[] _attributes = Enum.GetValues<AttributeId>().Select(a => new AttributeStat(a)).ToArray();
    private readonly VitalStat[] _vitals = Enum.GetValues<VitalId>().Select(v => new VitalStat(v)).ToArray();
    private readonly Dictionary<uint, SkillStat> _skills = new();

    public object SyncRoot { get; } = new();

    public string Name { get; set; } = "";
    public int Level { get; set; }
    /// <summary>The server is DreamWeave, whose own level chart goes on past the client's table.</summary>
    public bool LevelsGoOn { get; set; }
    /// <summary>Heritage group: 1 Aluvian, 2 Gharu'ndim, 3 Sho, 4 Viamontian, ...; 0 unknown.</summary>
    public int Heritage { get; set; }
    /// <summary>1 male, 2 female; 0 unknown.</summary>
    public int Gender { get; set; }
    public int TitleId { get; set; }
    public int TitleCount { get; set; }
    public int Deaths { get; set; }
    /// <summary>Seconds played (PropertyInt Age).</summary>
    public int Age { get; set; }

    /// <summary>
    /// Side-pack slots (PropertyInt ContainersCapacity): how many packs and foci the main pack
    /// holds, 7 plus the extra-pack-slot augmentation. Null until the server says.
    /// </summary>
    public int? PackSlots { get; set; }
    public long TotalXp { get; set; }
    /// <summary>Experience not yet spent on anything.</summary>
    public long UnassignedXp { get; set; }
    public int SkillCredits { get; set; }
    public int TotalSkillCredits { get; set; }

    /// <summary>
    /// Per-skill bonuses from enchantments, set by whoever tracks them (the server does not send
    /// buffed skill values). Empty means buffed equals base.
    /// </summary>
    public Dictionary<uint, int> SkillBonuses { get; } = new();

    /// <summary>Attribute bonuses from enchantments, likewise (current = base + bonus).</summary>
    public Dictionary<AttributeId, int> AttributeBonuses { get; } = new();

    /// <summary>An attribute with known buffs applied.</summary>
    public uint AttributeCurrent(AttributeId id) =>
        (uint)Math.Max(0, Attribute(id).Base + (long)AttributeBonuses.GetValueOrDefault(id));

    /// <summary>True once a PlayerDescription has been read.</summary>
    public bool Loaded { get; set; }

    /// <summary>Anything on the sheet changed. Raised on the thread that applied the change (the network thread).</summary>
    public event Action? CharacterChanged;

    public void NotifyChanged() => CharacterChanged?.Invoke();

    public IReadOnlyList<AttributeStat> Attributes => _attributes;
    public IReadOnlyList<VitalStat> Vitals => _vitals;
    public IReadOnlyDictionary<uint, SkillStat> Skills => _skills;

    public AttributeStat Attribute(AttributeId id) => _attributes[(int)id - 1];
    public VitalStat Vital(VitalId id) => _vitals[((int)id - 1) / 2];

    /// <summary>The vital matching any of its ids (1/2 health, 3/4 stamina, 5/6 mana); null otherwise.</summary>
    public VitalStat? VitalByAnyId(uint id) => id is >= 1 and <= 6 ? _vitals[(id - 1) / 2] : null;

    public SkillStat Skill(uint id)
    {
        if (!_skills.TryGetValue(id, out var skill)) _skills[id] = skill = new SkillStat(id);
        return skill;
    }

    public SkillStat? FindSkill(uint id) => _skills.GetValueOrDefault(id);

    /// <summary>Maximum of a vital before buffs: Health = Endurance / 2, Stamina = Endurance, Mana = Self, plus start and ranks.</summary>
    public uint VitalMax(VitalId id)
    {
        var v = Vital(id);
        uint fromAttributes = id switch
        {
            VitalId.Health => (uint)Math.Round(Attribute(AttributeId.Endurance).Base / 2.0, MidpointRounding.AwayFromZero),
            VitalId.Stamina => Attribute(AttributeId.Endurance).Base,
            _ => Attribute(AttributeId.Self).Base,
        };
        return fromAttributes + v.Start + v.Ranks;
    }

    /// <summary>A skill's base level: the attribute formula (if trained or usable untrained) + init level + ranks.</summary>
    public uint SkillBase(uint id, SkillInfo? info)
    {
        var s = FindSkill(id);
        var training = s?.Training ?? SkillTraining.Untrained;
        bool usable = training is SkillTraining.Trained or SkillTraining.Specialized
            || (training == SkillTraining.Untrained && (info?.UsableUntrained ?? false));
        uint total = usable && info is not null ? info.Formula.Evaluate(a => Attribute(a).Base) : 0;
        return total + (s?.InitLevel ?? 0) + (s?.Ranks ?? 0u);
    }

    /// <summary>Base level plus any known enchantment bonus (never below zero).</summary>
    public uint SkillBuffed(uint id, SkillInfo? info) =>
        (uint)Math.Max(0, SkillBase(id, info) + (long)SkillBonuses.GetValueOrDefault(id));

    // ------------------------------------------------------------------ updates

    public void SetAttribute(AttributeId id, uint ranks, uint start, uint xp)
    {
        if (id is < AttributeId.Strength or > AttributeId.Self) return;
        var a = Attribute(id);
        a.Ranks = ranks; a.Start = start; a.XpSpent = xp;
    }

    public void SetVital(uint id, uint ranks, uint start, uint xp, uint? current)
    {
        if (VitalByAnyId(id) is not { } v) return;
        v.Ranks = ranks; v.Start = start; v.XpSpent = xp;
        if (current is { } c) v.Current = c;
    }

    public void SetVitalCurrent(uint id, uint current)
    {
        if (VitalByAnyId(id) is { } v) v.Current = current;
    }

    public void SetSkill(uint id, ushort ranks, SkillTraining training, uint xp, uint init, uint resistance, double lastUsed)
    {
        var s = Skill(id);
        s.Ranks = ranks; s.Training = training; s.XpSpent = xp; s.InitLevel = init;
        s.ResistanceAtLastCheck = resistance; s.LastUsed = lastUsed;
    }

    private readonly Dictionary<uint, int> _ints = new();

    /// <summary>Every PropertyInt the server has sent for the character (birth, masteries, augmentations...).</summary>
    public IReadOnlyDictionary<uint, int> Ints => _ints;

    /// <summary>One PropertyInt, or null when the server never sent it.</summary>
    public int? Int(uint key) => _ints.TryGetValue(key, out int v) ? v : null;

    /// <summary>Applies a PropertyInt (all are kept in <see cref="Ints"/>); false if the sheet has no field of its own for it.</summary>
    public bool SetPropertyInt(uint key, int value)
    {
        _ints[key] = value;
        switch (key)
        {
            case PropLevel: Level = value; return true;
            case PropAvailableSkillCredits: SkillCredits = value; return true;
            case PropTotalSkillCredits: TotalSkillCredits = value; return true;
            case PropHeritage: Heritage = value; return true;
            case PropGender: Gender = value; return true;
            case PropCharacterTitle: TitleId = value; return true;
            case PropNumTitles: TitleCount = value; return true;
            case PropDeaths: Deaths = value; return true;
            case PropAge: Age = value; return true;
            case PropContainersCapacity: PackSlots = value; return true;
            case Society.FactionProperty or Society.CelestialHandProperty or Society.EldrytchWebProperty or Society.RadiantBloodProperty: return true;
            default: return false;
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, long> _longs = new();

    /// <summary>A long property the server has sent for the player (luminance is 6), or null.</summary>
    public long? Int64(uint key) => _longs.TryGetValue(key, out long v) ? v : null;

    /// <summary>Applies a PropertyInt64 the sheet cares about; false if it ignores it.</summary>
    public bool SetPropertyInt64(uint key, long value)
    {
        _longs[key] = value;
        switch (key)
        {
            case PropTotalXp: TotalXp = value; return true;
            case PropAvailableXp: UnassignedXp = value; return true;
            default: return false;
        }
    }

    internal void ClearSkills() => _skills.Clear();

    public static string HeritageName(int heritage) => heritage switch
    {
        1 => "Aluvian", 2 => "Gharu'ndim", 3 => "Sho", 4 => "Viamontian", 5 => "Umbraen",
        6 => "Gearknight", 7 => "Tumerok", 8 => "Lugian", 9 => "Empyrean", 10 => "Penumbraen",
        11 => "Undead", 12 => "Olthoi", 13 => "Olthoi Acid",
        _ => "",
    };
}
