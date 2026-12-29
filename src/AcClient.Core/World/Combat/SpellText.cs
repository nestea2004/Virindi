using AcClient.Core.Dat.Spells;

namespace AcClient.Core.World.Combat;

/// <summary>Words for a spell's tooltip: its level as the game writes it, what it can be cast on, and whether it is usable now.</summary>
public static class SpellText
{
    /// <summary>A spell level as the game writes it: I to IX (other levels as digits, 0 as nothing).</summary>
    public static string Roman(int level) => level switch
    {
        1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX",
        _ => level > 0 ? level.ToString() : "",
    };

    private const ItemType Weapons = ItemType.MeleeWeapon | ItemType.MissileWeapon | ItemType.Caster;
    private const ItemType Wearables = ItemType.Armor | ItemType.Clothing;

    /// <summary>
    /// What the spell is cast on, from its target mask (ItemType bits) and flags: "Self",
    /// "Hostile creature", "Creature", "Weapon", "Armor", "Portal" and so on.
    /// </summary>
    public static string Targets(SpellInfo spell)
    {
        if (spell.IsUntargeted) return spell.Type is SpellType.PortalRecall or SpellType.PortalSummon or SpellType.PortalLink ? "None (portal magic)" : "None";
        if (spell.IsSelf) return "Self";
        var mask = (ItemType)spell.TargetMask;
        bool fellow = (spell.Flags & SpellFlags.FellowshipSpell) != 0 || spell.Type is SpellType.FellowBoost or SpellType.FellowEnchantment or SpellType.FellowDispel or SpellType.FellowPortalSending;
        if (fellow) return "Fellowship";
        if ((mask & ItemType.Creature) != 0)
            return spell.IsBeneficial ? "Creature (yourself or another)" : "Hostile creature";
        var parts = new List<string>();
        if ((mask & Weapons) == Weapons) parts.Add("Weapon or caster");
        else
        {
            if ((mask & ItemType.MeleeWeapon) != 0) parts.Add("Melee weapon");
            if ((mask & ItemType.MissileWeapon) != 0) parts.Add("Missile weapon");
            if ((mask & ItemType.Caster) != 0) parts.Add("Caster");
        }
        if ((mask & Wearables) == Wearables) parts.Add("Armor or clothing");
        else
        {
            if ((mask & ItemType.Armor) != 0) parts.Add("Armor");
            if ((mask & ItemType.Clothing) != 0) parts.Add("Clothing");
        }
        if ((mask & ItemType.Jewelry) != 0) parts.Add("Jewelry");
        if ((mask & ItemType.Portal) != 0) parts.Add("Portal");
        if ((mask & ItemType.Lockable) != 0) parts.Add("Lock");
        if ((mask & ItemType.Container) != 0) parts.Add("Container");
        return parts.Count > 0 ? string.Join(", ", parts) : "Item";
    }

    /// <summary>A short kind of spell for the tooltip ("Projectile", "Enchantment", "Recall").</summary>
    public static string Kind(SpellInfo spell) => spell.Type switch
    {
        SpellType.Enchantment or SpellType.FellowEnchantment => spell.IsBeneficial ? "Enchantment" : "Hex",
        SpellType.Projectile or SpellType.LifeProjectile or SpellType.EnchantmentProjectile => "Projectile",
        SpellType.Boost or SpellType.FellowBoost => spell.IsBeneficial ? "Restoration" : "Drain",
        SpellType.Transfer => "Transfer",
        SpellType.PortalLink => "Portal tie",
        SpellType.PortalRecall => "Recall",
        SpellType.PortalSummon => "Summon portal",
        SpellType.PortalSending or SpellType.FellowPortalSending => "Portal sending",
        SpellType.Dispel or SpellType.FellowDispel => "Dispel",
        _ => "",
    };
}

/// <summary>Whether a spell on the bar can be cast right now, as the slot shows it.</summary>
public enum SpellUsability
{
    /// <summary>Castable as far as the client can tell.</summary>
    Ready,
    /// <summary>Current mana is below the base cost. Mana Conversion can lower the real cost, so the cast is still allowed.</summary>
    LowMana,
    /// <summary>Not in the spellbook (forgotten, or the bar came from another character).</summary>
    NotKnown,
}

/// <summary>The slot state rules, kept out of the UI so they can be tested.</summary>
public static class SpellUse
{
    /// <summary>Unknown spells first, then mana against the base cost (0 cost never runs short).</summary>
    public static SpellUsability Check(bool known, uint baseMana, uint currentMana) =>
        !known ? SpellUsability.NotKnown
        : baseMana > 0 && currentMana < baseMana ? SpellUsability.LowMana
        : SpellUsability.Ready;
}
