using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Buffs;

/// <summary>Stance motion ids (MotionStance) and the combat mode each stands for.</summary>
public static class Stances
{
    public const uint NonCombat = 0x8000003D, Magic = 0x80000049;

    public static CombatMode ModeOf(uint stance) => stance switch
    {
        0 or NonCombat => CombatMode.NonCombat,
        Magic => CombatMode.Magic,
        // Bow, crossbow, sling, thrown weapons, atlatl and thrown-with-shield.
        0x8000003F or 0x80000041 or 0x80000043 or 0x80000047 or 0x8000013B or 0x8000013C => CombatMode.Missile,
        _ => CombatMode.Melee,
    };
}

/// <summary>
/// The player's vitals as LifeTank reads them (Vitals.bas, g_Filters): current values and
/// percentages of the maximums, and the thresholds' tests.
/// </summary>
public static class VitalsInfo
{
    public static Vital Health(IBotHost host) => Buffed(host)[0];
    public static Vital Stamina(IBotHost host) => Buffed(host)[1];
    public static Vital Mana(IBotHost host) => Buffed(host)[2];

    [ThreadStatic] private static (IBotHost Host, int Version, uint H, uint S, uint M, uint E, uint Self, Vital[] Vitals)? _cache;

    /// <summary>
    /// The vitals with maximums as buffed (attribute and vital spells, vitae), as the retail panel
    /// shows them; thresholds are percentages of these, not of the unbuffed maximums.
    /// </summary>
    public static Vital[] Buffed(IBotHost host)
    {
        var sheet = host.Sheet;
        int version = host.Enchantments.Version;
        if (_cache is { } c && ReferenceEquals(c.Host, host) && c.Version == version && c.H == sheet.VitalCurrent[0] && c.S == sheet.VitalCurrent[1]
            && c.M == sheet.VitalCurrent[2] && c.E == sheet.Endurance && c.Self == sheet.Self)
            return c.Vitals;
        var vitals = BuffedVitals.Of(sheet, host.Enchantments);
        _cache = (host, version, sheet.VitalCurrent[0], sheet.VitalCurrent[1], sheet.VitalCurrent[2], sheet.Endurance, sheet.Self, vitals);
        return vitals;
    }

    /// <summary>Current as a percentage (0..100) of the maximum; 100 when the maximum is unknown.</summary>
    public static double Percent(Vital v) => v.Max == 0 ? 100 : Math.Min(100, v.Current * 100.0 / v.Max);

    public static double HealthPercent(IBotHost host) => Percent(Health(host));
    public static double StaminaPercent(IBotHost host) => Percent(Stamina(host));
    public static double ManaPercent(IBotHost host) => Percent(Mana(host));

    /// <summary>LifeTank's GetPercent test: at or under <paramref name="threshold"/> percent of the maximum.</summary>
    public static bool AtOrBelow(Vital v, double threshold) => v.Max > 0 && v.Current <= v.Max * threshold / 100.0;

    /// <summary>Whether the player's vitals are known at all (not before the first PlayerDescription).</summary>
    public static bool Known(IBotHost host) => host.PlayerGuid is not null && host.Sheet.Health.Max > 0;
}

/// <summary>Finding the player's own items (packs, side packs and what is worn).</summary>
public static class Belongings
{
    /// <summary>True when <paramref name="item"/> is carried (in the main pack or a side pack) or worn by the player.</summary>
    public static bool IsMine(IBotHost host, WorldObject item)
    {
        if (host.PlayerGuid is not { } me || item.Guid == me) return false;
        if (item.WielderId == me || item.ContainerId == me) return true;
        return item.ContainerId != 0 && host.Find(item.ContainerId) is { } pack && pack.ContainerId == me;
    }

    public static bool IsWorn(IBotHost host, WorldObject item) => host.PlayerGuid is { } me && item.WielderId == me;

    /// <summary>Every item the player carries or wears.</summary>
    public static IEnumerable<WorldObject> Items(IBotHost host) => host.Objects.Where(o => IsMine(host, o));

    /// <summary>
    /// The first carried item matching the list (LifeTank's findObjectFromList): the list is tried
    /// in order, each entry matching a name exactly or, failing that, as part of a name
    /// ("Healing Kit" finds "Treated Healing Kit"). Worn items are never picked.
    /// </summary>
    public static WorldObject? FindFromList(IBotHost host, IEnumerable<string> names)
    {
        var carried = Items(host).Where(o => !IsWorn(host, o) && o.Name.Length > 0).OrderBy(o => o.Guid).ToList();
        foreach (var raw in names)
        {
            string name = raw.Trim();
            if (name.Length == 0) continue;
            var hit = carried.FirstOrDefault(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? carried.FirstOrDefault(o => o.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return null;
    }

    /// <summary>Metres from the player (where the client predicts it is) to <paramref name="o"/>, or infinity when unknown.</summary>
    public static double FromMe(IBotHost host, WorldObject? o)
    {
        if ((host.NavPosition ?? host.Player?.Position) is not { } me || o?.Position is not { } p) return double.PositiveInfinity;
        return (me.Global - p.Global).Length();
    }

    /// <summary>Metres between two objects, or infinity when either has no position (in a pack, out of sight).</summary>
    public static double Distance(WorldObject? a, WorldObject? b)
    {
        if (a?.Position is not { } pa || b?.Position is not { } pb) return double.PositiveInfinity;
        return (pa.Global - pb.Global).Length();
    }
}
