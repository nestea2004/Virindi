using AcClient.Core.World;

namespace AcClient.Core.Automation.Loot;

/// <summary>Which of the keep rules to try (the switches of LifeTank's PassActiveFilters).</summary>
[Flags]
public enum LootChecks
{
    None = 0,
    Salvage = 0x1, Armor = 0x2, Weapon = 0x4, Wand = 0x8, MajorMinor = 0x10, Value = 0x20, Scrolls = 0x40, General = 0x80,
    /// <summary>What decides whether to pick an item up.</summary>
    Pickup = Salvage | Armor | Weapon | Wand | MajorMinor | Value | Scrolls | General,
    /// <summary>Everything that makes an item worth keeping whole rather than salvaging it.</summary>
    KeepWhole = Armor | Weapon | Wand | MajorMinor | Scrolls | General,
}

/// <summary>
/// LifeTank's loot decisions (clsLoot.ValidPickup, PhatLoot.PassActiveFilters, IsWorthAssessing):
/// what to appraise, what to pick up, and which rule wanted it.
/// </summary>
public static class LootRules
{
    /// <summary>Things never picked up: corpses, packs and chests, portals, lifestones, creatures, doors.</summary>
    public static bool CanPickUp(WorldObject o)
    {
        if ((o.DescriptionFlags & World.Interaction.ObjectDescriptionFlags.Corpse) != 0) return false;
        if (o.IsCreature || o.IsDoor) return false;
        if ((o.Type & (ItemType.Container | ItemType.Portal | ItemType.LifeStone)) != 0) return false;
        if ((o.DescriptionFlags & (World.Interaction.ObjectDescriptionFlags.Stuck | World.Interaction.ObjectDescriptionFlags.Vendor)) != 0 && o.IsInWorld) return false;
        return true;
    }

    /// <summary>LifeTank's IsWorthAssessing: kinds whose appraisal can't change the decision (money, salvage, food, comps, notes, ammo...).</summary>
    public static bool WorthAppraising(WorldObject o)
    {
        const ItemType never = ItemType.Money | ItemType.Container | ItemType.TinkeringMaterial | ItemType.PromissoryNote
            | ItemType.Food | ItemType.SpellComponents | ItemType.CraftFletchingBase | ItemType.CraftFletchingIntermediate
            | ItemType.CraftAlchemyBase | ItemType.CraftCookingBase | ItemType.Key;
        if ((o.Type & never) != 0) return false;
        // Arrows and bolts: missile ammunition, not launchers.
        if (o.Details.ValidLocations == World.Inventory.EquipMask.MissileAmmo) return false;
        return true;
    }

    /// <summary>
    /// Why an item should be picked up, or null to leave it (LifeTank's ValidPickup). The ignore list
    /// wins over everything (a change from LifeTank, where filters could still take an ignored item);
    /// then the pickup list; then, for items worth appraising, the keep rules.
    /// </summary>
    public static string? WhyPickUp(LootItem item, LootSettings s, Func<string, int>? carriedCount = null, Func<uint, bool>? knowsSpell = null)
    {
        if (!CanPickUp(item.Object)) return null;
        if (LootNameEntry.Find(s.Ignore, item.Name) is { Enabled: true }) return null;
        if (LootNameEntry.Find(s.Pickup, item.Name) is { Enabled: true } wanted)
        {
            if (wanted.Count <= 0) return "pickup list";
            int have = carriedCount?.Invoke(item.Name) ?? 0;
            return have < wanted.Count ? $"pickup list ({have}/{wanted.Count})" : null;
        }
        if (item.IsRare) return "rare";
        if (!WorthAppraising(item.Object)) return null;
        return WhyKeep(item, s, LootChecks.Pickup, knowsSpell);
    }

    /// <summary>LifeTank's PassActiveFilters: the rule (of those in <paramref name="checks"/>) that wants the item, or null.</summary>
    public static string? WhyKeep(LootItem item, LootSettings s, LootChecks checks, Func<uint, bool>? knowsSpell = null)
    {
        if (item.IsRare) return "rare";

        if ((checks & LootChecks.MajorMinor) != 0 && s.LootAny)
        {
            if (s.PickupMajors && (item.HasMajors || item.HasEpics))
            {
                bool pass = !s.MajorIgnoreBane
                    || item.Spells.Any(n => (n.StartsWith("Major ") || n.StartsWith("Epic ") || n.StartsWith("Legendary ")) && !n.Contains(" Bane"));
                if (pass) return "major spell";
            }
            if (s.PickupMinors && item.HasMinors)
            {
                var minors = item.Spells.Where(n => n.StartsWith("Minor ")).ToList();
                bool any = !s.MinorWard && !s.MinorAttribute && !s.MinorMastery;
                if (any
                    || (s.MinorWard && minors.Any(n => n.Contains("Ward")))
                    || (s.MinorAttribute && minors.Any(n => AttributeWords.Any(n.Contains)))
                    || (s.MinorMastery && minors.Any(n => n.Contains("Mastery"))))
                    return "minor spell";
            }
        }

        if ((checks & LootChecks.Value) != 0 && s.PickupValuable && item.Value >= s.PickupMinValue)
        {
            if (!s.BurdenRatio || item.Burden <= 0) return $"value {item.Value}";
            double ratio = Math.Round((double)item.Value / item.Burden);
            if (ratio >= s.MinBurdenRatio) return $"value {item.Value}, ratio {ratio}";
        }

        if ((checks & LootChecks.Armor) != 0 && s.LootArmors && item.IsArmor && FirstPass(item, s, LootFilterKind.Armor) is { } armor) return armor;
        if ((checks & LootChecks.Weapon) != 0 && s.LootWeapons && (item.IsMelee || item.IsMissile) && FirstPass(item, s, LootFilterKind.Weapon) is { } weapon) return weapon;
        if ((checks & LootChecks.Wand) != 0 && s.LootWands && item.IsWand && FirstPass(item, s, LootFilterKind.Wand) is { } wand) return wand;
        if ((checks & LootChecks.Salvage) != 0 && s.LootSalvages && FirstPass(item, s, LootFilterKind.Salvage) is { } salvage) return salvage;
        if ((checks & LootChecks.General) != 0 && FirstPass(item, s, LootFilterKind.Any) is { } general) return general;

        if ((checks & LootChecks.Scrolls) != 0 && s.UnknownScrolls && item.IsScroll && item.ScrollSpell != 0
            && knowsSpell is not null && !knowsSpell(item.ScrollSpell))
            return "unknown scroll";
        return null;
    }

    private static readonly string[] AttributeWords = { "Strength", "Endurance", "Coordination", "Quickness", "Focus", "Willpower" };

    private static string? FirstPass(LootItem item, LootSettings s, LootFilterKind kind) =>
        s.FiltersOf(kind).FirstOrDefault(f => f.Pass(item)) is { } f ? "filter " + f.Describe() : null;

    /// <summary>
    /// LifeTank's CheckValidSalvageItem: a looted item to salvage later. It must have been kept for
    /// its material (a salvage filter) and for nothing else, have a workmanship, not be salvage
    /// already, not be tinkered, and not carry majors.
    /// </summary>
    public static bool ShouldSalvage(LootItem item, LootSettings s)
    {
        if (item.Workmanship < 1 || item.IsSalvageBag || item.Tinkers > 0 || item.HasMajors || item.HasEpics || item.IsRare) return false;
        if (item.Inscription.Length > 0) return false;
        if (WorthAppraising(item.Object) && !item.Appraised) return false;
        if (!s.FiltersOf(LootFilterKind.Salvage).Any(f => f.Pass(item))) return false;
        return WhyKeep(item, s, LootChecks.KeepWhole) is null;
    }
}
