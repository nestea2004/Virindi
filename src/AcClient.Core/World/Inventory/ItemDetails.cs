namespace AcClient.Core.World.Inventory;

/// <summary>
/// What the CreateObject weenie header says about an object as an item: icon, stack, value,
/// burden, where it can be worn, and so on. Optional fields the server left out are null (or 0
/// for the ones whose absence means nothing). Kept up to date by property updates.
/// </summary>
public sealed class ItemDetails
{
    /// <summary>The icon (0x06… RenderSurface); 0 for none.</summary>
    public uint IconId { get; set; }
    /// <summary>Drawn over the icon (enchantment, tinkering marks); 0 for none.</summary>
    public uint IconOverlayId { get; set; }
    /// <summary>Drawn under the icon (the item's background); 0 for none.</summary>
    public uint IconUnderlayId { get; set; }

    public string? PluralName { get; set; }
    /// <summary>Item slots of a container (102 for a main pack, 24 for a side pack).</summary>
    public int? ItemsCapacity { get; set; }
    /// <summary>Side-pack slots of a container (7 for a character).</summary>
    public int? ContainersCapacity { get; set; }
    public ushort AmmoType { get; set; }
    public int? Value { get; set; }
    /// <summary>The server's Usable flags (how and on what the item can be used); 0 = not usable.</summary>
    public uint Useability { get; set; }
    public float? UseRadius { get; set; }
    /// <summary>Item types this can be used on (keys: Lockable, healing kits: Creature...).</summary>
    public ItemType TargetType { get; set; }
    public UiEffects UiEffects { get; set; }
    public sbyte CombatUse { get; set; }
    /// <summary>Uses left / uses in total (kits, keys with charges).</summary>
    public ushort? Structure { get; set; }
    public ushort? MaxStructure { get; set; }
    public int? StackSize { get; set; }
    public int? MaxStackSize { get; set; }
    public EquipMask ValidLocations { get; set; }
    public EquipMask CurrentWieldedLocation { get; set; }
    /// <summary>Clothing layering priority (CoverageMask); which layer of a slot it covers.</summary>
    public uint Priority { get; set; }
    public byte RadarBlipColor { get; set; }
    public byte RadarBehavior { get; set; }
    public ushort PhysicsScript { get; set; }
    public float? Workmanship { get; set; }
    /// <summary>Burden in units (displayed as-is).</summary>
    public int? Burden { get; set; }
    public ushort SpellId { get; set; }
    public uint HouseOwner { get; set; }
    /// <summary>A house's: who may go in.</summary>
    public Housing.HouseRestrictions? HouseRestrictions { get; set; }
    public int HookItemTypes { get; set; }
    public uint MonarchId { get; set; }
    public ushort HookType { get; set; }
    public uint MaterialType { get; set; }
    public int CooldownId { get; set; }
    public double CooldownDuration { get; set; }
    public uint PetOwner { get; set; }

    /// <summary>The ObjectDescriptionFlags (inscribable, stuck, attackable, ...) as sent.</summary>
    public uint DescriptionFlags { get; set; }

    private static readonly System.Reflection.PropertyInfo[] Sent =
        typeof(ItemDetails).GetProperties().Where(p => p.CanWrite && p.Name != nameof(CurrentWieldedLocation)).ToArray();

    /// <summary>Takes over everything a newer description says, except where it is worn (the inventory's messages say that).</summary>
    public void CopyFrom(ItemDetails newer)
    {
        foreach (var p in Sent) p.SetValue(this, p.GetValue(newer));
    }

    public bool IsStackable => MaxStackSize is > 1;
    public bool CanWield => ValidLocations != EquipMask.None;
}
