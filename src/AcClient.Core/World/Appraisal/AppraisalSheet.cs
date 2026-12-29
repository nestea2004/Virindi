using System.Globalization;
using System.Text.RegularExpressions;

namespace AcClient.Core.World.Appraisal;

/// <summary>One protection line on armour: the damage type, the word for it, the effective armour level.</summary>
public readonly record struct Protection(string Element, string Word, int Value, float Mod);

/// <summary>A spell on the item, as the inspect card lists it.</summary>
/// <param name="Role">"cast on use", "cast on hit" or "" for a spell the item gives while worn.</param>
public readonly record struct SheetSpell(uint Id, string Name, string Role, bool Cantrip);

/// <summary>A requirement line: "Base Void Magic to wield" 385.</summary>
public readonly record struct Requirement(string Text, string Value);

/// <summary>
/// The pieces of the inspect card worked out from an appraisal: words, groupings and the
/// numbers a player reads (armour ratings, workmanship, properties, requirements, tags).
/// </summary>
public static class AppraisalSheet
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const uint ClothingPriority = 4, GemCount = 177, GemType = 178, SlayerCreatureType = 166;

    // ------------------------------------------------------------------ header

    /// <summary>"Covers Chest, Upper Arms, Lower Arms" for armour and clothing; null otherwise.</summary>
    public static string? Coverage(ItemAppraisal a)
    {
        uint mask = (uint)(a.Int(ClothingPriority) ?? 0);
        if (mask == 0) return null;
        (uint Bits, string Name)[] parts =
        {
            (0x4000, "Head"), (0x0408, "Chest"), (0x0810, "Abdomen"), (0x1020, "Upper Arms"), (0x2040, "Lower Arms"),
            (0x8000, "Hands"), (0x0102, "Upper Legs"), (0x0204, "Lower Legs"), (0x10000, "Feet"),
        };
        var names = parts.Where(p => (mask & p.Bits) != 0).Select(p => p.Name).ToList();
        return names.Count == 0 ? null : "Covers " + string.Join(", ", names);
    }

    /// <summary>"Caster · Aquamarine · Utterly flawless (8)".</summary>
    public static string Subtitle(ItemAppraisal a)
    {
        var parts = new List<string> { AppraisalText.Kind(a) };
        if (a.Int(Prop.Int.MaterialType) is int m and > 0) parts.Add(AppraisalText.MaterialName(m));
        if (a.Int(Prop.Int.ItemWorkmanship) is int w and > 0) parts.Add($"{WorkmanshipWord(w)} ({w})");
        return string.Join(" · ", parts);
    }

    public static string WorkmanshipWord(int w) => w switch
    {
        <= 1 => "Poorly crafted", 2 => "Well-crafted", 3 => "Finely crafted", 4 => "Exquisitely crafted", 5 => "Magnificent",
        6 => "Nearly flawless", 7 => "Flawless", 8 => "Utterly flawless", 9 => "Incomparable", _ => "Priceless",
    };

    // ------------------------------------------------------------------ armour

    /// <summary>Protection against each damage type: the word for its modifier and the armour level it gives.</summary>
    public static List<Protection> Protections(ItemAppraisal a)
    {
        var list = new List<Protection>();
        if (a.Armor is not { } p || a.Int(Prop.Int.ArmorLevel) is not int al || al <= 0) return list;
        void Add(string element, float mod) => list.Add(new Protection(element, ArmorWord(mod), (int)Math.Round(mod * al), mod));
        Add("Slash", p.Slash); Add("Pierce", p.Pierce); Add("Bludgeon", p.Bludgeon); Add("Fire", p.Fire);
        Add("Cold", p.Cold); Add("Acid", p.Acid); Add("Lightning", p.Lightning); Add("Nether", p.Nether);
        return list;
    }

    /// <summary>The retail words for an armour modifier.</summary>
    public static string ArmorWord(float mod) => mod switch
    {
        < 0.4f => "Poor", < 0.8f => "Below Average", < 1.2f => "Average", < 1.6f => "Above Average", < 2.0f => "Excellent",
        _ => "Unparalleled",
    };

    // ------------------------------------------------------------------ ratings and properties

    /// <summary>Gear ratings for the tiles: (short label, value). Vitality is separate.</summary>
    public static List<(string Label, int Value)> Ratings(ItemAppraisal a)
    {
        var list = new List<(string, int)>();
        void Add(uint key, string label) { if (a.Int(key) is int v and > 0) list.Add((label, v)); }
        Add(Prop.Int.GearDamage, "Damage");
        Add(Prop.Int.GearDamageResist, "Dmg Resist");
        Add(Prop.Int.GearCrit, "Crit");
        Add(Prop.Int.GearCritDamage, "Crit Dmg");
        Add(Prop.Int.GearCritResist, "Crit Resist");
        Add(Prop.Int.GearCritDamageResist, "Crit Dmg Res");
        Add(Prop.Int.GearHealingBoost, "Heal Boost");
        return list;
    }

    /// <summary>A caster's elemental bonus against monsters and against players (half, in PvP).</summary>
    public static (string Element, double VsMonsters, double VsPlayers)? CasterBonus(ItemAppraisal a)
    {
        if (a.Float(Prop.Float.ElementalDamageMod) is not double mod || mod <= 1) return null;
        string element = ElementName((uint)(a.Int(Prop.Int.DamageType) ?? 0));
        double bonus = mod - 1;
        return (element, bonus, bonus / 2);
    }

    /// <summary>Special properties: slayers, rending, crushing blow, biting strike, cleaving...</summary>
    public static List<(string Name, string Value)> Properties(ItemAppraisal a)
    {
        var list = new List<(string, string)>();
        if (a.Float(Prop.Float.SlayerDamageBonus) is double slayer and > 1)
            list.Add(($"{CreatureTypeName(a.Int(SlayerCreatureType) ?? 0)} Slayer", $"{slayer.ToString("0.##", Inv)}x Damage"));
        uint imbue = (uint)(a.Int(Prop.Int.ImbuedEffect) ?? 0);
        (uint Bit, string Name, string Value)[] imbues =
        {
            (0x1, "Critical Strike", "Raised critical chance"), (0x2, "Crippling Blow", "Raised critical damage"),
            (0x4, "Armor Rending", "Ignores armor"), (0x8, "Slash Rending", "Raised Slash damage"),
            (0x10, "Pierce Rending", "Raised Pierce damage"), (0x20, "Bludgeon Rending", "Raised Bludgeon damage"),
            (0x40, "Acid Rending", "Raised Acid damage"), (0x80, "Cold Rending", "Raised Cold damage"),
            (0x100, "Lightning Rending", "Raised Lightning damage"), (0x200, "Fire Rending", "Raised Fire damage"),
            (0x4000, "Nether Rending", "Raised Void damage"),
            (0x400, "Melee Defense", "Imbued"), (0x800, "Missile Defense", "Imbued"), (0x1000, "Magic Defense", "Imbued"),
        };
        foreach (var (bit, name, value) in imbues) if ((imbue & bit) != 0) list.Add((name, value));
        if (a.Float(Prop.Float.CriticalMultiplier) is double crush and > 1) list.Add(("Crushing Blow", $"{crush.ToString("0.##", Inv)}x Critical Damage"));
        if (a.Float(Prop.Float.CriticalFrequency) is double bite and > 0) list.Add(("Biting Strike", $"{Pct(bite)}% Critical Chance"));
        if (a.Float(Prop.Float.IgnoreArmor) is double cleave and > 0 and < 1) list.Add(("Armor Cleaving", $"{Pct(1 - cleave)}% Armor Ignored"));
        if (a.Float(Prop.Float.IgnoreShield) is double shield and > 0) list.Add(("Shield Cleaving", $"{Pct(shield)}% Shield Ignored"));
        if (a.Float(Prop.Float.AbsorbMagicDamage) is double absorb and > 0) list.Add(("Magic Absorbing", $"{Pct(absorb)}% Absorbed"));
        return list;
    }

    /// <summary>Small badges: Imbued, Tinkered: 17, Crafted by X, Rubies: 4, Bonded, Attuned...</summary>
    public static List<string> Tags(ItemAppraisal a)
    {
        var tags = new List<string>();
        if (a.Int(Prop.Int.ImbuedEffect) is int imbue and not 0) tags.Add("Imbued");
        if (a.Int(Prop.Int.NumTimesTinkered) is int tinks and > 0) tags.Add($"Tinkered: {tinks}");
        if (a.String(Prop.Str.CraftsmanName) is { } maker) tags.Add($"Crafted by {maker}");
        if (a.Int(GemCount) is int gems and > 0 && a.Int(GemType) is int gemType and > 0)
            tags.Add($"{Plural(AppraisalText.MaterialName(gemType))}: {gems}");
        if (a.Int(Prop.Int.Bonded) is int bonded and > 0) tags.Add("Bonded");
        if (a.Int(Prop.Int.Bonded) is int destroyed and < 0) tags.Add("Destroyed on death");
        if (a.Int(Prop.Int.Attuned) is int attuned and > 0) tags.Add("Attuned");
        if (a.Bools.TryGetValue(91, out bool retained) && retained) tags.Add("Retained");
        if (a.Bools.TryGetValue(100, out bool dyeable) && dyeable) tags.Add("Dyeable");
        if (a.Int(Prop.Int.EquipmentSetId) is int set and > 0) tags.Add(SetLabel(set));
        return tags;
    }

    // ------------------------------------------------------------------ magic

    /// <summary>The item's own spells (not enchantments on it), in the server's order, with what triggers them.</summary>
    public static List<SheetSpell> Spells(ItemAppraisal a, Func<uint, string?> spellName)
    {
        uint onUse = a.DataId(Prop.Did.Spell) ?? 0, onHit = a.DataId(Prop.Did.ProcSpell) ?? 0;
        var list = new List<SheetSpell>();
        foreach (uint id in a.Spells)
        {
            if ((id & ItemAppraisal.ActiveEnchantment) != 0) continue;
            string name = spellName(id) ?? $"Spell {id}";
            string role = id == onUse && onUse != 0 ? "cast on use" : id == onHit && onHit != 0 ? "cast on hit" : "";
            list.Add(new SheetSpell(id, name, role, AppraisalText.IsCantrip(name)));
        }
        return list;
    }

    /// <summary>Enchantments on the item now: how many, and a short summary ("Banes (7), Impenetrability").</summary>
    public static (int Count, string Summary) Enchantments(ItemAppraisal a, Func<uint, string?> spellName)
    {
        var names = a.Spells.Where(id => (id & ItemAppraisal.ActiveEnchantment) != 0)
            .Select(id => spellName(id & ~ItemAppraisal.ActiveEnchantment) ?? "").Where(n => n != "").ToList();
        if (names.Count == 0) return (0, "");
        var groups = names.Select(Family).GroupBy(f => f).Select(g => g.Count() > 1 ? $"{Plural(g.Key)} ({g.Count()})" : g.Key);
        return (names.Count, string.Join(", ", groups));
    }

    /// <summary>A spell's family: "Acid Bane Other VI" -> "Bane", "Impenetrability VII" -> "Impenetrability".</summary>
    public static string Family(string name)
    {
        string bare = Regex.Replace(name, @"\s+(Self|Other)?\s*(I|II|III|IV|V|VI|VII|VIII)$", "").Trim();
        bare = Regex.Replace(bare, @"\s+(Self|Other)$", "").Trim();
        if (bare.EndsWith(" Bane")) return "Bane";
        return bare;
    }

    /// <summary>"1 point per 30 seconds" from the mana rate (negative: mana used per second).</summary>
    public static string? ManaCost(ItemAppraisal a) =>
        a.Float(Prop.Float.ManaRate) is double rate and < 0 ? $"1 point per {(-1 / rate).ToString("0", Inv)} seconds" : null;

    // ------------------------------------------------------------------ requirements

    /// <summary>"Base Void Magic to wield" 385, "Arcane Lore to activate" 300, "Level to wield" 150...</summary>
    public static List<Requirement> Requirements(ItemAppraisal a)
    {
        var list = new List<Requirement>();
        foreach (var (req, skill, diff) in new[]
                 {
                     (Prop.Int.WieldRequirements, Prop.Int.WieldSkillType, Prop.Int.WieldDifficulty),
                     (Prop.Int.WieldRequirements2, Prop.Int.WieldSkillType2, Prop.Int.WieldDifficulty2),
                 })
        {
            if (a.Int(req) is not int kind || kind == 0) continue;
            int s = a.Int(skill) ?? 0, d = a.Int(diff) ?? 0;
            string skillName = AppraisalText.SkillName((uint)s) ?? $"Skill {s}";
            Requirement? r = kind switch
            {
                1 => new($"{skillName} to wield", d.ToString(Inv)),
                2 => new($"Base {skillName} to wield", d.ToString(Inv)),
                3 => new($"{Attribute(s)} to wield", d.ToString(Inv)),
                4 => new($"Base {Attribute(s)} to wield", d.ToString(Inv)),
                7 => new("Level to wield", d.ToString(Inv)),
                8 => new($"{skillName} to wield", d >= 3 ? "Specialized" : "Trained"),
                _ => null,
            };
            if (r is { } found) list.Add(found);
        }
        if (a.Int(Prop.Int.ItemDifficulty) is int lore and > 0) list.Add(new("Arcane Lore to activate", lore.ToString(Inv)));
        if (a.Int(Prop.Int.ItemSkillLevelLimit) is int level and > 0)
        {
            string skill = a.DataId(Prop.Did.ItemSkillLimit) is uint id && AppraisalText.SkillName(id) is { } n ? n : "Skill";
            list.Add(new($"{skill} to activate", level.ToString(Inv)));
        }
        if (a.Int(Prop.Int.ItemAllegianceRankLimit) is int rank and > 0) list.Add(new("Allegiance rank", rank.ToString(Inv)));
        if (a.String(Prop.Str.HeritageRestriction) is { } heritage) list.Add(new("Heritage", heritage));
        return list;
    }

    // ------------------------------------------------------------------ words

    private static string Attribute(int id) => id switch
    {
        1 => "Strength", 2 => "Endurance", 3 => "Quickness", 4 => "Coordination", 5 => "Focus", 6 => "Self", _ => "Attribute",
    };

    public static string ElementName(uint type) => type switch
    {
        0x1 => "Slash", 0x2 => "Pierce", 0x4 => "Bludgeon", 0x8 => "Cold", 0x10 => "Fire", 0x20 => "Acid", 0x40 => "Lightning",
        0x400 => "Nether", _ => "Elemental",
    };

    private static string Plural(string word) =>
        word.EndsWith("y") && !word.EndsWith("ey") ? word[..^1] + "ies" : word.EndsWith("s") ? word : word + "s";

    private static string Pct(double fraction) => Math.Round(fraction * 100).ToString("0", Inv);

    private static readonly string[] CreatureTypes =
    {
        "", "Olthoi", "Banderling", "Drudge", "Mosswart", "Lugian", "Tumerok", "Mite", "Tusker", "Phyntos Wasp", "Rat", "Auroch",
        "Cow", "Golem", "Undead", "Gromnie", "Reedshark", "Armoredillo", "Fae", "Virindi", "Wisp", "Knathtead", "Shadow",
        "Mattekar", "Mumiyah", "Rabbit", "Sclavus", "Shallows Shark", "Monouga", "Zefir", "Skeleton", "Human", "Shreth",
        "Chittick", "Moarsman", "Olthoi Larvae", "Slithis", "Deru", "Fire Elemental", "Snowman", "Unknown", "Bunny",
        "Lightning Elemental", "Rockslide", "Grievver", "Niffis", "Ursuin", "Crystal", "Hollow Minion", "Scarecrow", "Idol",
        "Empyrean", "Hopeslayer", "Doll", "Marionette", "Carenzi", "Siraluun", "Aun Tumerok", "Hea Tumerok", "Simulacrum",
        "Acid Elemental", "Frost Elemental", "Elemental", "Statue", "Wall", "Altered Human", "Device", "Harbinger",
        "Dark Sarcophagus", "Chicken", "Gotrok Lugian", "Margul", "Bleached Rabbit", "Nasty Rabbit", "Grimacing Rabbit",
        "Burun", "Target", "Ghost", "Fiun", "Eater", "Penguin", "Ruschk", "Thrungus", "Viamontian Knight", "Remoran", "Swarm",
        "Moar", "Enchanted Arms", "Sleech", "Mukkir", "Merwart", "Food", "Paradox Olthoi", "Harvest", "Energy", "Apparition",
        "Aerbax", "Touched", "Blighted Moarsman", "Gear Knight", "Gurog", "Anekshay",
    };

    /// <summary>"Set #35: Sigil of Defense", or just "Set #57" for a set without a name.</summary>
    public static string SetLabel(int id) => SetName(id) is var name && name[0] == '#' ? $"Set {name}" : $"Set #{id}: {name}";

    /// <summary>Armour set names (ACE's EquipmentSet numbers) for the ones loot commonly carries.</summary>
    public static string SetName(int id) => id switch
    {
        4 => "Carraida's Benediction", 5 => "Noble Relic", 6 => "Ancient Relic", 7 => "Alduressa Relic", 8 => "Ninja",
        9 => "Empyrean Rings", 10 => "Arm, Mind, Heart", 13 => "Soldier's", 14 => "Adept's", 15 => "Archer's",
        16 => "Defender's", 17 => "Tinker's", 18 => "Crafter's", 19 => "Hearty", 20 => "Dexterous", 21 => "Wise",
        22 => "Swift", 23 => "Hardened", 24 => "Reinforced", 25 => "Interlocking", 26 => "Flameproof", 27 => "Acidproof",
        28 => "Coldproof", 29 => "Lightningproof",
        // The retail client's words.
        11 => "Coat of Perfect Light", 12 => "Leggings of Perfect Light", 30 => "Dedication", 31 => "Gladiatorial Clothing",
        32 => "Ceremonial Clothing", 33 => "Protective Clothing", 35 => "Sigil of Defense", 36 => "Sigil of Destruction",
        37 => "Sigil of Fury", 38 => "Sigil of Growth", 39 => "Sigil of Vigor", 40 => "Heroic Protector", 41 => "Heroic Destroyer",
        >= 49 and <= 88 when Weaves[id - 49] is { } weave => $"Weave of {weave}",
        89 => "Shou-jen Shozoku", 90 => "Weave of Summoning", 91 => "Shrouded Soul", 92 => "Darkened Mind", 93 => "Clouded Spirit",
        >= 94 and <= 129 => $"{new[] { "Minor", "Major", "Blackfire" }[(id - 94) / 12]} {new[] { "Stinging", "Sparking", "Smoldering", "Shivering" }[(id - 94) % 4]} "
            + new[] { "Shrouded Soul", "Darkened Mind", "Clouded Spirit" }[(id - 94) % 12 / 4],
        130 => "Shimmering Shadows",
        _ => $"#{id}",
    };

    /// <summary>What cloaks are woven for, sets 49 to 88; null for skills that were merged into others.</summary>
    private static readonly string?[] Weaves =
    [
        "Alchemy", "Arcane Lore", "Armor Tinkering", "Assess Person", "Light Weapons", "Missile Weapons", "Cooking", "Creature Enchantment",
        null, "Finesse Weapons", "Deception", "Fletching", "Healing", "Item Enchantment", "Item Tinkering", "Leadership", "Life Magic",
        "Loyalty", null, "Magic Defense", "Magic Item Tinkering", "Mana Conversion", "Melee Defense", "Missile Defense", "Salvaging",
        null, null, "Heavy Weapons", null, "Two Handed Combat", null, "Void Magic", "War Magic", "Weapon Tinkering", "Assess Creature",
        "Dirty Fighting", "Dual Wield", "Recklessness", "Shield", "Sneak Attack",
    ];

    public static string CreatureTypeName(int id) => id > 0 && id < CreatureTypes.Length ? CreatureTypes[id] : "Creature";
}
