namespace AcClient.Core.World.Inventory;

/// <summary>
/// Equipment slots (the server's EquipMask). An item's ValidLocations is a set of these; its
/// CurrentWieldedLocation is the slot(s) it occupies while worn or wielded.
/// </summary>
[Flags]
public enum EquipMask : uint
{
    None = 0,
    HeadWear = 0x00000001, ChestWear = 0x00000002, AbdomenWear = 0x00000004, UpperArmWear = 0x00000008,
    LowerArmWear = 0x00000010, HandWear = 0x00000020, UpperLegWear = 0x00000040, LowerLegWear = 0x00000080,
    FootWear = 0x00000100, ChestArmor = 0x00000200, AbdomenArmor = 0x00000400, UpperArmArmor = 0x00000800,
    LowerArmArmor = 0x00001000, UpperLegArmor = 0x00002000, LowerLegArmor = 0x00004000, NeckWear = 0x00008000,
    WristWearLeft = 0x00010000, WristWearRight = 0x00020000, FingerWearLeft = 0x00040000, FingerWearRight = 0x00080000,
    MeleeWeapon = 0x00100000, Shield = 0x00200000, MissileWeapon = 0x00400000, MissileAmmo = 0x00800000,
    Held = 0x01000000, TwoHanded = 0x02000000, TrinketOne = 0x04000000, Cloak = 0x08000000,
    SigilOne = 0x10000000, SigilTwo = 0x20000000, SigilThree = 0x40000000,
}

/// <summary>How an entry of a container's list is filed: in the item grid, or in a side (pack) slot.</summary>
public enum ContainerType : uint
{
    NonContainer = 0,
    /// <summary>A side pack: it holds items of its own.</summary>
    Container = 1,
    /// <summary>A focus (Foci of Enchantment and the like): occupies a side slot but holds nothing.</summary>
    Foci = 2,
}

/// <summary>The glow drawn behind an item's icon (the server's UiEffects).</summary>
[Flags]
public enum UiEffects : uint
{
    None = 0, Magical = 0x1, Poisoned = 0x2, BoostHealth = 0x4, BoostMana = 0x8, BoostStamina = 0x10,
    Fire = 0x20, Lightning = 0x40, Frost = 0x80, Acid = 0x100, Bludgeoning = 0x200, Slashing = 0x400,
    Piercing = 0x800, Nether = 0x1000,
}

/// <summary>Display names for equipment slots.</summary>
public static class EquipSlots
{
    public static string Name(EquipMask slot) => slot switch
    {
        EquipMask.HeadWear => "Head",
        EquipMask.ChestWear => "Shirt",
        EquipMask.AbdomenWear => "Abdomen (worn)",
        EquipMask.UpperArmWear => "Upper arms (worn)",
        EquipMask.LowerArmWear => "Lower arms (worn)",
        EquipMask.HandWear => "Hands",
        EquipMask.UpperLegWear => "Pants",
        EquipMask.LowerLegWear => "Lower legs (worn)",
        EquipMask.FootWear => "Feet",
        EquipMask.ChestArmor => "Chest",
        EquipMask.AbdomenArmor => "Abdomen",
        EquipMask.UpperArmArmor => "Upper arms",
        EquipMask.LowerArmArmor => "Lower arms",
        EquipMask.UpperLegArmor => "Upper legs",
        EquipMask.LowerLegArmor => "Lower legs",
        EquipMask.NeckWear => "Neck",
        EquipMask.WristWearLeft => "Left wrist",
        EquipMask.WristWearRight => "Right wrist",
        EquipMask.FingerWearLeft => "Left ring",
        EquipMask.FingerWearRight => "Right ring",
        EquipMask.MeleeWeapon => "Melee weapon",
        EquipMask.Shield => "Shield",
        EquipMask.MissileWeapon => "Missile weapon",
        EquipMask.MissileAmmo => "Ammunition",
        EquipMask.Held => "Held",
        EquipMask.TwoHanded => "Two-handed",
        EquipMask.TrinketOne => "Trinket",
        EquipMask.Cloak => "Cloak",
        EquipMask.SigilOne => "Blue aetheria",
        EquipMask.SigilTwo => "Yellow aetheria",
        EquipMask.SigilThree => "Red aetheria",
        _ => slot.ToString(),
    };

    /// <summary>The single slots in <paramref name="mask"/>, lowest bit first.</summary>
    public static IEnumerable<EquipMask> Split(EquipMask mask)
    {
        for (int bit = 0; bit < 31; bit++)
        {
            var slot = (EquipMask)(1u << bit);
            if ((mask & slot) != 0) yield return slot;
        }
    }
}
