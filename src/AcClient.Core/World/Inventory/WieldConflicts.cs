namespace AcClient.Core.World.Inventory;

/// <summary>
/// What has to come off before something can be worn, as the retail client works it out (the
/// server refuses a wield into an occupied slot). The hands hold one thing: a melee weapon, a
/// missile weapon, a caster (Held) or a two-handed weapon; a two-handed weapon also takes the
/// shield's place. Anything else conflicts with what sits in the same slots.
/// </summary>
public static class WieldConflicts
{
    public const EquipMask Hands = EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.Held | EquipMask.TwoHanded;

    public static IReadOnlyList<WorldObject> For(uint item, EquipMask location, IEnumerable<(EquipMask Location, WorldObject Item)> equipped)
    {
        EquipMask blocked = location;
        if ((location & Hands) != 0) blocked |= Hands;
        if ((location & EquipMask.TwoHanded) != 0) blocked |= EquipMask.Shield;
        if ((location & EquipMask.Shield) != 0) blocked |= EquipMask.TwoHanded;
        return equipped.Where(e => e.Item.Guid != item && (e.Location & blocked) != 0).Select(e => e.Item).DistinctBy(o => o.Guid).ToList();
    }
}
