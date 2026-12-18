using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Loot;

/// <summary>What a loot filter applies to (LifeTank's eLootFilterType, plus a general kind for any item).</summary>
public enum LootFilterKind { Armor, Weapon, Wand, Salvage, Any }

/// <summary>
/// One loot rule (LifeTank's clsLootFilter): an item passes when it is of the filter's kind and
/// meets every limit set. Limits left at their defaults match everything. Field names follow
/// LifeTank's; <see cref="NameContains"/>, <see cref="SpellContains"/>, <see cref="MinValue"/> and
/// <see cref="MaxBurden"/> are additions (LifeTank's armor type is a name, so it is a name test here).
/// </summary>
public sealed class LootFilter
{
    public LootFilterKind Kind { get; set; } = LootFilterKind.Armor;
    public bool Enabled { get; set; } = true;
    /// <summary>A label the player gives the rule (shown in the list).</summary>
    public string Label { get; set; } = "";

    // ---- every kind
    /// <summary>Part of the item's name (any case); empty matches every name. Several parts separated by '|' match any.</summary>
    public string NameContains { get; set; } = "";
    /// <summary>Part of the name of one of the item's spells; empty matches without looking at spells.</summary>
    public string SpellContains { get; set; } = "";
    public int MinWork { get; set; } = 1;
    public int MaxWork { get; set; } = 10;
    public int MinValue { get; set; }
    public int MaxValue { get; set; } = 99999;
    /// <summary>0 for no limit.</summary>
    public int MaxBurden { get; set; }

    // ---- armor
    /// <summary>Slots the armor must cover (any of them); None for any coverage.</summary>
    public EquipMask ArmorCoverage { get; set; }
    public int ArmorMinAL { get; set; }

    // ---- weapons
    public LootWeaponType WeaponType { get; set; } = LootWeaponType.Any;
    public int WeaponMinLowDmg { get; set; }
    public int WeaponMinHighDmg { get; set; }
    public LootDamageType WeaponElement { get; set; } = LootDamageType.Any;
    /// <summary>Missile weapons: the least damage modifier, as a whole percent (130 for x1.3).</summary>
    public int WeaponMinMod { get; set; }
    public int WeaponMinAttackBonus { get; set; }
    public int WeaponMinDefenseBonus { get; set; }
    public int WeaponMaxWieldReq { get; set; } = 999;
    /// <summary>Missile weapons: the least elemental bonus damage.</summary>
    public int WeaponMinBonusDmg { get; set; }

    // ---- wands
    public int WandManaC { get; set; }
    public int WandMagicD { get; set; }
    public int WandMeleeD { get; set; }
    public int WandPVM { get; set; }
    public int WandMaxWieldReq { get; set; } = 999;

    // ---- salvage
    /// <summary>The material (ACE MaterialType) an item must be made of to be kept for salvage.</summary>
    public int SalvageMaterial { get; set; }
    /// <summary>Combine bags of different workmanship up to the salvage page's "combine up to" limit.</summary>
    public bool SalvageCombine { get; set; } = true;

    public LootFilter Clone() => (LootFilter)MemberwiseClone();

    /// <summary>Whether this filter applies to items of the item's kind at all.</summary>
    public bool AppliesTo(LootItem item) => Kind switch
    {
        LootFilterKind.Armor => item.IsArmor,
        LootFilterKind.Weapon => item.IsMelee || item.IsMissile,
        LootFilterKind.Wand => item.IsWand,
        LootFilterKind.Salvage => item.Material != 0,
        _ => true,
    };

    /// <summary>LifeTank's PassFilter: whether the item passes this filter.</summary>
    public bool Pass(LootItem item)
    {
        if (!Enabled || !AppliesTo(item)) return false;
        if (!NameMatches(item.Name)) return false;
        if (SpellContains.Length > 0 && !item.Spells.Any(s => s.Contains(SpellContains, StringComparison.OrdinalIgnoreCase))) return false;
        if (MaxBurden > 0 && item.Burden > MaxBurden) return false;
        if (item.Value < MinValue) return false;

        switch (Kind)
        {
            case LootFilterKind.Armor:
                if (ArmorCoverage != EquipMask.None && (item.Coverage & ArmorCoverage) == 0) return false;
                if (item.ArmorLevel < ArmorMinAL) return false;
                return item.Workmanship <= MaxWork && item.Value <= MaxValue;

            case LootFilterKind.Weapon:
                if (item.IsMissile)
                {
                    if (WeaponType != LootWeaponType.Any && WeaponType != LootWeaponType.AnyMissile && item.WeaponType != WeaponType) return false;
                    if (item.DamageModPercent < WeaponMinMod) return false;
                    if (item.ElementBonusDamage < WeaponMinBonusDmg) return false;
                }
                else
                {
                    if (WeaponType != LootWeaponType.Any && WeaponType != LootWeaponType.AnyMelee && item.WeaponType != WeaponType) return false;
                    if (item.MinDamage < WeaponMinLowDmg || item.MaxDamage < WeaponMinHighDmg) return false;
                    if (item.AttackBonus < WeaponMinAttackBonus) return false;
                }
                if (WeaponElement != LootDamageType.Any && item.DamageType != WeaponElement) return false;
                if (item.MeleeDefense < WeaponMinDefenseBonus) return false;
                if (item.WieldReq > WeaponMaxWieldReq) return false;
                return item.Workmanship <= MaxWork && item.Value <= MaxValue;

            case LootFilterKind.Wand:
                if (item.ManaConversion < WandManaC) return false;
                if (item.MagicDefense < WandMagicD) return false;
                if (item.MeleeDefense < WandMeleeD) return false;
                if (item.PvMBonus < WandPVM) return false;
                if (item.WieldReq > WandMaxWieldReq) return false;
                return item.Workmanship <= MaxWork && item.Value <= MaxValue;

            case LootFilterKind.Salvage:
                return item.Material == SalvageMaterial && item.Workmanship >= MinWork && item.Workmanship <= MaxWork;

            default:
                return (item.Workmanship == 0 || item.Workmanship >= MinWork) && item.Workmanship <= MaxWork && item.Value <= MaxValue;
        }
    }

    private bool NameMatches(string name)
    {
        if (NameContains.Length == 0) return true;
        foreach (var part in NameContains.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>A one-line description for lists: "Armor: Celdon, AL 200+, work ≤ 6".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Label.Length > 0) parts.Add(Label);
        if (NameContains.Length > 0) parts.Add($"\"{NameContains}\"");
        switch (Kind)
        {
            case LootFilterKind.Armor:
                if (ArmorCoverage != EquipMask.None) parts.Add(string.Join("/", EquipSlots.Split(ArmorCoverage).Select(EquipSlots.Name)));
                if (ArmorMinAL > 0) parts.Add($"AL {ArmorMinAL}+");
                break;
            case LootFilterKind.Weapon:
                if (WeaponType != LootWeaponType.Any) parts.Add(WeaponType.ToString());
                if (WeaponMinHighDmg > 0 || WeaponMinLowDmg > 0) parts.Add($"dmg {WeaponMinLowDmg}-{WeaponMinHighDmg}+");
                if (WeaponMinMod > 0) parts.Add($"mod {WeaponMinMod}%+");
                if (WeaponMinBonusDmg > 0) parts.Add($"+{WeaponMinBonusDmg} elem");
                if (WeaponMinAttackBonus > 0) parts.Add($"atk {WeaponMinAttackBonus}%+");
                if (WeaponMinDefenseBonus > 0) parts.Add($"def {WeaponMinDefenseBonus}%+");
                if (WeaponElement != LootDamageType.Any) parts.Add(WeaponElement.ToString());
                if (WeaponMaxWieldReq < 999) parts.Add($"wield ≤ {WeaponMaxWieldReq}");
                break;
            case LootFilterKind.Wand:
                if (WandManaC > 0) parts.Add($"manaC {WandManaC}%+");
                if (WandMagicD > 0) parts.Add($"magicD {WandMagicD}%+");
                if (WandMeleeD > 0) parts.Add($"meleeD {WandMeleeD}%+");
                if (WandPVM > 0) parts.Add($"pvm {WandPVM}%+");
                if (WandMaxWieldReq < 999) parts.Add($"wield ≤ {WandMaxWieldReq}");
                break;
            case LootFilterKind.Salvage:
                parts.Add(World.Appraisal.AppraisalText.MaterialName(SalvageMaterial));
                parts.Add($"work {MinWork}+");
                if (SalvageCombine) parts.Add("combine");
                break;
        }
        if (SpellContains.Length > 0) parts.Add($"spell \"{SpellContains}\"");
        if (Kind != LootFilterKind.Salvage && MaxWork < 10) parts.Add($"work ≤ {MaxWork}");
        if (MinValue > 0) parts.Add($"value {MinValue}+");
        if (MaxValue < 99999) parts.Add($"value ≤ {MaxValue}");
        if (MaxBurden > 0) parts.Add($"burden ≤ {MaxBurden}");
        return $"{Kind}: " + (parts.Count == 0 ? "anything" : string.Join(", ", parts));
    }
}

/// <summary>A name in the pickup or ignore list (LifeTank's lstPickup / lstIgnore rows).</summary>
public sealed class LootNameEntry
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Whole name (any case) rather than part of it.</summary>
    public bool ExactMatch { get; set; } = true;
    /// <summary>Pickup list: keep picking up until this many are carried; 0 for no limit.</summary>
    public int Count { get; set; }

    public bool Matches(string itemName) =>
        ExactMatch ? string.Equals(itemName, Name, StringComparison.OrdinalIgnoreCase)
                   : Name.Length > 0 && itemName.Contains(Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>LifeTank's FindItemInList: an exact entry wins over a partial one.</summary>
    public static LootNameEntry? Find(IEnumerable<LootNameEntry> list, string itemName)
    {
        LootNameEntry? partial = null;
        foreach (var e in list)
        {
            if (!e.Matches(itemName)) continue;
            if (e.ExactMatch) return e;
            partial ??= e;
        }
        return partial;
    }
}
