using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Loot;

/// <summary>Weapon kinds as ACE's WeaponType numbers (what LifeTank called the weapon's skill).</summary>
public enum LootWeaponType
{
    AnyMelee = -1, AnyMissile = -2, Any = 0,
    Unarmed = 1, Sword = 2, Axe = 3, Mace = 4, Spear = 5, Dagger = 6, Staff = 7, Bow = 8, Crossbow = 9, Thrown = 10, TwoHanded = 11,
}

/// <summary>Damage types (the server's DamageType bits). <see cref="Any"/> matches every weapon.</summary>
[Flags]
public enum LootDamageType
{
    Any = 0, Slash = 0x1, Pierce = 0x2, Bludgeon = 0x4, Cold = 0x8, Fire = 0x10, Acid = 0x20, Lightning = 0x40, Nether = 0x400,
}

/// <summary>
/// An item as the loot filters see it (LifeTank's acObject): what the weenie header said, plus
/// the appraisal when there is one. Percentages are whole numbers, as the appraisal panel shows them.
/// </summary>
public sealed class LootItem
{
    /// <summary>ACE PropertyInt.RareId: set on rare items.</summary>
    public const uint RareIdProperty = 17;
    /// <summary>ACE PropertyInt.NumTimesTinkered.</summary>
    public const uint TinkersProperty = 171;

    public LootItem(WorldObject obj, ItemAppraisal? appraisal, Func<uint, string?>? spellName = null)
    {
        Object = obj;
        Appraisal = appraisal;
        var a = appraisal;
        var d = obj.Details;
        Name = obj.Name;
        Type = obj.Type != ItemType.None ? obj.Type : (ItemType)(uint)(a?.Int(Prop.Int.ItemType) ?? 0);
        Value = d.Value ?? a?.Int(Prop.Int.Value) ?? 0;
        Burden = d.Burden ?? a?.Int(Prop.Int.EncumbranceVal) ?? 0;
        Workmanship = d.Workmanship is float w ? (int)Math.Round(w) : a?.Int(Prop.Int.ItemWorkmanship) ?? 0;
        Material = d.MaterialType != 0 ? (int)d.MaterialType : a?.Int(Prop.Int.MaterialType) ?? 0;
        Coverage = d.ValidLocations != EquipMask.None ? d.ValidLocations : (EquipMask)(uint)(a?.Int(Prop.Int.ValidLocations) ?? 0);
        StackSize = d.StackSize ?? 1;
        Units = d.Structure ?? a?.Int(Prop.Int.Structure) ?? 0;
        if (a is null) { Spells = Array.Empty<string>(); return; }

        ArmorLevel = a.Int(Prop.Int.ArmorLevel) ?? 0;
        WeaponType = (LootWeaponType)(a.Int(Prop.Int.WeaponType) ?? 0);
        MaxDamage = a.Weapon is { } wp && wp.Damage > 0 ? (int)wp.Damage : a.Int(Prop.Int.Damage) ?? 0;
        double variance = a.Weapon?.Variance ?? a.Float(Prop.Float.DamageVariance) ?? 0;
        MinDamage = (int)Math.Floor(MaxDamage * (1 - variance));
        DamageType = (LootDamageType)(a.Weapon is { DamageType: > 0 } wd ? (int)wd.DamageType : a.Int(Prop.Int.DamageType) ?? 0);
        DamageModPercent = Pct(a.Float(Prop.Float.DamageMod), whole: true);
        ElementBonusDamage = a.Int(Prop.Int.ElementalDamageBonus) ?? 0;
        AttackBonus = Pct(a.Float(Prop.Float.WeaponOffense));
        MeleeDefense = Pct(a.Float(Prop.Float.WeaponDefense));
        MissileDefense = Pct(a.Float(Prop.Float.WeaponMissileDefense));
        MagicDefense = Pct(a.Float(Prop.Float.WeaponMagicDefense));
        ManaConversion = a.Float(Prop.Float.ManaConversionMod) is double mc ? (int)Math.Round(mc * 100) : 0;
        PvMBonus = Pct(a.Float(Prop.Float.ElementalDamageMod));
        WieldReq = Math.Max(a.Int(Prop.Int.WieldDifficulty) ?? 0, a.Int(Prop.Int.WieldDifficulty2) ?? 0);
        ArcaneLore = a.Int(Prop.Int.ItemDifficulty) ?? 0;
        Mana = a.Int(Prop.Int.ItemCurMana) ?? 0;
        Tinkers = a.Int(TinkersProperty) ?? 0;
        IsRare = (a.Int(RareIdProperty) ?? 0) > 0;
        SpellIds = a.Spells.Where(s => (s & ItemAppraisal.ActiveEnchantment) == 0).ToArray();
        if (a.DataId(Prop.Did.Spell) is uint scroll && scroll != 0) ScrollSpell = scroll;
        else if (d.SpellId != 0) ScrollSpell = d.SpellId;
        Spells = SpellIds.Select(id => spellName?.Invoke(id)).Where(n => n is not null).Select(n => n!).ToArray();
        Description = a.String(Prop.Str.LongDesc) ?? "";
        Inscription = a.String(Prop.Str.Inscription) ?? "";
    }

    /// <summary>The bonus percentage of a 1.xx multiplier: 1.15 → 15 (or 115 when <paramref name="whole"/>).</summary>
    private static int Pct(double? multiplier, bool whole = false) =>
        multiplier is not double m || m == 0 ? 0 : (int)Math.Round((whole ? m : m - 1) * 100);

    public WorldObject Object { get; }
    public ItemAppraisal? Appraisal { get; }
    public bool Appraised => Appraisal is not null;
    public uint Guid => Object.Guid;

    public string Name { get; }
    public ItemType Type { get; }
    public int Value { get; }
    public int Burden { get; }
    public int Workmanship { get; }
    public int Material { get; }
    public EquipMask Coverage { get; }
    public int StackSize { get; }
    /// <summary>Units of salvage in a bag (its Structure).</summary>
    public int Units { get; }

    public int ArmorLevel { get; }
    public LootWeaponType WeaponType { get; }
    public int MinDamage { get; }
    public int MaxDamage { get; }
    public LootDamageType DamageType { get; }
    /// <summary>A missile weapon's damage modifier as a whole percentage (130 for x1.3).</summary>
    public int DamageModPercent { get; }
    public int ElementBonusDamage { get; }
    public int AttackBonus { get; }
    public int MeleeDefense { get; }
    public int MissileDefense { get; }
    public int MagicDefense { get; }
    public int ManaConversion { get; }
    /// <summary>A caster's bonus damage against monsters, in percent.</summary>
    public int PvMBonus { get; }
    public int WieldReq { get; }
    public int ArcaneLore { get; }
    public int Mana { get; }
    public int Tinkers { get; }
    public bool IsRare { get; }
    public IReadOnlyList<uint> SpellIds { get; } = Array.Empty<uint>();
    public IReadOnlyList<string> Spells { get; }
    /// <summary>The spell a scroll teaches, if any.</summary>
    public uint ScrollSpell { get; }
    public string Description { get; } = "";
    public string Inscription { get; } = "";

    public bool HasEpics => Spells.Any(s => s.StartsWith("Epic ") || s.StartsWith("Legendary "));
    public bool HasMajors => Spells.Any(s => s.StartsWith("Major "));
    public bool HasMinors => Spells.Any(s => s.StartsWith("Minor "));

    public bool IsArmor => (Type & ItemType.Armor) != 0;
    public bool IsMelee => (Type & ItemType.MeleeWeapon) != 0;
    public bool IsMissile => (Type & ItemType.MissileWeapon) != 0;
    public bool IsWand => (Type & ItemType.Caster) != 0;
    public bool IsSalvageBag => (Type & ItemType.TinkeringMaterial) != 0;
    public bool IsScroll => (Type & ItemType.Writable) != 0 && ScrollSpell != 0 || Name.Contains("scroll", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Name;
}
