using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AcClient.Core.World.Appraisal;

/// <summary>A label and its value, for the inspect window's columns.</summary>
public readonly record struct StatRow(string Label, string Value, bool Raised = false);

/// <summary>A spell on an item: its short name, whether it is a cantrip, and whether it is an enchantment now on it.</summary>
public readonly record struct SpellRow(string Name, bool Cantrip, bool Active);

/// <summary>
/// Turns an appraisal into text: the physical stats and the magic properties of the inspect
/// window, and the one-line summary printed to chat.
/// </summary>
public static class AppraisalText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ the one-liner

    /// <summary>
    /// A one-line summary, e.g. "Elysa's Aim of Shadows (Bow), +22, +175%, 22%md, Missile Weapon Mastery Other V,
    /// Missile Weapons 370, Diff 10". <paramref name="spellName"/> gives spell names by id.
    /// </summary>
    public static string Summary(ItemAppraisal a, string name, Func<uint, string?> spellName)
    {
        var parts = new List<string> { $"{name} ({Kind(a)})" };
        var w = a.Weapon;
        var type = (ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? 0);

        if (a.Int(Prop.Int.ArmorLevel) is int al and > 0) parts.Add($"AL {al}");
        if (w is not null && type.HasFlag(ItemType.MeleeWeapon) && w.Damage > 0) parts.Add(DamageRange(w));
        if (type.HasFlag(ItemType.MissileWeapon))
        {
            if (a.Int(Prop.Int.ElementalDamageBonus) is int elemental and > 0) parts.Add($"+{elemental}");
            if (w is { DamageMod: > 1 }) parts.Add($"+{Pct(w.DamageMod - 1)}%");
        }
        if (a.Float(Prop.Float.ElementalDamageMod) is double casterBonus and > 1) parts.Add($"+{Pct(casterBonus - 1)}%dmg");
        if (w is { Offense: > 1 }) parts.Add($"{Pct(w.Offense - 1)}%a");
        if (a.Float(Prop.Float.WeaponDefense) is double md and > 1) parts.Add($"{Pct(md - 1)}%md");
        if (a.Float(Prop.Float.WeaponMissileDefense) is double mi and > 1) parts.Add($"{Pct(mi - 1)}%mi");
        if (a.Float(Prop.Float.WeaponMagicDefense) is double mg and > 1) parts.Add($"{Pct(mg - 1)}%mag");
        if (a.Float(Prop.Float.ManaConversionMod) is double mc and > 0) parts.Add($"{Pct(mc)}%mc");
        string ratings = Ratings(a);
        if (ratings != "") parts.Add(ratings);
        if (Imbue(a) is { } imbue) parts.Add(imbue);
        if (a.Int(Prop.Int.NumTimesTinkered) is int tinks and > 0) parts.Add($"Tinks {tinks}");

        if (ItemLevel.Of(a) is { } level) parts.Add($"Item Level {level.Level}/{level.Max}");

        foreach (uint id in a.Spells)
            if ((id & ItemAppraisal.ActiveEnchantment) == 0 && spellName(id) is { } spell) parts.Add(spell);

        foreach (var req in WieldRequirements(a)) parts.Add(req);
        if (a.Int(Prop.Int.ItemDifficulty) is int diff and > 0) parts.Add($"Diff {diff}");
        return string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ physical column

    /// <summary>Everything about the object itself: what it is, its numbers, who can use it.</summary>
    public static List<StatRow> Physical(ItemAppraisal a)
    {
        var rows = new List<StatRow>();
        var type = (ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? 0);
        var w = a.Weapon;

        rows.Add(new("Type", Kind(a)));
        if (a.Int(Prop.Int.MaterialType) is int material and > 0) rows.Add(new("Material", MaterialName(material)));
        if (a.Int(Prop.Int.ItemWorkmanship) is int work and > 0)
        {
            string from = a.Int(Prop.Int.NumItemsInMaterial) is int n and > 1 ? $" ({n} items)" : "";
            rows.Add(new("Workmanship", work.ToString(Inv) + from));
        }

        if (a.Int(Prop.Int.ArmorLevel) is int al and > 0)
        {
            rows.Add(new("Armor Level", al.ToString(Inv), a.ArmorHighlight != 0));
            if (a.Armor is { } p)
            {
                rows.Add(new("  Slash / Pierce", $"{Ar(p.Slash, al)} / {Ar(p.Pierce, al)}"));
                rows.Add(new("  Bludge / Fire", $"{Ar(p.Bludgeon, al)} / {Ar(p.Fire, al)}"));
                rows.Add(new("  Cold / Acid", $"{Ar(p.Cold, al)} / {Ar(p.Acid, al)}"));
                rows.Add(new("  Lightning", Ar(p.Lightning, al)));
            }
        }

        if (w is not null)
        {
            string element = DamageTypeName(w.DamageType);
            if (type.HasFlag(ItemType.MeleeWeapon) && w.Damage > 0)
                rows.Add(new("Damage", DamageRange(w) + (element != "" ? $" {element}" : "")));
            if (type.HasFlag(ItemType.MissileWeapon))
            {
                if (a.Int(Prop.Int.ElementalDamageBonus) is int elemental and > 0) rows.Add(new("Elemental Bonus", $"+{elemental}"));
                if (w.DamageMod > 1) rows.Add(new("Damage Bonus", $"+{Pct(w.DamageMod - 1)}%"));
            }
            if (w.Speed > 0) rows.Add(new("Speed", $"{SpeedName(w.Speed)} ({w.Speed})"));
            if (w.Offense > 1) rows.Add(new("Attack Bonus", $"+{Pct(w.Offense - 1)}%"));
            if (w.Skill != 0 && SkillName(w.Skill) is { } skill && !WieldRequirements(a).Any(r => r.StartsWith(skill)))
                rows.Add(new("Skill", skill)); // the wield line already names it otherwise
        }
        if (a.Float(Prop.Float.ElementalDamageMod) is double casterBonus and > 1) rows.Add(new("Elemental Damage", $"+{Pct(casterBonus - 1)}%"));
        if (a.Float(Prop.Float.WeaponDefense) is double md and > 1) rows.Add(new("Melee Defense", $"+{Pct(md - 1)}%"));
        if (a.Float(Prop.Float.WeaponMissileDefense) is double mi and > 1) rows.Add(new("Missile Defense", $"+{Pct(mi - 1)}%"));
        if (a.Float(Prop.Float.WeaponMagicDefense) is double mg and > 1) rows.Add(new("Magic Defense", $"+{Pct(mg - 1)}%"));
        if (a.Float(Prop.Float.ManaConversionMod) is double mc and > 0) rows.Add(new("Mana Conversion", $"+{Pct(mc)}%"));
        if (a.Float(Prop.Float.CriticalFrequency) is double crit and > 0) rows.Add(new("Crit Chance", $"{Pct(crit)}%"));
        if (a.Float(Prop.Float.CriticalMultiplier) is double critX and > 1) rows.Add(new("Crit Damage", $"x{critX.ToString("0.##", Inv)}"));
        if (a.Float(Prop.Float.IgnoreArmor) is double ignore and > 0 and < 1) rows.Add(new("Armor Cleaving", $"{Pct(1 - ignore)}%"));
        string ratings = Ratings(a, longForm: true);
        if (ratings != "") rows.Add(new("Ratings", ratings));
        if (Imbue(a) is { } imbue) rows.Add(new("Imbued", imbue));
        if (a.Int(Prop.Int.NumTimesTinkered) is int tinks and > 0) rows.Add(new("Tinkered", $"{tinks}x"));

        if (a.Int(Prop.Int.Value) is int value) rows.Add(new("Value", value.ToString("N0", Inv)));
        if (a.Int(Prop.Int.EncumbranceVal) is int burden) rows.Add(new("Burden", burden.ToString("N0", Inv)));
        if (a.Int(Prop.Int.MaxStructure) is int maxUses and > 0) rows.Add(new("Uses", $"{a.Int(Prop.Int.Structure) ?? 0} / {maxUses}"));
        if (a.Int(Prop.Int.MaxStackSize) is int maxStack and > 1) rows.Add(new("Stack", $"{a.Int(Prop.Int.StackSize) ?? 1} / {maxStack}"));

        foreach (var req in WieldRequirements(a)) rows.Add(new("Wield", req));
        if (a.Int(Prop.Int.ItemAllegianceRankLimit) is int rank and > 0) rows.Add(new("Allegiance Rank", rank.ToString(Inv)));
        if (a.String(Prop.Str.HeritageRestriction) is { } heritage) rows.Add(new("Heritage", heritage));
        if (a.Int(Prop.Int.Bonded) is int bonded and not 0) rows.Add(new("Bonded", bonded > 0 ? "Bonded" : "Destroyed on death"));
        if (a.Int(Prop.Int.Attuned) is int attuned and > 0) rows.Add(new("Attuned", "Can't be given away"));
        if (a.Int(Prop.Int.RemainingLifespan) is int life and > 0) rows.Add(new("Lifespan", Duration(life)));
        return rows;
    }

    // ------------------------------------------------------------------ magic column

    /// <summary>Spells (shortened, cantrips flagged, enchantments now on it last), then the numbers to use them.</summary>
    public static List<SpellRow> Spells(ItemAppraisal a, Func<uint, string?> spellName)
    {
        var rows = new List<SpellRow>();
        foreach (bool active in new[] { false, true })
            foreach (uint raw in a.Spells)
            {
                if (((raw & ItemAppraisal.ActiveEnchantment) != 0) != active) continue;
                uint id = raw & ~ItemAppraisal.ActiveEnchantment;
                string name = spellName(id) ?? $"Spell {id}";
                rows.Add(new SpellRow(ShortSpellName(name), IsCantrip(name), active));
            }
        return rows;
    }

    /// <summary>What it takes to use the magic: mana, difficulty, activation skill, spellcraft.</summary>
    public static List<StatRow> MagicStats(ItemAppraisal a)
    {
        var rows = new List<StatRow>();
        if (a.Int(Prop.Int.ItemMaxMana) is int max and > 0) rows.Add(new("Mana", $"{a.Int(Prop.Int.ItemCurMana) ?? 0} / {max}"));
        if (a.Float(Prop.Float.ManaRate) is double rate and < 0) rows.Add(new("Mana Cost", $"1 per {(-1 / rate).ToString("0", Inv)}s"));
        if (a.Int(Prop.Int.ItemSpellcraft) is int craft and > 0) rows.Add(new("Spellcraft", craft.ToString(Inv)));
        if (a.Int(Prop.Int.ItemDifficulty) is int diff and > 0) rows.Add(new("Arcane Lore", diff.ToString(Inv)));
        if (a.Int(Prop.Int.ItemSkillLevelLimit) is int level and > 0)
        {
            string skill = a.DataId(Prop.Did.ItemSkillLimit) is uint s && SkillName(s) is { } n ? n : "Skill";
            rows.Add(new("Activation", $"{skill} {level}"));
        }
        if (a.Float(Prop.Float.ProcSpellRate) is double proc and > 0) rows.Add(new("Proc Chance", $"{Pct(proc)}%"));
        return rows;
    }

    /// <summary>The words about it: description, use, inscription and who made or tinkered it.</summary>
    public static List<string> Notes(ItemAppraisal a)
    {
        var notes = new List<string>();
        if ((a.String(Prop.Str.LongDesc) ?? a.String(Prop.Str.ShortDesc)) is { } desc) notes.Add(desc);
        if (a.String(Prop.Str.Use) is { } use) notes.Add(use);
        if (a.String(Prop.Str.Inscription) is { } text)
            notes.Add($"\"{text}\"" + (a.String(Prop.Str.ScribeName) is { } scribe ? $" — {scribe}" : ""));
        if (a.String(Prop.Str.CraftsmanName) is { } maker) notes.Add($"Made by {maker}");
        if (a.String(Prop.Str.ImbuerName) is { } imbuer) notes.Add($"Imbued by {imbuer}");
        if (a.String(Prop.Str.TinkerName) is { } tinker) notes.Add($"Last tinkered by {tinker}");
        return notes;
    }

    // ------------------------------------------------------------------ pieces

    /// <summary>What kind of thing it is: "Bow", "Sword", "Armor", "Jewelry"...</summary>
    public static string Kind(ItemAppraisal a)
    {
        int weaponType = a.Int(Prop.Int.WeaponType) ?? 0;
        string? weapon = weaponType switch
        {
            1 => "Unarmed", 2 => "Sword", 3 => "Axe", 4 => "Mace", 5 => "Spear", 6 => "Dagger", 7 => "Staff",
            8 => "Bow", 9 => "Crossbow", 10 => "Thrown", 11 => "Two-Handed", 12 => "Caster", _ => null,
        };
        if (weapon is not null) return weapon;
        var type = (ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? 0);
        if (type.HasFlag(ItemType.Caster)) return "Caster";
        if (type.HasFlag(ItemType.MissileWeapon)) return a.Weapon is { Skill: 3 } ? "Crossbow" : "Missile";
        if (type.HasFlag(ItemType.MeleeWeapon)) return a.Weapon is { Skill: > 0 } w && SkillName(w.Skill) is { } s ? s : "Weapon";
        if (type.HasFlag(ItemType.Armor)) return "Armor";
        if (type.HasFlag(ItemType.Clothing)) return "Clothing";
        if (type.HasFlag(ItemType.Jewelry)) return "Jewelry";
        if (type.HasFlag(ItemType.Creature)) return "Creature";
        if (type == ItemType.None) return "Item";
        return Spaced(type.ToString().Split(',')[0]);
    }

    private static string DamageRange(WeaponProfile w)
    {
        double max = w.Damage;
        double min = max * (1 - w.Variance);
        return $"{min.ToString("0.##", Inv)}-{max.ToString("0", Inv)}";
    }

    private static string Ar(float mod, int al) => ((int)Math.Round(mod * al)).ToString(Inv);

    private static string Pct(double fraction) => Math.Round(fraction * 100).ToString("0", Inv);

    private static string SpeedName(uint speed) => speed switch
    {
        < 11 => "Very Fast", < 31 => "Fast", < 50 => "Average", < 80 => "Slow", _ => "Very Slow",
    };

    private static string Duration(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m {t.Seconds}s";
    }

    /// <summary>Gear ratings, "D3 CD2" short or "Dmg 3, Crit Dmg 2" long.</summary>
    private static string Ratings(ItemAppraisal a, bool longForm = false)
    {
        var parts = new List<string>();
        void Add(uint key, string shortName, string longName)
        {
            if (a.Int(key) is int v and > 0) parts.Add(longForm ? $"{longName} {v}" : $"{shortName}{v}");
        }
        Add(Prop.Int.GearDamage, "D", "Dmg");
        Add(Prop.Int.GearDamageResist, "DR", "Dmg Resist");
        Add(Prop.Int.GearCrit, "C", "Crit");
        Add(Prop.Int.GearCritResist, "CR", "Crit Resist");
        Add(Prop.Int.GearCritDamage, "CD", "Crit Dmg");
        Add(Prop.Int.GearCritDamageResist, "CDR", "Crit Dmg Resist");
        Add(Prop.Int.GearHealingBoost, "HB", "Heal Boost");
        Add(Prop.Int.GearMaxHealth, "Vit", "Vitality");
        return string.Join(longForm ? ", " : " ", parts);
    }

    private static string? Imbue(ItemAppraisal a)
    {
        uint bits = (uint)(a.Int(Prop.Int.ImbuedEffect) ?? 0);
        if (bits == 0) return null;
        var names = new List<string>();
        (uint Bit, string Name)[] table =
        {
            (0x1, "Crit Strike"), (0x2, "Crippling Blow"), (0x4, "Armor Rend"), (0x8, "Slash Rend"), (0x10, "Pierce Rend"),
            (0x20, "Bludge Rend"), (0x40, "Acid Rend"), (0x80, "Cold Rend"), (0x100, "Lightning Rend"), (0x200, "Fire Rend"),
            (0x400, "Melee Def"), (0x800, "Missile Def"), (0x1000, "Magic Def"), (0x4000, "Nether Rend"),
        };
        foreach (var (bit, name) in table) if ((bits & bit) != 0) names.Add(name);
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    /// <summary>"Missile Weapons 370", "Level 150", "Trained Two Handed Combat"...</summary>
    public static IEnumerable<string> WieldRequirements(ItemAppraisal a)
    {
        foreach (var (req, skill, diff) in new[]
                 {
                     (Prop.Int.WieldRequirements, Prop.Int.WieldSkillType, Prop.Int.WieldDifficulty),
                     (Prop.Int.WieldRequirements2, Prop.Int.WieldSkillType2, Prop.Int.WieldDifficulty2),
                 })
        {
            if (a.Int(req) is not int kind || kind == 0) continue;
            int s = a.Int(skill) ?? 0, d = a.Int(diff) ?? 0;
            string? text = kind switch
            {
                1 or 2 => $"{SkillName((uint)s) ?? $"Skill {s}"} {d}",
                3 or 4 => $"{AttributeName(s)} {d}",
                5 or 6 => $"{VitalName(s)} {d}",
                7 => $"Level {d}",
                8 => $"{(d >= 3 ? "Specialized" : "Trained")} {SkillName((uint)s) ?? $"Skill {s}"}",
                12 => $"Heritage {d}",
                _ => null,
            };
            if (text is not null) yield return text;
        }
    }

    private static string AttributeName(int id) => id switch
    {
        1 => "Strength", 2 => "Endurance", 3 => "Quickness", 4 => "Coordination", 5 => "Focus", 6 => "Self", _ => $"Attribute {id}",
    };

    private static string VitalName(int id) => id switch { 1 or 2 => "Health", 3 or 4 => "Stamina", 5 or 6 => "Mana", _ => $"Vital {id}" };

    private static readonly string[] Skills =
    {
        "", "Axe", "Bow", "Crossbow", "Dagger", "Mace", "Melee Defense", "Missile Defense", "Sling", "Spear", "Staff", "Sword",
        "Thrown Weapons", "Unarmed Combat", "Arcane Lore", "Magic Defense", "Mana Conversion", "Spellcraft", "Item Tinkering",
        "Assess Person", "Deception", "Healing", "Jump", "Lockpick", "Run", "Awareness", "Arms and Armor Repair",
        "Assess Creature", "Weapon Tinkering", "Armor Tinkering", "Magic Item Tinkering", "Creature Enchantment",
        "Item Enchantment", "Life Magic", "War Magic", "Leadership", "Loyalty", "Fletching", "Alchemy", "Cooking", "Salvaging",
        "Two Handed Combat", "Gearcraft", "Void Magic", "Heavy Weapons", "Light Weapons", "Finesse Weapons", "Missile Weapons",
        "Shield", "Dual Wield", "Recklessness", "Sneak Attack", "Dirty Fighting", "Challenge", "Summoning",
    };

    public static string? SkillName(uint id) => id > 0 && id < Skills.Length ? Skills[id] : null;

    private static readonly string[] Materials =
    {
        "Unknown", "Ceramic", "Porcelain", "Cloth", "Linen", "Satin", "Silk", "Velvet", "Wool", "Gem", "Agate", "Amber", "Amethyst",
        "Aquamarine", "Azurite", "Black Garnet", "Black Opal", "Bloodstone", "Carnelian", "Citrine", "Diamond", "Emerald",
        "Fire Opal", "Green Garnet", "Green Jade", "Hematite", "Imperial Topaz", "Jet", "Lapis Lazuli", "Lavender Jade",
        "Malachite", "Moonstone", "Onyx", "Opal", "Peridot", "Red Garnet", "Red Jade", "Rose Quartz", "Ruby", "Sapphire",
        "Smokey Quartz", "Sunstone", "Tiger Eye", "Tourmaline", "Turquoise", "White Jade", "White Quartz", "White Sapphire",
        "Yellow Garnet", "Yellow Topaz", "Zircon", "Ivory", "Leather", "Armoredillo Hide", "Gromnie Hide", "Reed Shark Hide",
        "Metal", "Brass", "Bronze", "Copper", "Gold", "Iron", "Pyreal", "Silver", "Steel", "Stone", "Alabaster", "Granite",
        "Marble", "Obsidian", "Sandstone", "Serpentine", "Wood", "Ebony", "Mahogany", "Oak", "Pine", "Teak",
    };

    public static string MaterialName(int id) => id >= 0 && id < Materials.Length ? Materials[id] : $"Material {id}";

    private static string DamageTypeName(uint type) => type switch
    {
        0x1 => "Slash", 0x2 => "Pierce", 0x3 => "Slash/Pierce", 0x4 => "Bludgeon", 0x8 => "Cold", 0x10 => "Fire",
        0x20 => "Acid", 0x40 => "Lightning", 0x400 => "Nether", _ => "",
    };

    private static string Spaced(string camel) => Regex.Replace(camel, "(?<=[a-z])(?=[A-Z])", " ");

    // ------------------------------------------------------------------ spell names

    private static readonly string[] CantripWords = { "Minor ", "Moderate ", "Major ", "Epic ", "Legendary " };

    public static bool IsCantrip(string name) => CantripWords.Any(name.StartsWith);

    private static readonly (string From, string To)[] Shortenings =
    {
        (" Other", ""), (" Self", ""),
        ("Legendary ", "Leg. "), ("Moderate ", "Mod. "),
        ("Weapons", "Wpn"), ("Weapon", "Wpn"), ("Mastery", "Mast."), ("Ineptitude", "Inept."),
        ("Protection", "Prot."), ("Defense", "Def."), ("Resistance", "Resist."), ("Vulnerability", "Vuln."),
        ("Proficiency", "Prof."), ("Enchantment", "Ench."), ("Creature", "Creat."), ("Invulnerability", "Invuln."),
        ("Impregnability", "Impreg."), ("Coordination", "Coord."), ("Endurance", "Endur."), ("Quickness", "Quick."),
        ("Strength", "Str."), ("Willpower", "Will"), ("Regeneration", "Regen"), ("Conversion", "Conv."),
        ("Bludgeoning", "Bludge"), ("Piercing", "Pierce"), ("Slashing", "Slash"),
        ("Two Handed", "2H"), ("Magic", "Mag."), ("Summoning", "Summ."), ("Tinkering", "Tink."),
        ("Lockpick", "Lockpk"), ("Spellcraft", "Spellcr."), ("Arcane Lore", "Arc. Lore"), ("Awareness", "Aware."),
    };

    /// <summary>"Missile Weapon Mastery Other V" -> "Missile Wpn Mast. V": short, still readable.</summary>
    public static string ShortSpellName(string name)
    {
        var sb = new StringBuilder(name);
        foreach (var (from, to) in Shortenings) sb.Replace(from, to);
        return Regex.Replace(sb.ToString(), "  +", " ").Trim();
    }
}
