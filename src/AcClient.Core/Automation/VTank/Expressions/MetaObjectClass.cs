using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>
/// Decal's ObjectClass numbers (what VTank and UB call an object's class), worked out from what the
/// server says about an object: its ItemType and description flags.
/// </summary>
public static class MetaObjectClass
{
    public const int Unknown = 0, MeleeWeapon = 1, Armor = 2, Clothing = 3, Jewelry = 4, Monster = 5, Food = 6, Money = 7,
        Misc = 8, MissileWeapon = 9, Container = 10, Gem = 11, SpellComponent = 12, Key = 13, Portal = 14, TradeNote = 15,
        ManaStone = 16, Plant = 17, BaseCooking = 18, BaseAlchemy = 19, BaseFletching = 20, CraftedCooking = 21,
        CraftedAlchemy = 22, CraftedFletching = 23, Player = 24, Vendor = 25, Door = 26, Corpse = 27, Lifestone = 28,
        HealingKit = 29, Lockpick = 30, WandStaffOrb = 31, Bundle = 32, Book = 33, Journal = 34, Sign = 35, Housing = 36,
        Npc = 37, Foci = 38, Salvage = 39, Ust = 40, Services = 41, Scroll = 42;

    public static int Of(WorldObject o)
    {
        var flags = o.DescriptionFlags;
        if (o.IsPlayer || (flags & ObjectDescriptionFlags.Player) != 0) return Player;
        if ((flags & ObjectDescriptionFlags.Corpse) != 0) return Corpse;
        if ((flags & ObjectDescriptionFlags.Door) != 0) return Door;
        if ((flags & ObjectDescriptionFlags.LifeStone) != 0 || (o.Type & ItemType.LifeStone) != 0) return Lifestone;
        if ((flags & ObjectDescriptionFlags.Vendor) != 0) return Vendor;
        if ((o.Type & ItemType.Creature) != 0) return (flags & ObjectDescriptionFlags.Attackable) != 0 ? Monster : Npc;
        if ((o.Type & ItemType.Portal) != 0) return Portal;
        if ((flags & ObjectDescriptionFlags.Healer) != 0) return HealingKit;
        if ((flags & ObjectDescriptionFlags.Lockpick) != 0) return Lockpick;
        if ((o.Type & ItemType.TinkeringTool) != 0 && o.Name.Contains("Ust", StringComparison.OrdinalIgnoreCase)) return Ust;
        if ((flags & ObjectDescriptionFlags.Book) != 0) return o.Details.SpellId != 0 ? Scroll : Book;
        return o.Type switch
        {
            var t when (t & ItemType.MeleeWeapon) != 0 => MeleeWeapon,
            var t when (t & ItemType.MissileWeapon) != 0 => MissileWeapon,
            var t when (t & ItemType.Caster) != 0 => WandStaffOrb,
            var t when (t & ItemType.Armor) != 0 => Armor,
            var t when (t & ItemType.Clothing) != 0 => Clothing,
            var t when (t & ItemType.Jewelry) != 0 => Jewelry,
            var t when (t & ItemType.Food) != 0 => Food,
            var t when (t & ItemType.Money) != 0 => Money,
            var t when (t & ItemType.Container) != 0 => Container,
            var t when (t & ItemType.Gem) != 0 => Gem,
            var t when (t & ItemType.SpellComponents) != 0 => SpellComponent,
            var t when (t & ItemType.Key) != 0 => Key,
            var t when (t & ItemType.PromissoryNote) != 0 => TradeNote,
            var t when (t & ItemType.ManaStone) != 0 => ManaStone,
            var t when (t & ItemType.CraftCookingBase) != 0 => BaseCooking,
            var t when (t & ItemType.CraftAlchemyBase) != 0 => BaseAlchemy,
            var t when (t & ItemType.CraftFletchingBase) != 0 => BaseFletching,
            var t when (t & ItemType.CraftAlchemyIntermediate) != 0 => CraftedAlchemy,
            var t when (t & ItemType.CraftFletchingIntermediate) != 0 => CraftedFletching,
            var t when (t & ItemType.TinkeringMaterial) != 0 => Salvage,
            var t when (t & ItemType.Service) != 0 => Services,
            var t when (t & ItemType.Writable) != 0 => o.Details.SpellId != 0 ? Scroll : Book,
            var t when (t & ItemType.Misc) != 0 => Misc,
            _ => Unknown,
        };
    }
}
