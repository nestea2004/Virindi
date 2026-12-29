namespace AcClient.Core.World.Appraisal;

/// <summary>The character level an item asks for, to wear or wield it or to use it.</summary>
public static class LevelRequirement
{
    private const int Level = 7; // the kind of wield requirement that is about character level
    private const uint UseRequiresLevel = 369;

    /// <summary>The highest level asked for; 0 when the item asks for none.</summary>
    public static int Of(ItemAppraisal a)
    {
        int most = Math.Max(0, a.Int(UseRequiresLevel) ?? 0);
        // Up to four requirements, each a kind, what of, and how much.
        foreach (uint kind in new uint[] { 158, 270, 273, 276 })
            if (a.Int(kind) == Level) most = Math.Max(most, a.Int(kind + 2) ?? 0);
        return most;
    }

    /// <summary>Whether an item could ask for a level, so is worth appraising: not packs, coins, components or stacks of things.</summary>
    public static bool MayHave(WorldObject item) =>
        item.Details.ValidLocations != Inventory.EquipMask.None
        || ((item.Type & (ItemType.Container | ItemType.Money | ItemType.SpellComponents | ItemType.PromissoryNote)) == 0 && (item.Details.MaxStackSize ?? 1) <= 1);
}
