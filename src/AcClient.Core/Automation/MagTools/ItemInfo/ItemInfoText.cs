using System.Globalization;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.MagTools.ItemInfo;

/// <summary>What the item line shows besides the essentials.</summary>
public sealed class ItemInfoOptions
{
    /// <summary>Add ", Value 12,345, BU 150".</summary>
    public bool ShowValueAndBurden { get; set; } = true;
    /// <summary>Show every spell, not only cantrips and the strong ones Mag-Tools picks out.</summary>
    public bool ShowAllSpells { get; set; }
}

/// <summary>
/// The one-line item summary Mag-Tools prints when an item is identified (after Mag-Tools' item
/// info by Mag-nus): "Gold Elysa's Bow (Bow), Soldier's Set, AL 200, CS, Tinks 3, +22, +175%,
/// 22%md, Legendary Coordination, Missile Weapons 370, Diff 285, Craft 8, Value 12,000, BU 450,
/// [CD 2]". Built from the server's appraisal; the numbers are the item's own, without buffs.
/// </summary>
public static class ItemInfoText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Property ids beyond the shared table (Prop): the ones the line needs.
    private const uint ResistMagic = 36, KeysHeld = 193, Structure = 92, SummoningLevel = 369, SummoningSkill = 366,
        SummoningDifficulty = 367, SummoningSpec = 368, GearVitality = 379;

    /// <summary>The weapon masteries (the appraisal's weapon type, property 353).</summary>
    public static string? MasteryName(int id) => id switch
    {
        1 => "Unarmed", 2 => "Sword", 3 => "Axe", 4 => "Mace", 5 => "Spear", 6 => "Dagger", 7 => "Staff", 8 => "Bow",
        9 => "Crossbow", 10 => "Thrown", 11 => "Two Handed", 12 => "Magic", _ => null,
    };

    /// <summary>Imbues, in Mag-Tools' short words.</summary>
    private static readonly (uint Bit, string Name)[] Imbues =
    [
        (0x1, "CS"), (0x2, "CB"), (0x4, "AR"), (0x8, "SlashRend"), (0x10, "PierceRend"), (0x20, "BludgeRend"), (0x40, "AcidRend"),
        (0x80, "FrostRend"), (0x100, "LightRend"), (0x200, "FireRend"), (0x400, "MeleeImbue"), (0x800, "MissileImbue"),
        (0x1000, "MagicImbue"), (0x2000, "Hematited"), (0x4000, "NetherRend"), (0x20000000, "MagicAbsorb"),
    ];

    /// <param name="spellName">Spell names by id (the dat's spell table).</param>
    /// <param name="spellLevel">Spell levels by id, when known: hides the weaker spells on loot.</param>
    public static string Line(WorldObject item, ItemAppraisal a, Func<uint, string?>? spellName = null, ItemInfoOptions? options = null,
        Func<uint, int?>? spellLevel = null)
    {
        options ??= new ItemInfoOptions();
        var parts = new List<string>();
        var type = (ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? (int)item.Type);
        int material = a.Int(Prop.Int.MaterialType) ?? (int)item.Details.MaterialType;
        string name = item.Name.Length > 0 ? item.Name : a.String(Prop.Str.Name) ?? "?";
        // Salvage names carry the material already ("Salvaged Gold").
        string head = material > 0 && (type & ItemType.TinkeringMaterial) == 0 ? AppraisalText.MaterialName(material) + " " + name : name;
        if (a.Int(Prop.Int.WeaponType) is int mastery and > 0) head += $" ({MasteryName(mastery) ?? "mastery " + mastery})";
        parts.Add(head);

        if (a.Int(Prop.Int.EquipmentSetId) is int set and > 0) parts.Add(AppraisalSheet.SetName(set));
        if (ItemLevel.Of(a) is { } level) parts.Add(level.Text);
        if (a.Int(Prop.Int.ArmorLevel) is int al and > 0) parts.Add("AL " + al);
        if (a.Int(Prop.Int.ImbuedEffect) is int imbued and not 0)
        {
            var names = Imbues.Where(i => ((uint)imbued & i.Bit) != 0).Select(i => i.Name).ToList();
            if (names.Count > 0) parts.Add(string.Join(" ", names));
        }
        int tinks = a.Int(Prop.Int.NumTimesTinkered) ?? 0;
        if (tinks > 0) parts.Add("Tinks " + tinks);

        if (a.Weapon is { Damage: > 0 } w && (type & (ItemType.MeleeWeapon | ItemType.MissileWeapon)) != 0)
            parts.Add(w.Variance > 0 ? $"{(w.Damage - w.Damage * w.Variance).ToString("0.00", Inv)}-{w.Damage}" : w.Damage.ToString(Inv));
        if (a.Int(Prop.Int.ElementalDamageBonus) is int elemental and not 0) parts.Add("+" + elemental);
        double damageMod = a.Weapon?.DamageMod is > 0 and var dm ? dm : a.Float(Prop.Float.DamageMod) ?? 1;
        if (Math.Abs(damageMod - 1) > 0.0001 && damageMod > 0) parts.Add($"+{Pct(damageMod - 1)}%");
        if (a.Float(Prop.Float.ElementalDamageMod) is double vsMonsters && Math.Abs(vsMonsters - 1) > 0.0001) parts.Add($"+{Pct(vsMonsters - 1)}%vs. Monsters");
        double offense = a.Weapon?.Offense is > 0 and var off ? off : a.Float(Prop.Float.WeaponOffense) ?? 1;
        if (Math.Abs(offense - 1) > 0.0001) parts.Add($"+{Pct(offense - 1)}%a");
        if (a.Float(Prop.Float.WeaponDefense) is double md && Math.Abs(md - 1) > 0.0001) parts.Add($"{Pct(md - 1)}%md");
        if (a.Float(Prop.Float.WeaponMagicDefense) is double mgd && Math.Abs(mgd - 1) > 0.0001) parts.Add($"{Pct1(mgd - 1)}%mgc.d");
        if (a.Float(Prop.Float.WeaponMissileDefense) is double msd && Math.Abs(msd - 1) > 0.0001) parts.Add($"{Pct1(msd - 1)}%msl.d");
        if (a.Float(Prop.Float.ManaConversionMod) is double mc and not 0) parts.Add($"{Pct(mc)}%mc");

        parts.AddRange(Spells(a, type, material > 0, spellName, spellLevel, options));
        parts.AddRange(Requirements(a));

        if (a.Int(Prop.Int.ItemDifficulty) is int diff and > 0) parts.Add("Diff " + diff);
        if ((type & ItemType.TinkeringMaterial) != 0)
        {
            if (item.Details.Workmanship is float work and > 0) parts.Add("Work " + work.ToString("0.00", Inv));
        }
        else if (a.Int(Prop.Int.ItemWorkmanship) is int craft and > 0 && tinks != 10) parts.Add("Craft " + craft);

        if ((type & ItemType.Armor) != 0 && a.Int(ResistMagic) is >= 9999)
        {
            var p = a.Armor;
            float[] prot = p is not null
                ? [p.Slash, p.Pierce, p.Bludgeon, p.Cold, p.Fire, p.Acid, p.Lightning]
                : [F(a, Prop.Float.ArmorModVsSlash), F(a, Prop.Float.ArmorModVsPierce), F(a, Prop.Float.ArmorModVsBludgeon), F(a, Prop.Float.ArmorModVsCold),
                    F(a, Prop.Float.ArmorModVsFire), F(a, Prop.Float.ArmorModVsAcid), F(a, Prop.Float.ArmorModVsElectric)];
            parts.Add("[" + string.Join("/", prot.Select(v => v.ToString("0.0", Inv))) + "]");
        }

        if (options.ShowValueAndBurden)
        {
            if ((a.Int(Prop.Int.Value) ?? item.Details.Value) is int value and > 0) parts.Add("Value " + value.ToString("N0", Inv));
            if ((a.Int(Prop.Int.EncumbranceVal) ?? item.Details.Burden) is int bu and > 0) parts.Add("BU " + bu);
        }

        if (Ratings(a) is { Length: > 0 } ratings) parts.Add("[" + ratings + "]");
        if (name.Contains("Keyring", StringComparison.OrdinalIgnoreCase))
            parts.Add($"Keys: {a.Int(KeysHeld) ?? 0}, Uses: {a.Int(Structure) ?? item.Details.Structure ?? 0}");
        return string.Join(", ", parts);
    }

    /// <summary>Mag-Tools' prefix when a VTank profile judged the item: "+(Rule name) " or "-".</summary>
    public static string RulePrefix(bool keep, string? ruleName) => (keep ? "+" : "-") + (string.IsNullOrWhiteSpace(ruleName) ? "" : $"({ruleName.Trim()})") + " ";

    private static float F(ItemAppraisal a, uint key) => (float)(a.Float(key) ?? 0);

    private static string Pct(double fraction) => Math.Round(fraction * 100).ToString("0", Inv);
    private static string Pct1(double fraction) => Math.Round(fraction * 100, 1).ToString("0.#", Inv);

    private static readonly string[] CantripWords = ["Minor ", "Moderate ", "Major ", "Epic ", "Legendary "];
    private static readonly string[] Numerals = [" I", " II", " III", " IV", " V", " VI"];

    /// <summary>
    /// The spells worth naming. On loot (items with a material) Mag-Tools shows cantrips, trinket
    /// spells and level 7 and higher weapon buffs, and banes only on unenchantable gear; other
    /// buffs of level 1 to 8 are left out. Hand-made and quest items show every spell.
    /// </summary>
    private static IEnumerable<string> Spells(ItemAppraisal a, ItemType type, bool loot, Func<uint, string?>? spellName, Func<uint, int?>? spellLevel, ItemInfoOptions options)
    {
        if (spellName is null) yield break;
        bool unenchantable = a.Int(ResistMagic) is >= 9999;
        bool weapon = (type & (ItemType.MeleeWeapon | ItemType.MissileWeapon | ItemType.Caster)) != 0;
        foreach (uint id in a.Spells.Where(s => (s & ItemAppraisal.ActiveEnchantment) == 0).OrderByDescending(s => s))
        {
            if (spellName(id) is not { Length: > 0 } name) continue;
            if (options.ShowAllSpells || !loot || Shown(name, spellLevel?.Invoke(id), unenchantable, weapon)) yield return name;
        }
    }

    private static bool Shown(string name, int? level, bool unenchantable, bool weapon)
    {
        bool impen = name.Contains("Impenetrability") || name.Contains(" Bane") || name.StartsWith("Brogard");
        if (CantripWords.Any(name.StartsWith)) return !impen || name.Contains("Impenetrability") || unenchantable;
        if (name.Contains("Augmented")) return true;
        if (impen) return unenchantable;
        if (weapon && level is >= 7) return true;
        if (Numerals.Any(name.EndsWith) || name.Contains("Incantation")) return false;
        return level is null or > 8;
    }

    /// <summary>"Wield Lvl 150", "Missile Weapons 370", "Melee Defense 300 to Activate", summoning's own.</summary>
    private static IEnumerable<string> Requirements(ItemAppraisal a)
    {
        int wieldSkill = 0, wieldValue = 0;
        foreach (var (req, skill, diff) in new[]
                 {
                     (Prop.Int.WieldRequirements, Prop.Int.WieldSkillType, Prop.Int.WieldDifficulty),
                     (Prop.Int.WieldRequirements2, Prop.Int.WieldSkillType2, Prop.Int.WieldDifficulty2),
                 })
        {
            if (a.Int(diff) is not int value || value <= 0) continue;
            int kind = a.Int(req) ?? 0, s = a.Int(skill) ?? 0;
            if (wieldValue == 0) { wieldSkill = s; wieldValue = value; }
            if (kind == 7) yield return "Wield Lvl " + value;
            else if (kind is 1 or 2 or 8) yield return $"{AppraisalText.SkillName((uint)s) ?? "Unknown skill " + s} {value}";
            else if (AppraisalText.WieldRequirements(a).FirstOrDefault(t => t.EndsWith(" " + value)) is { } other) yield return other;
        }
        if (a.Int(SummoningLevel) is int gemLevel and > 0) yield return "Lvl " + gemLevel;
        int activate = a.Int(Prop.Int.ItemSkillLevelLimit) ?? 0, activateSkill = a.Int(Prop.Int.AppraisalItemSkill) ?? 0;
        if (activate > 0 && (activateSkill != wieldSkill || wieldValue < activate))
            yield return $"{AppraisalText.SkillName((uint)activateSkill) ?? "Unknown skill " + activateSkill} {activate} to Activate";
        int summonValue = a.Int(SummoningDifficulty) ?? 0;
        if (summonValue > 0 && a.Int(SummoningSkill) is int ss and > 0) yield return $"{AppraisalText.SkillName((uint)ss) ?? "Skill " + ss} {summonValue}";
        if (summonValue > 0 && a.Int(SummoningSpec) is int sp and > 0) yield return $"Spec {AppraisalText.SkillName((uint)sp) ?? "Skill " + sp} {summonValue}";
    }

    /// <summary>"D 3, CD 2": the item's ratings (base and gear together).</summary>
    private static string Ratings(ItemAppraisal a)
    {
        (string Name, uint A, uint B)[] table =
        [
            ("D", Prop.Int.DamageRating, Prop.Int.GearDamage), ("DR", Prop.Int.DamageResistRating, Prop.Int.GearDamageResist),
            ("C", Prop.Int.CritRating, Prop.Int.GearCrit), ("CD", Prop.Int.CritDamageRating, Prop.Int.GearCritDamage),
            ("CR", Prop.Int.CritResistRating, Prop.Int.GearCritResist), ("CDR", Prop.Int.CritDamageResistRating, Prop.Int.GearCritDamageResist),
            ("HB", Prop.Int.HealingBoostRating, Prop.Int.GearHealingBoost), ("V", GearVitality, 0),
        ];
        var parts = new List<string>();
        foreach (var (name, x, y) in table)
        {
            int total = (a.Int(x) ?? 0) + (y == 0 ? 0 : a.Int(y) ?? 0);
            if (total > 0) parts.Add($"{name} {total}");
        }
        return string.Join(", ", parts);
    }
}
