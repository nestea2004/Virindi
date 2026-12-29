using System.Globalization;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.World.Appraisal;

/// <summary>
/// How good an item is, for colouring its name. AC has no quality field, so this is worked out
/// from what the server does send (see <see cref="ItemTooltips.Quality"/>).
/// </summary>
public enum ItemQuality
{
    /// <summary>Mundane: food, keys, notes, unenchanted gear.</summary>
    Common,
    /// <summary>Magical, ordinary workmanship.</summary>
    Uncommon,
    /// <summary>Magical with workmanship 6-8, or a Major cantrip.</summary>
    Rare,
    /// <summary>Magical with workmanship 9+, an Epic cantrip, or part of an armour set.</summary>
    Epic,
    /// <summary>A Legendary cantrip, or one of AC's numbered rares.</summary>
    Legendary,
}

/// <summary>How a tooltip line is drawn; the UI maps each to a colour.</summary>
public enum TooltipStyle
{
    /// <summary>Plain white text: the main numbers.</summary>
    Stat,
    /// <summary>Dim text: the kind of item, workmanship, mana, uses.</summary>
    Dim,
    /// <summary>Green: bonuses, ratings, special properties.</summary>
    Bonus,
    /// <summary>Red: a requirement the character does not meet.</summary>
    Unmet,
    /// <summary>Purple: a spell the item carries.</summary>
    Spell,
    /// <summary>Gold: the armour set the item belongs to.</summary>
    Set,
    /// <summary>Gold, wrapped: the item's own words (description, use, inscription).</summary>
    Flavor,
    /// <summary>White: binding words under the name (Bonded, Attuned, Unique).</summary>
    Binding,
    /// <summary>A thin rule between groups of lines.</summary>
    Spacer,
}

/// <summary>One line of an item tooltip: text on the left, optional text on the right.</summary>
public readonly record struct TooltipLine(string Left, string Right = "", TooltipStyle Style = TooltipStyle.Stat);

/// <summary>What the tooltip needs to know about the character, to show unmet requirements in red.</summary>
public interface IWielderStats
{
    int Level { get; }
    /// <summary>Heritage group (1 Aluvian, 2 Gharu'ndim, 3 Sho, ...); 0 unknown.</summary>
    int Heritage { get; }
    /// <summary>A skill's level (with buffs, or base without); null when it cannot be worked out.</summary>
    uint? Skill(uint id, bool buffed);
    /// <summary>A primary attribute (1 Strength ... 6 Self).</summary>
    uint? Attribute(int id, bool buffed);
    /// <summary>A vital's maximum (any of its ids: 1/2 health, 3/4 stamina, 5/6 mana).</summary>
    uint? Vital(int id, bool buffed);
    SkillTraining Training(uint id);
}

/// <summary>A tooltip ready to draw: the name in its quality colour, then the lines.</summary>
public sealed record ItemTooltip(string Name, ItemQuality Quality, IReadOnlyList<TooltipLine> Lines, bool Appraised);

/// <summary>
/// Builds the hover tooltip of an item, WoW style: the name coloured by quality, binding words,
/// slot and kind, the main numbers, bonuses in green, spells in purple, the set in gold,
/// requirements (red when not met), and value and burden at the bottom. Works from the
/// CreateObject details alone and fills in once an appraisal is known.
/// </summary>
public static class ItemTooltips
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>PropertyInt RareId: the number of one of AC's rares (0 or absent otherwise).</summary>
    public const uint RareId = 17;

    /// <summary>
    /// The quality signal. Workmanship is the base (it comes with the CreateObject, so even an
    /// unappraised item gets a colour), but only for magical items: a mundane sword of any
    /// workmanship stays white. Cantrips lift it (Major: Rare, Epic: Epic, Legendary: Legendary),
    /// set pieces are at least Epic, and numbered rares are Legendary.
    /// </summary>
    public static ItemQuality Quality(ItemDetails d, ItemAppraisal? a, Func<uint, string?> spellName)
    {
        var spells = OwnSpells(a).Select(id => spellName(id) ?? "").ToList();
        bool magical = (d.UiEffects & UiEffects.Magical) != 0 || spells.Count > 0 || (a?.Int(Prop.Int.ItemMaxMana) ?? 0) > 0;
        double work = a?.Int(Prop.Int.ItemWorkmanship) ?? d.Workmanship ?? 0;

        var q = ItemQuality.Common;
        if (magical) q = work >= 9 ? ItemQuality.Epic : work >= 6 ? ItemQuality.Rare : ItemQuality.Uncommon;
        foreach (string name in spells)
        {
            if (name.StartsWith("Legendary ")) q = Max(q, ItemQuality.Legendary);
            else if (name.StartsWith("Epic ")) q = Max(q, ItemQuality.Epic);
            else if (name.StartsWith("Major ")) q = Max(q, ItemQuality.Rare);
        }
        if (a?.Int(Prop.Int.EquipmentSetId) is > 0) q = Max(q, ItemQuality.Epic);
        if (a?.Int(RareId) is > 0) q = ItemQuality.Legendary;
        return q;
    }

    private static ItemQuality Max(ItemQuality a, ItemQuality b) => a > b ? a : b;

    private static IEnumerable<uint> OwnSpells(ItemAppraisal? a) =>
        a is null ? [] : a.Spells.Where(id => (id & ItemAppraisal.ActiveEnchantment) == 0);

    /// <summary>
    /// The tooltip of <paramref name="item"/>. <paramref name="appraisal"/> adds everything
    /// beyond the basics; <paramref name="me"/> (null: unknown) turns unmet requirements red.
    /// </summary>
    public static ItemTooltip Build(WorldObject item, ItemAppraisal? appraisal, Func<uint, string?> spellName, IWielderStats? me)
    {
        var d = item.Details;
        var a = appraisal;
        var lines = new List<TooltipLine>();
        string name = d.StackSize is > 1 && d.PluralName is { Length: > 0 } plural ? $"{d.StackSize:N0} {plural}" : item.Name;
        if (name.Length == 0) name = a?.String(Prop.Str.Name) ?? "Something";

        // Binding words, right under the name.
        if (a is not null)
        {
            if (a.Int(RareId) is int rare and > 0) lines.Add(new($"Rare #{rare.ToString(Inv)}", "", TooltipStyle.Binding));
            if (a.Int(Prop.Int.Attuned) is > 0) lines.Add(new("Attuned", "", TooltipStyle.Binding));
            if (a.Int(Prop.Int.Bonded) is int bonded and > 0) lines.Add(new("Bonded", "", TooltipStyle.Binding));
            else if (a.Int(Prop.Int.Bonded) is < 0) lines.Add(new("Destroyed on death", "", TooltipStyle.Binding));
            if (a.Int(Prop.Int.Unique) is int unique and > 0) lines.Add(new(unique == 1 ? "Unique" : $"Unique ({unique})", "", TooltipStyle.Binding));
            if (a.Bools.TryGetValue(91, out bool retained) && retained) lines.Add(new("Retained", "", TooltipStyle.Binding));
        }

        // Where it goes and what it is.
        string where = SlotText(d.ValidLocations, a);
        string kind = a is not null ? AppraisalText.Kind(a) : KindOf(item.Type);
        if (where != "" || kind != "") lines.Add(new(where, where == kind ? "" : kind, TooltipStyle.Stat));

        if (a is not null) MainNumbers(a, lines);

        // Its own level, for things that earn XP while worn (Aetheria, cloaks): the retail client's words.
        if (a is not null && ItemLevel.Of(a) is { } level)
        {
            lines.Add(new("Item Level", $"{level.Level} / {level.Max}{(level.IsMax ? " (max)" : "")}", TooltipStyle.Stat));
            lines.Add(new("Item XP", $"{level.Xp.ToString("N0", Inv)} / {level.Next.ToString("N0", Inv)}", TooltipStyle.Dim));
            if (!level.IsMax) lines.Add(new($"To level {level.Level + 1}", level.ToGo.ToString("N0", Inv), TooltipStyle.Dim));
        }

        // Workmanship and material.
        double work = a?.Int(Prop.Int.ItemWorkmanship) ?? d.Workmanship ?? 0;
        int material = a?.Int(Prop.Int.MaterialType) ?? (int)d.MaterialType;
        if (work > 0 || material > 0)
        {
            var parts = new List<string>();
            if (material > 0) parts.Add(AppraisalText.MaterialName(material));
            if (work > 0) parts.Add($"{AppraisalSheet.WorkmanshipWord((int)Math.Round(work))} ({work.ToString("0.#", Inv)})");
            lines.Add(new(string.Join(", ", parts), "", TooltipStyle.Dim));
        }

        if (a is not null) Magic(a, lines, spellName);
        if (a is not null) Requirements(a, me, lines);

        // Uses and stacks.
        int? maxUses = a?.Int(Prop.Int.MaxStructure) ?? d.MaxStructure;
        if (maxUses is > 0) lines.Add(new("Uses", $"{a?.Int(Prop.Int.Structure) ?? d.Structure ?? 0} / {maxUses}", TooltipStyle.Dim));
        if (d.MaxStackSize is > 1) lines.Add(new("Stack", $"{d.StackSize ?? 1:N0} / {d.MaxStackSize:N0}", TooltipStyle.Dim));
        if (d.ItemsCapacity is int capacity and > 0 && item.Type.HasFlag(ItemType.Container)) lines.Add(new($"Holds {capacity} items", "", TooltipStyle.Dim));

        // The item's own words.
        if (a is not null)
        {
            string? words = a.String(Prop.Str.ShortDesc) ?? a.String(Prop.Str.LongDesc);
            if (words is not null && words != name && words != item.Name) lines.Add(new($"\"{Trim(words, 220)}\"", "", TooltipStyle.Flavor));
            if (a.String(Prop.Str.Use) is { } use) lines.Add(new(Trim(use, 220), "", TooltipStyle.Flavor));
            if (a.String(Prop.Str.Inscription) is { } text)
                lines.Add(new($"\"{Trim(text, 160)}\"" + (a.String(Prop.Str.ScribeName) is { } scribe ? $" - {scribe}" : ""), "", TooltipStyle.Flavor));
            if (a.String(Prop.Str.CraftsmanName) is { } maker) lines.Add(new($"Made by {maker}", "", TooltipStyle.Dim));
        }

        // Value and burden, at the bottom.
        int? value = a?.Int(Prop.Int.Value) ?? d.Value;
        int? burden = a?.Int(Prop.Int.EncumbranceVal) ?? d.Burden;
        if (value is not null || burden is not null)
            lines.Add(new(value is int v ? $"Value {v.ToString("N0", Inv)}" : "", burden is int b ? $"Burden {b.ToString("N0", Inv)}" : "", TooltipStyle.Dim));

        if (a is { Success: false }) lines.Add(new("Appraisal failed: some details are hidden", "", TooltipStyle.Dim));
        return new ItemTooltip(name, Quality(d, a, spellName), lines, a is not null);
    }

    // ------------------------------------------------------------------ sections

    private static void MainNumbers(ItemAppraisal a, List<TooltipLine> lines)
    {
        var w = a.Weapon;
        var type = (ItemType)(uint)(a.Int(Prop.Int.ItemType) ?? 0);

        if (a.Int(Prop.Int.ArmorLevel) is int al and > 0) lines.Add(new($"{al.ToString(Inv)} Armor", "", TooltipStyle.Stat));
        if (AppraisalSheet.CasterBonus(a) is { } caster)
            lines.Add(new($"+{Pct(caster.VsMonsters)}% {caster.Element} spell damage", $"PvP +{Pct(caster.VsPlayers)}%", TooltipStyle.Stat));
        else if (w is not null && type.HasFlag(ItemType.MeleeWeapon) && w.Damage > 0)
        {
            string element = AppraisalSheet.ElementName(w.DamageType);
            double min = w.Damage * (1 - w.Variance);
            lines.Add(new($"{min.ToString("0.#", Inv)} - {w.Damage} {(element == "Elemental" ? "" : element + " ")}Damage", Speed(w.Speed), TooltipStyle.Stat));
        }
        else if (w is not null && type.HasFlag(ItemType.MissileWeapon))
        {
            var parts = new List<string>();
            if (w.DamageMod > 1) parts.Add($"+{Pct(w.DamageMod - 1)}% Damage");
            if (a.Int(Prop.Int.ElementalDamageBonus) is int elemental and > 0) parts.Add($"+{elemental} Elemental");
            if (parts.Count > 0 || w.Speed > 0) lines.Add(new(string.Join(", ", parts), Speed(w.Speed), TooltipStyle.Stat));
        }

        if (w is { Offense: > 1 }) lines.Add(new($"+{Pct(w.Offense - 1)}% Attack", "", TooltipStyle.Bonus));
        if (a.Float(Prop.Float.WeaponDefense) is double md and > 1) lines.Add(new($"+{Pct(md - 1)}% Melee Defense", "", TooltipStyle.Bonus));
        if (a.Float(Prop.Float.WeaponMissileDefense) is double mi and > 1) lines.Add(new($"+{Pct(mi - 1)}% Missile Defense", "", TooltipStyle.Bonus));
        if (a.Float(Prop.Float.WeaponMagicDefense) is double mg and > 1) lines.Add(new($"+{Pct(mg - 1)}% Magic Defense", "", TooltipStyle.Bonus));
        if (a.Float(Prop.Float.ManaConversionMod) is double mc and > 0) lines.Add(new($"+{Pct(mc)}% Mana Conversion", "", TooltipStyle.Bonus));
        foreach (var (label, value) in AppraisalSheet.Ratings(a)) lines.Add(new($"+{value} {label} Rating", "", TooltipStyle.Bonus));
        if (a.Int(Prop.Int.GearMaxHealth) is int vit and > 0) lines.Add(new($"+{vit} Vitality", "", TooltipStyle.Bonus));
        foreach (var (label, value) in AppraisalSheet.Properties(a)) lines.Add(new(label, value, TooltipStyle.Bonus));
        if (a.Int(Prop.Int.NumTimesTinkered) is int tinks and > 0) lines.Add(new($"Tinkered {tinks} time{(tinks == 1 ? "" : "s")}", "", TooltipStyle.Dim));
        if (a.Int(Prop.Int.EquipmentSetId) is int set and > 0) lines.Add(new($"Set: {AppraisalSheet.SetName(set)}", "", TooltipStyle.Set));
    }

    private static void Magic(ItemAppraisal a, List<TooltipLine> lines, Func<uint, string?> spellName)
    {
        foreach (var spell in AppraisalSheet.Spells(a, spellName))
            lines.Add(new(spell.Name, spell.Role, TooltipStyle.Spell));
        if (a.Int(Prop.Int.ItemMaxMana) is int max and > 0)
            lines.Add(new($"Mana {a.Int(Prop.Int.ItemCurMana) ?? 0:N0} / {max:N0}", AppraisalSheet.ManaCost(a) is { } cost ? cost : "", TooltipStyle.Dim));
        var (count, summary) = AppraisalSheet.Enchantments(a, spellName);
        if (count > 0) lines.Add(new($"Enchanted: {summary}", "", TooltipStyle.Bonus));
    }

    private static void Requirements(ItemAppraisal a, IWielderStats? me, List<TooltipLine> lines)
    {
        foreach (var req in CheckRequirements(a, me))
            lines.Add(new($"Requires {req.Text}", "", req.Met == false ? TooltipStyle.Unmet : TooltipStyle.Stat));
    }

    // ------------------------------------------------------------------ requirements

    /// <summary>A requirement, worded for the tooltip, and whether the character meets it (null: unknown).</summary>
    public readonly record struct CheckedRequirement(string Text, bool? Met);

    /// <summary>The item's wield and activation requirements, each checked against <paramref name="me"/>.</summary>
    public static List<CheckedRequirement> CheckRequirements(ItemAppraisal a, IWielderStats? me)
    {
        var list = new List<CheckedRequirement>();
        foreach (var (req, skillKey, diffKey) in new[]
                 {
                     (Prop.Int.WieldRequirements, Prop.Int.WieldSkillType, Prop.Int.WieldDifficulty),
                     (Prop.Int.WieldRequirements2, Prop.Int.WieldSkillType2, Prop.Int.WieldDifficulty2),
                 })
        {
            if (a.Int(req) is not int kind || kind == 0) continue;
            int s = a.Int(skillKey) ?? 0, d = a.Int(diffKey) ?? 0;
            string skill = AppraisalText.SkillName((uint)s) ?? $"Skill {s}";
            CheckedRequirement? r = kind switch
            {
                1 => new($"{skill} {d}", AtLeast(me?.Skill((uint)s, buffed: true), d)),
                2 => new($"Base {skill} {d}", AtLeast(me?.Skill((uint)s, buffed: false), d)),
                3 => new($"{AttributeName(s)} {d}", AtLeast(me?.Attribute(s, buffed: true), d)),
                4 => new($"Base {AttributeName(s)} {d}", AtLeast(me?.Attribute(s, buffed: false), d)),
                5 => new($"{VitalName(s)} {d}", AtLeast(me?.Vital(s, buffed: true), d)),
                6 => new($"Base {VitalName(s)} {d}", AtLeast(me?.Vital(s, buffed: false), d)),
                7 => new($"Level {d}", me is null || me.Level <= 0 ? null : me.Level >= d),
                8 => new($"{(d >= 3 ? "Specialized" : "Trained")} {skill}", me is null ? null : (int)me.Training((uint)s) >= Math.Max(d, 2)),
                12 => new($"Heritage {HeritageName(d)}", me is null || me.Heritage == 0 ? null : me.Heritage == d),
                _ => null,
            };
            if (r is { } found) list.Add(found);
        }
        if (a.Int(Prop.Int.ItemDifficulty) is int lore and > 0)
            list.Add(new($"Arcane Lore {lore} to activate", AtLeast(me?.Skill(14, buffed: true), lore)));
        if (a.Int(Prop.Int.ItemSkillLevelLimit) is int level and > 0)
        {
            uint id = a.DataId(Prop.Did.ItemSkillLimit) ?? 0;
            string skill = AppraisalText.SkillName(id) ?? "Skill";
            list.Add(new($"{skill} {level} to activate", id == 0 ? null : AtLeast(me?.Skill(id, buffed: true), level)));
        }
        if (a.Int(Prop.Int.ItemAllegianceRankLimit) is int rank and > 0) list.Add(new($"Allegiance rank {rank}", null));
        if (a.String(Prop.Str.HeritageRestriction) is { } heritage) list.Add(new(heritage, null));
        return list;
    }

    private static bool? AtLeast(uint? have, int need) => have is uint v ? v >= need : null;

    // ------------------------------------------------------------------ words

    /// <summary>"Chest, Upper Arms" from coverage for armour, else the slots it can go in.</summary>
    private static string SlotText(EquipMask valid, ItemAppraisal? a)
    {
        if (a is not null && AppraisalSheet.Coverage(a) is { } covers) return covers["Covers ".Length..];
        if (valid == EquipMask.None) return "";
        if ((valid & (EquipMask.MeleeWeapon | EquipMask.TwoHanded)) != 0) return (valid & EquipMask.TwoHanded) != 0 ? "Two-handed" : "One-handed";
        if ((valid & EquipMask.MissileWeapon) != 0) return "Missile weapon";
        if ((valid & EquipMask.Held) != 0) return "Held in hand";
        if (valid == (EquipMask.FingerWearLeft | EquipMask.FingerWearRight)) return "Finger";
        if (valid == (EquipMask.WristWearLeft | EquipMask.WristWearRight)) return "Wrist";
        return string.Join(", ", EquipSlots.Split(valid).Select(EquipSlots.Name).Take(3));
    }

    private static string KindOf(ItemType type)
    {
        if (type.HasFlag(ItemType.Caster)) return "Caster";
        if (type.HasFlag(ItemType.MissileWeapon)) return "Missile";
        if (type.HasFlag(ItemType.MeleeWeapon)) return "Weapon";
        if (type.HasFlag(ItemType.Armor)) return "Armor";
        if (type.HasFlag(ItemType.Clothing)) return "Clothing";
        if (type.HasFlag(ItemType.Jewelry)) return "Jewelry";
        return "";
    }

    private static string Speed(uint speed) => speed == 0 ? "" : speed switch
    {
        < 11 => "Very Fast", < 31 => "Fast", < 50 => "Average", < 80 => "Slow", _ => "Very Slow",
    } + $" ({speed})";

    private static string AttributeName(int id) => id switch
    {
        1 => "Strength", 2 => "Endurance", 3 => "Quickness", 4 => "Coordination", 5 => "Focus", 6 => "Self", _ => $"Attribute {id}",
    };

    private static string VitalName(int id) => id switch { 1 or 2 => "Health", 3 or 4 => "Stamina", 5 or 6 => "Mana", _ => $"Vital {id}" };

    private static string HeritageName(int id) => id switch
    {
        1 => "Aluvian", 2 => "Gharu'ndim", 3 => "Sho", 4 => "Viamontian", 5 => "Umbraen", 6 => "Gearknight", 7 => "Tumerok",
        8 => "Lugian", 9 => "Empyrean", 10 => "Penumbraen", 11 => "Undead", 12 => "Olthoi", 13 => "Olthoi Acid", _ => id.ToString(Inv),
    };

    private static string Pct(double fraction) => Math.Round(fraction * 100).ToString("0", Inv);

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
}

/// <summary>
/// <see cref="IWielderStats"/> from the character sheet. <paramref name="skill"/> looks a skill's
/// formula up (from the dats' skill table); without it skills are unknown.
/// </summary>
public sealed class CharacterWielder(CharacterStats stats, Func<uint, SkillInfo?>? skill) : IWielderStats
{
    public int Level { get { lock (stats.SyncRoot) return stats.Loaded ? stats.Level : 0; } }
    public int Heritage { get { lock (stats.SyncRoot) return stats.Heritage; } }

    public uint? Skill(uint id, bool buffed)
    {
        if (skill is null) return null;
        lock (stats.SyncRoot)
        {
            if (!stats.Loaded) return null;
            var info = skill(id);
            return buffed ? stats.SkillBuffed(id, info) : stats.SkillBase(id, info);
        }
    }

    public uint? Attribute(int id, bool buffed)
    {
        if (id is < 1 or > 6) return null;
        lock (stats.SyncRoot)
        {
            if (!stats.Loaded) return null;
            var a = (AttributeId)id;
            return buffed ? stats.AttributeCurrent(a) : stats.Attribute(a).Base;
        }
    }

    public uint? Vital(int id, bool buffed)
    {
        if (id is < 1 or > 6) return null;
        lock (stats.SyncRoot) return stats.Loaded ? stats.VitalMax((VitalId)(uint)((id + 1) / 2 * 2 - 1)) : null;
    }

    public SkillTraining Training(uint id)
    {
        lock (stats.SyncRoot) return stats.FindSkill(id)?.Training ?? SkillTraining.Untrained;
    }
}
