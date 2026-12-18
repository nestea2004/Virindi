using AcClient.Core.World.Interaction;

namespace AcClient.Core.World.Inventory;

/// <summary>
/// How a click uses an item, as the retail client decides it: from the item's Usable flags
/// (ItemUseable). Their high 16 bits say where a target may be; with none the item is simply used
/// (a Beast Effigy, a gem, a quest token), whatever target type it also lists. Only when the
/// server sent no flags does the target type decide.
/// </summary>
public static class UseRules
{
    /// <summary>The item is used on something else (kits, mana stones, keys, salvage): a click picks it up to choose a target.</summary>
    public static bool NeedsTarget(WorldObject item) =>
        item.Details.Useability != 0 ? (item.Details.Useability >> 16) != 0 : item.Details.TargetType != ItemType.None;

    /// <summary>
    /// Used on a target that the player can be: mana stones (on yourself they charge every equipped
    /// item that needs mana) and kits aimed at creatures (healing kits).
    /// </summary>
    public static bool UsesOnSelf(WorldObject item) =>
        NeedsTarget(item) && (item.Type.HasFlag(ItemType.ManaStone) || (item.Details.TargetType & ItemType.Creature) != 0);
}
