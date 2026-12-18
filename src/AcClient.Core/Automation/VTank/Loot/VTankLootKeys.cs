using AcClient.Core.Automation.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.VTank.Loot;

/// <summary>Decal's ObjectClass, the item kinds VTClassic's ObjectClass requirement names.</summary>
public enum VTankObjectClass
{
    Unknown = 0, MeleeWeapon = 1, Armor = 2, Clothing = 3, Jewelry = 4, Monster = 5, Food = 6, Money = 7, Misc = 8,
    MissileWeapon = 9, Container = 10, Gem = 11, SpellComponent = 12, Key = 13, Portal = 14, TradeNote = 15,
    ManaStone = 16, Plant = 17, BaseCooking = 18, BaseAlchemy = 19, BaseFletching = 20, CraftedCooking = 21,
    CraftedAlchemy = 22, CraftedFletching = 23, Player = 24, Vendor = 25, Door = 26, Corpse = 27, Lifestone = 28,
    HealingKit = 29, Lockpick = 30, WandStaffOrb = 31, Bundle = 32, Book = 33, Journal = 34, Sign = 35, Housing = 36,
    Npc = 37, Foci = 38, Salvage = 39, Ust = 40, Services = 41, Scroll = 42,
}

/// <summary>
/// Decal's value keys, as VTClassic profiles store them, mapped onto what Virindi knows of an item.
/// Small numbers are the server's own property ids (PropertyInt, PropertyFloat, PropertyString);
/// Decal added its own above them: LongValueKey 0x0D000000+, DoubleValueKey 0x0A000000+,
/// StringValueKey 0x0B000000 and Slot 0x0DD00000.
/// </summary>
public static class VTankLootKeys
{
    // ---- Decal's LongValueKey extras
    public const uint Type = 0x0D000000, Icon = 0x0D000001, Container = 0x0D000002, Landblock = 0x0D000003,
        ItemSlots = 0x0D000004, PackSlots = 0x0D000005, StackCount = 0x0D000006, StackMax = 0x0D000007,
        AssociatedSpell = 0x0D000008, SlotLegacy = 0x0D000009, Wielder = 0x0D00000A, WieldingSlot = 0x0D00000B,
        Monarch = 0x0D00000C, Coverage = 0x0D00000D, EquipableSlots = 0x0D00000E, EquipType = 0x0D00000F,
        IconOutline = 0x0D000010, MissileType = 0x0D000011, UsageMask = 0x0D000012, HouseOwner = 0x0D000013,
        HookMask = 0x0D000014, HookType = 0x0D000015, Model = 0x0D000016, Flags = 0x0D000017,
        CreateFlags1 = 0x0D000018, CreateFlags2 = 0x0D000019, Category = 0x0D00001A, Behavior = 0x0D00001B,
        MagicDef = 0x0D00001C, SpecialProps = 0x0D00001D, SpellCount = 0x0D00001E, WeapSpeed = 0x0D00001F,
        EquipSkill = 0x0D000020, DamageType = 0x0D000021, MaxDamage = 0x0D000022, PhysicsDataFlags = 0x0D000027,
        ActiveSpellCount = 0x0D000028, IconOverlay = 0x0D000029, IconUnderlay = 0x0D00002A, Slot = 0x0DD00000;

    // ---- Decal's DoubleValueKey extras
    public const uint SlashProt = 0x0A000000, PierceProt = 0x0A000001, BludgeonProt = 0x0A000002, AcidProt = 0x0A000003,
        LightningProt = 0x0A000004, FireProt = 0x0A000005, ColdProt = 0x0A000006, Heading = 0x0A000007,
        ApproachDistance = 0x0A000008, SalvageWorkmanship = 0x0A000009, Scale = 0x0A00000A, Variance = 0x0A00000B,
        AttackBonus = 0x0A00000C, Range = 0x0A00000D, DamageBonus = 0x0A00000E;

    public const uint SecondaryName = 0x0B000000;

    private static readonly Dictionary<uint, string> LongNames = new()
    {
        [Type] = "Type (wcid)", [Icon] = "Icon", [Container] = "Container", [Landblock] = "Landblock", [ItemSlots] = "ItemSlots",
        [PackSlots] = "PackSlots", [StackCount] = "StackCount", [StackMax] = "StackMax", [AssociatedSpell] = "AssociatedSpell",
        [SlotLegacy] = "SlotLegacy", [Wielder] = "Wielder", [WieldingSlot] = "WieldingSlot", [Monarch] = "Monarch",
        [Coverage] = "Coverage", [EquipableSlots] = "EquipableSlots", [EquipType] = "EquipType", [IconOutline] = "IconOutline",
        [MissileType] = "MissileType", [UsageMask] = "UsageMask", [HouseOwner] = "HouseOwner", [HookMask] = "HookMask",
        [HookType] = "HookType", [Model] = "Model", [Flags] = "Flags", [CreateFlags1] = "CreateFlags1", [CreateFlags2] = "CreateFlags2",
        [Category] = "Category", [Behavior] = "Behavior", [MagicDef] = "MagicDef", [SpecialProps] = "SpecialProps",
        [SpellCount] = "SpellCount", [WeapSpeed] = "WeapSpeed", [EquipSkill] = "EquipSkill", [DamageType] = "DamageType",
        [MaxDamage] = "MaxDamage", [PhysicsDataFlags] = "PhysicsDataFlags", [ActiveSpellCount] = "ActiveSpellCount",
        [IconOverlay] = "IconOverlay", [IconUnderlay] = "IconUnderlay", [Slot] = "Slot",
        [2] = "Species", [5] = "Burden", [10] = "EquippedSlots", [17] = "RareId", [19] = "Value", [20] = "TotalValue",
        [25] = "CreatureLevel", [26] = "RestrictedToToD", [28] = "ArmorLevel", [33] = "Bonded", [36] = "Unenchantable",
        [38] = "LockpickDifficulty", [43] = "Deaths", [45] = "WandElemDmgType", [86] = "MinLevelRestrict",
        [87] = "MaxLevelRestrict", [88] = "LockpickSkillBonus", [89] = "AffectsVitalId", [90] = "HealKitSkillBonus",
        [91] = "UsesTotal", [92] = "UsesRemaining", [105] = "Workmanship", [106] = "Spellcraft", [107] = "CurrentMana",
        [108] = "MaximumMana", [109] = "LoreRequirement", [110] = "RankRequirement", [111] = "PortalRestrictions",
        [114] = "Attuned", [115] = "SkillLevelReq", [117] = "ManaCost", [131] = "Material", [158] = "WieldReqType",
        [159] = "WieldReqAttribute", [160] = "WieldReqValue", [166] = "SlayerSpecies", [170] = "NumberItemsSalvagedFrom",
        [171] = "NumberTimesTinkered", [176] = "ActivationReqSkillId", [177] = "GemSettingQty", [178] = "GemSettingType",
        [179] = "Imbued", [188] = "Heritage", [204] = "ElementalDmgBonus", [263] = "CleaveType", [265] = "ArmorSet",
        [307] = "DamageRating", [308] = "DamageResistRating", [313] = "CritRating", [314] = "CritDamageRating",
        [315] = "CritResistRating", [316] = "CritDamageResistRating", [352] = "CloakWeaveProc", [353] = "WeaponType",
        [370] = "GearDamage", [371] = "GearDamageResist", [372] = "GearCrit", [373] = "GearCritResist",
        [374] = "GearCritDamage", [375] = "GearCritDamageResist", [376] = "GearHealingBoost", [379] = "GearMaxHealth",
    };

    private static readonly Dictionary<uint, string> DoubleNames = new()
    {
        [SlashProt] = "SlashProt", [PierceProt] = "PierceProt", [BludgeonProt] = "BludgeonProt", [AcidProt] = "AcidProt",
        [LightningProt] = "LightningProt", [FireProt] = "FireProt", [ColdProt] = "ColdProt", [Heading] = "Heading",
        [ApproachDistance] = "ApproachDistance", [SalvageWorkmanship] = "SalvageWorkmanship", [Scale] = "Scale",
        [Variance] = "Variance", [AttackBonus] = "AttackBonus", [Range] = "Range", [DamageBonus] = "DamageBonus",
        [5] = "ManaRateOfChange", [29] = "MeleeDefenseBonus", [87] = "ManaTransferEfficiency", [100] = "HealingKitRestoreBonus",
        [137] = "ManaStoneChanceDestruct", [144] = "ManaCBonus", [149] = "MissileDBonus", [150] = "MagicDBonus",
        [152] = "ElementalDamageVersusMonsters",
    };

    private static readonly Dictionary<uint, string> StringNames = new()
    {
        [SecondaryName] = "SecondaryName", [1] = "Name", [5] = "Title", [7] = "Inscription", [8] = "InscribedBy",
        [14] = "UsageInstructions", [15] = "SimpleDescription", [16] = "FullDescription", [25] = "OnlyActivatedBy",
        [38] = "PortalDestination", [39] = "LastTinkeredBy", [40] = "ImbuedBy",
    };

    private static readonly Dictionary<int, string> Skills = new()
    {
        [1] = "Axe", [2] = "Bow", [3] = "Crossbow", [4] = "Dagger", [5] = "Mace", [6] = "Melee Defense", [7] = "Missile Defense",
        [9] = "Spear", [10] = "Staff", [11] = "Sword", [12] = "Thrown Weapons", [13] = "Unarmed", [14] = "Arcane Lore",
        [15] = "Magic Defense", [16] = "Mana Conversion", [18] = "Item Tinkering", [19] = "Assess Person", [20] = "Deception",
        [21] = "Healing", [22] = "Jump", [23] = "Lockpick", [24] = "Run", [27] = "Assess Creature", [28] = "Weapon Tinkering",
        [29] = "Armor Tinkering", [30] = "Magic Item Tinkering", [31] = "Creature Enchantment", [32] = "Item Enchantment",
        [33] = "Life Magic", [34] = "War Magic", [35] = "Leadership", [36] = "Loyalty", [37] = "Fletching", [38] = "Alchemy",
        [39] = "Cooking", [40] = "Salvaging", [41] = "Two Handed Combat", [42] = "Gearcraft", [43] = "Void Magic",
        [44] = "Heavy Weapons", [45] = "Light Weapons", [46] = "Finesse Weapons", [47] = "Missile Weapons", [48] = "Shield",
        [49] = "Dual Wield", [50] = "Recklessness", [51] = "Sneak Attack", [52] = "Dirty Fighting", [54] = "Summoning",
    };

    public static string LongName(uint key) => LongNames.TryGetValue(key, out var n) ? n : $"Long {key}";
    public static string DoubleName(uint key) => DoubleNames.TryGetValue(key, out var n) ? n : $"Double {key}";
    public static string StringName(uint key) => StringNames.TryGetValue(key, out var n) ? n : $"String {key}";
    public static string SkillName(int id) => Skills.TryGetValue(id, out var n) ? n : $"skill {id}";

    /// <summary>A value as the editor would show it: a material's or a skill's name where the key is one.</summary>
    public static string LongValueText(uint key, int value) => key switch
    {
        131 => AppraisalText.MaterialName(value),
        159 or 176 => SkillName(value),
        _ => value.ToString(),
    };

    /// <summary>Long keys the weenie header gives (no appraisal needed).</summary>
    public static bool LongInHeader(uint key) => key is Type or Icon or Container or Landblock or ItemSlots or PackSlots
        or StackCount or StackMax or AssociatedSpell or Wielder or WieldingSlot or Monarch or Coverage or EquipableSlots
        or EquipType or IconOutline or MissileType or UsageMask or HouseOwner or HookMask or HookType or Model or Category
        or Behavior or IconOverlay or IconUnderlay or 1 or 5 or 10 or 19;

    // ------------------------------------------------------------------ reading an item

    private static int Icon24(uint id) => (int)(id & 0x00FFFFFF);

    /// <summary>
    /// A long value: from the weenie header when it has it, else from the appraisal; null when only
    /// an appraisal can tell and there isn't one yet. An appraised item without the property gives 0
    /// (Decal's default).
    /// </summary>
    public static int? Long(LootItem item, uint key)
    {
        var o = item.Object;
        var d = o.Details;
        var a = item.Appraisal;
        switch (key)
        {
            case Type: return (int)o.WeenieClassId;
            case Icon: return Icon24(d.IconId);
            case Container: return (int)o.ContainerId;
            case Landblock: return o.Position is { } p ? unchecked((int)p.Cell) : 0;
            case ItemSlots: return d.ItemsCapacity ?? 0;
            case PackSlots: return d.ContainersCapacity ?? 0;
            case StackCount: return d.StackSize ?? 1;
            case StackMax: return d.MaxStackSize ?? 1;
            case AssociatedSpell: return d.SpellId;
            case Wielder: return (int)o.WielderId;
            case WieldingSlot: return (int)d.CurrentWieldedLocation;
            case Monarch: return (int)d.MonarchId;
            case Coverage: return (int)d.Priority;
            case EquipableSlots: return (int)d.ValidLocations;
            case EquipType: return d.CombatUse;
            case IconOutline: return (int)d.UiEffects;
            case MissileType: return d.AmmoType;
            case UsageMask: return (int)d.TargetType;
            case HouseOwner: return (int)d.HouseOwner;
            case HookMask: return d.HookItemTypes;
            case HookType: return d.HookType;
            case Model: return (int)o.SetupId;
            case Category: return (int)item.Type;
            case Behavior: return (int)o.DescriptionFlags;
            case IconOverlay: return Icon24(d.IconOverlayId);
            case IconUnderlay: return Icon24(d.IconUnderlayId);
            case 1: return (int)item.Type;
            case 5: return item.Burden;
            case 10: return (int)d.CurrentWieldedLocation;
            case 19: return item.Value;
        }
        // Header values that only some items carry; the appraisal has the rest.
        switch (key)
        {
            case 9 when d.ValidLocations != 0: return (int)d.ValidLocations;
            case 11 when d.MaxStackSize is int ms: return ms;
            case 12 when d.StackSize is int ss: return ss;
            case 91 when d.MaxStructure is ushort mx: return mx;
            case 92 when d.Structure is ushort st: return st;
            case 105 when d.Workmanship is float w: return (int)Math.Round(w);
            case 131 when d.MaterialType != 0: return (int)d.MaterialType;
        }
        if (a is null) return null;
        return key switch
        {
            SpellCount => item.SpellIds.Count,
            ActiveSpellCount => a.Spells.Count(s => (s & ItemAppraisal.ActiveEnchantment) != 0),
            WeapSpeed => a.Weapon is { } w1 ? (int)w1.Speed : a.Int(Prop.Int.WeaponTime) ?? 0,
            EquipSkill => a.Weapon is { } w2 ? (int)w2.Skill : a.Int(Prop.Int.WeaponSkill) ?? 0,
            DamageType => a.Weapon is { DamageType: > 0 } w3 ? (int)w3.DamageType : a.Int(Prop.Int.DamageType) ?? 0,
            MaxDamage => item.MaxDamage,
            28 => a.Armor is not null || a.Ints.ContainsKey(Prop.Int.ArmorLevel) ? a.Int(Prop.Int.ArmorLevel) ?? 0 : 0,
            _ when key < 0x0A000000 => a.Int(key) ?? 0,
            _ => 0, // Decal keys Virindi doesn't track (Flags, CreateFlags, MagicDef, SpecialProps, Slot...)
        };
    }

    /// <summary>A double value, as <see cref="Long"/>.</summary>
    public static double? Double(LootItem item, uint key)
    {
        var o = item.Object;
        var a = item.Appraisal;
        switch (key)
        {
            case Scale: return o.Scale;
            case ApproachDistance: return o.Details.UseRadius ?? o.UseRadius;
            case Heading: return o.Position?.Heading ?? 0;
            case SalvageWorkmanship when o.Details.Workmanship is float w: return w;
        }
        if (a is null) return null;
        return key switch
        {
            SlashProt => a.Armor?.Slash ?? a.Float(Prop.Float.ArmorModVsSlash) ?? 0,
            PierceProt => a.Armor?.Pierce ?? a.Float(Prop.Float.ArmorModVsPierce) ?? 0,
            BludgeonProt => a.Armor?.Bludgeon ?? a.Float(Prop.Float.ArmorModVsBludgeon) ?? 0,
            AcidProt => a.Armor?.Acid ?? a.Float(Prop.Float.ArmorModVsAcid) ?? 0,
            LightningProt => a.Armor?.Lightning ?? a.Float(Prop.Float.ArmorModVsElectric) ?? 0,
            FireProt => a.Armor?.Fire ?? a.Float(Prop.Float.ArmorModVsFire) ?? 0,
            ColdProt => a.Armor?.Cold ?? a.Float(Prop.Float.ArmorModVsCold) ?? 0,
            Variance => a.Weapon?.Variance ?? a.Float(Prop.Float.DamageVariance) ?? 0,
            AttackBonus => a.Weapon?.Offense is double off && off != 0 ? off : a.Float(Prop.Float.WeaponOffense) ?? 0,
            DamageBonus => a.Weapon?.DamageMod is double dm && dm != 0 ? dm : a.Float(Prop.Float.DamageMod) ?? 0,
            Range => a.Weapon?.MaxVelocity ?? a.Float(Prop.Float.MaximumVelocity) ?? 0,
            SalvageWorkmanship => a.Int(Prop.Int.ItemWorkmanship) ?? 0,
            _ when key < 0x0A000000 => a.Float(key) ?? 0,
            _ => 0,
        };
    }

    /// <summary>A string value: the name and plural come with the object; the rest need an appraisal.</summary>
    public static string? String(LootItem item, uint key)
    {
        if (key == 1) return item.Name;
        if (key == SecondaryName) return item.Object.Details.PluralName ?? "";
        if (item.Appraisal is not { } a) return null;
        return a.Strings.TryGetValue(key, out var s) ? s : "";
    }

    // ------------------------------------------------------------------ object class

    /// <summary>The item's Decal ObjectClass, worked out from its type bits and description flags as Decal does.</summary>
    public static VTankObjectClass ObjectClass(LootItem item) => ObjectClass(item.Object, item.Type);

    public static VTankObjectClass ObjectClass(WorldObject o, ItemType type)
    {
        var flags = o.DescriptionFlags;
        if ((flags & ObjectDescriptionFlags.Corpse) != 0) return VTankObjectClass.Corpse;
        if ((flags & ObjectDescriptionFlags.Door) != 0) return VTankObjectClass.Door;
        if ((flags & ObjectDescriptionFlags.LifeStone) != 0 || (type & ItemType.LifeStone) != 0) return VTankObjectClass.Lifestone;
        if ((flags & ObjectDescriptionFlags.Player) != 0 || o.IsPlayer) return VTankObjectClass.Player;
        if ((flags & ObjectDescriptionFlags.Vendor) != 0) return VTankObjectClass.Vendor;
        if ((flags & ObjectDescriptionFlags.Portal) != 0 || (type & ItemType.Portal) != 0) return VTankObjectClass.Portal;
        if ((type & ItemType.Creature) != 0)
            return (flags & ObjectDescriptionFlags.Attackable) != 0 ? VTankObjectClass.Monster : VTankObjectClass.Npc;
        if ((flags & ObjectDescriptionFlags.Lockpick) != 0) return VTankObjectClass.Lockpick;
        if ((flags & ObjectDescriptionFlags.Healer) != 0) return VTankObjectClass.HealingKit;

        if ((type & ItemType.MeleeWeapon) != 0) return VTankObjectClass.MeleeWeapon;
        if ((type & ItemType.MissileWeapon) != 0) return VTankObjectClass.MissileWeapon;
        if ((type & ItemType.Caster) != 0) return VTankObjectClass.WandStaffOrb;
        if ((type & ItemType.Armor) != 0) return VTankObjectClass.Armor;
        if ((type & ItemType.Clothing) != 0) return VTankObjectClass.Clothing;
        if ((type & ItemType.Jewelry) != 0) return VTankObjectClass.Jewelry;
        if ((type & ItemType.Food) != 0) return VTankObjectClass.Food;
        if ((type & ItemType.Money) != 0) return VTankObjectClass.Money;
        if ((type & ItemType.Container) != 0) return VTankObjectClass.Container;
        if ((type & ItemType.Gem) != 0) return VTankObjectClass.Gem;
        if ((type & ItemType.SpellComponents) != 0) return VTankObjectClass.SpellComponent;
        if ((type & ItemType.Key) != 0) return VTankObjectClass.Key;
        if ((type & ItemType.PromissoryNote) != 0) return VTankObjectClass.TradeNote;
        if ((type & ItemType.ManaStone) != 0) return VTankObjectClass.ManaStone;
        if ((type & ItemType.Service) != 0) return VTankObjectClass.Services;
        if ((type & ItemType.TinkeringTool) != 0) return VTankObjectClass.Ust;
        if ((type & ItemType.TinkeringMaterial) != 0) return VTankObjectClass.Salvage;
        if ((type & ItemType.CraftCookingBase) != 0) return VTankObjectClass.BaseCooking;
        if ((type & ItemType.CraftAlchemyBase) != 0) return VTankObjectClass.BaseAlchemy;
        if ((type & ItemType.CraftFletchingBase) != 0) return VTankObjectClass.BaseFletching;
        if ((type & ItemType.CraftAlchemyIntermediate) != 0) return VTankObjectClass.CraftedAlchemy;
        if ((type & ItemType.CraftFletchingIntermediate) != 0) return VTankObjectClass.CraftedFletching;
        if ((type & ItemType.Writable) != 0)
        {
            if (o.Name.Contains("Scroll", StringComparison.OrdinalIgnoreCase) || o.Details.SpellId != 0) return VTankObjectClass.Scroll;
            if (o.Name.Contains("Journal", StringComparison.OrdinalIgnoreCase)) return VTankObjectClass.Journal;
            return VTankObjectClass.Book;
        }
        if (o.Name.StartsWith("Foci of", StringComparison.OrdinalIgnoreCase)) return VTankObjectClass.Foci;
        if ((type & (ItemType.Misc | ItemType.Useless | ItemType.Gameboard)) != 0) return VTankObjectClass.Misc;
        return type == ItemType.None ? VTankObjectClass.Unknown : VTankObjectClass.Misc;
    }
}
