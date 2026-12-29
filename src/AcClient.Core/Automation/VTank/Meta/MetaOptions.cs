using AcClient.Core.World.Combat;
using System.Globalization;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>
/// VirindiTank's options ("/vt opt set EnableNav true", Set/Get VT Option) mapped onto LifeTank's
/// settings where LifeTank has the same switch. Names are matched ignoring case, as VTank does.
/// Options LifeTank doesn't have are remembered (so Get returns what was Set) and logged once.
/// </summary>
public static partial class MetaOptions
{
    static MetaOptions()
    {
        RegisterCombat();
        RegisterAdditional();
        RegisterCraft();
        RegisterPets();
        RegisterHelpers();
        RegisterRemaining();
        Known["SplitPeas"] = new(c => c.TryModule<ComponentModule>()?.Settings.SplitPeas,
            (c,v) => c.Module<ComponentModule>().Settings.SplitPeas = v);
        Numbers["SpellCompMin-Critical"] = new(c => c.TryModule<ComponentModule>()?.Settings.Critical,
            (c,v) => c.Module<ComponentModule>().Settings.Critical = (int)v, 10000);
        Numbers["SpellCompMin-Normal"] = new(c => c.TryModule<ComponentModule>()?.Settings.Normal,
            (c,v) => c.Module<ComponentModule>().Settings.Normal = (int)v, 10000);
        Numbers["SpellCompMin-Idle"] = new(c => c.TryModule<ComponentModule>()?.Settings.Idle,
            (c,v) => c.Module<ComponentModule>().Settings.Idle = (int)v, 10000);
        Numbers["RechargeBoostAmount"] = new(c => c.TryModule<HealingModule>()?.Settings.RechargeBoostAmount,
            (c,v) => c.Module<HealingModule>().Settings.RechargeBoostAmount = (int)v, 1000);
        Numbers["RechargeBoostTimeSeconds"] = new(c => c.TryModule<HealingModule>()?.Settings.RechargeBoostTimeSeconds,
            (c,v) => c.Module<HealingModule>().Settings.RechargeBoostTimeSeconds = (int)v, 300);
        Known["ClearLevelBoostFlagOnCast"] = new(c => c.TryModule<HealingModule>()?.Settings.ClearLevelBoostFlagOnCast,
            (c,v) => c.Module<HealingModule>().Settings.ClearLevelBoostFlagOnCast = v);
    }

    private sealed record Option(Func<BotContext, bool?> Get, Action<BotContext, bool> Set);

    private static readonly Dictionary<string, Option> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EnableNav"] = new(c => c.TryModule<NavModule>()?.Settings.EnableNav, (c, v) => c.TryModule<NavModule>()?.SetEnableNav(v)),
        ["EnableCombat"] = new(c => c.TryModule<CombatModule>()?.Settings.Enabled, (c, v) => { if (c.TryModule<CombatModule>() is { } m) m.Settings.Enabled = v; }),
        ["EnableBuffing"] = new(c => c.TryModule<RebuffModule>()?.Settings.EnableBuffing, (c, v) => { if (c.TryModule<RebuffModule>() is { } m) m.Settings.EnableBuffing = v; }),
        ["EnableLooting"] = new(c => c.TryModule<LootModule>()?.Settings.EnableLooting, (c, v) => { if (c.TryModule<LootModule>() is { } m) m.Settings.EnableLooting = v; }),
        ["EnableMeta"] = new(c => c.TryModule<MetaModule>()?.Settings.Enabled, (c, v) => { if (c.TryModule<MetaModule>() is { } m) m.Settings.Enabled = v; }),
        ["StopMacroOnDeath"] = new(c => c.Macro.StopOnDeath, (c, v) => c.Macro.StopOnDeath = v),
        ["TargetLock"] = new(c => !c.TryModule<CombatModule>()?.Settings.SwitchIfBetterTarget, (c, v) => c.Module<CombatModule>().Settings.SwitchIfBetterTarget = !v),
        ["LootPriorityBoost"] = new(c => c.TryModule<LootModule>()?.Settings.BoostLootPriority, (c, v) => c.Module<LootModule>().Settings.BoostLootPriority = v),
        ["LootFellowCorpses"] = new(c => c.TryModule<LootModule>()?.Settings.LootFellowshipKills, (c, v) => c.Module<LootModule>().Settings.LootFellowshipKills = v),
        ["LootOnlyRareCorpses"] = new(c => c.TryModule<LootModule>()?.Settings.LootOnlyRareCorpses, (c, v) => c.Module<LootModule>().Settings.LootOnlyRareCorpses = v),
        ["NavPriorityBoost"] = new(c => c.TryModule<NavModule>()?.Settings.NavPriorityBoost, (c, v) => c.Module<NavModule>().Settings.NavPriorityBoost = v),
        ["OpenDoors"] = new(c => c.TryModule<NavModule>()?.Settings.OpenDoors, (c, v) => c.Module<NavModule>().Settings.OpenDoors = v),
    };

    // Distances in VTank files, commands and expressions are map units. LifeTank stores metres.
    private sealed record Numeric(Func<BotContext, double?> Get, Action<BotContext, double> Set,
        double Max, bool Distance = false, double Min = 0, bool Fractional = false, bool AllowZero = false);

    private static readonly Dictionary<string, Numeric> Numbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AttackDistance"] = new(c => c.TryModule<CombatModule>()?.Settings is { } s
            ? c.Macro.CombatType switch { CombatType.Archer => s.ArcherRadius, CombatType.Caster => s.MageRadius, _ => s.MeleeRadius }
            : null, (c,v) => {
                var s = c.Module<CombatModule>().Settings;
                s.MeleeRadius = s.MageRadius = s.ArcherRadius = v;
            }, 240, true),
        ["NavCloseStopRange"] = new(c => c.TryModule<NavModule>()?.Settings.WaypointHitRadius,
            (c,v) => c.Module<NavModule>().Settings.WaypointHitRadius = (float)v, 240, true),
        ["DoorOpenRange"] = new(c => c.TryModule<NavModule>()?.Settings.DoorOpenRange,
            (c,v) => c.Module<NavModule>().Settings.DoorOpenRange = v, 10, true),
        ["CorpseApproachRange-Max"] = new(c => c.TryModule<LootModule>()?.Settings.PickupRange,
            (c,v) => c.Module<LootModule>().Settings.PickupRange = v, 240, true),
        ["DefaultMeleeAttackHeight"] = new(c => (double?)c.TryModule<CombatModule>()?.Settings.AttackHeight,
            (c,v) => c.Module<CombatModule>().Settings.AttackHeight = (AttackHeight)(uint)v, 3, Min: 1),
        ["Recharge-Norm-HitP"] = new(c => c.TryModule<HealingModule>()?.Settings.MinHealthThreshold,
            (c,v) => c.Module<HealingModule>().Settings.MinHealthThreshold = (int)v, 100),
        ["Recharge-Norm-Stam"] = new(c => c.TryModule<RestamModule>()?.Settings.MinStamThreshold,
            (c,v) => c.Module<RestamModule>().Settings.MinStamThreshold = (int)v, 100),
        ["Recharge-Norm-Mana"] = new(c => c.TryModule<RestamModule>()?.Settings.MinManaThreshold,
            (c,v) => c.Module<RestamModule>().Settings.MinManaThreshold = (int)v, 100),
        ["RefillWornMana-Item-ManaPercent"] = new(c => c.TryModule<ManaModule>()?.Settings.RefillBelowPercent,
            (c,v) => c.Module<ManaModule>().Settings.RefillBelowPercent = (int)v, 100),
        ["RebuffTimeRemainingSeconds"] = new(c => c.TryModule<RebuffModule>()?.Settings.RebuffSecondsLeft,
            (c,v) => c.Module<RebuffModule>().Settings.RebuffSecondsLeft = (int)v, 7200),
    };

    public static IEnumerable<string> Supported => Known.Keys.Concat(Numbers.Keys)
        .Concat(["BuffProfile-Prots", "BuffProfile-Banes"]);
    public static bool IsSupported(string name) => Known.ContainsKey(name) || Numbers.ContainsKey(name) || CustomMask(name);
    public static bool IsDistance(string name) => Numbers.TryGetValue(name, out var o) && o.Distance;
    public static bool IsBoolean(string name) => Known.ContainsKey(name);

    private static bool CustomMask(string name) =>
        name.Equals("BuffProfile-Prots", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("BuffProfile-Banes", StringComparison.OrdinalIgnoreCase);

    public static string? Get(BotContext ctx, string name)
    {
        if (CustomMask(name) && ctx.TryModule<RebuffModule>()?.Settings is { } b)
            return name.EndsWith("Prots", StringComparison.OrdinalIgnoreCase) ? b.CustomProts : b.CustomBanes;
        if (Known.TryGetValue(name, out var o)) return o.Get(ctx)?.ToString();
        if (!Numbers.TryGetValue(name, out var n) || n.Get(ctx) is not double v) return null;
        return (n.Distance ? Math.Round(v / 240, 9) : v).ToString(CultureInfo.InvariantCulture);
    }

    public static bool Set(BotContext ctx, string name, string value)
    {
        if (CustomMask(name) && ctx.TryModule<RebuffModule>()?.Settings is { } b)
        {
            string mask = value.Trim().ToUpperInvariant();
            if (mask.Length == 0 || mask.Any(x => !"BPSALFC".Contains(x))) return false;
            if (name.EndsWith("Prots", StringComparison.OrdinalIgnoreCase))
            {
                b.CustomProts = mask;
                b.BuffProfile_Prots = 1;
            }
            else
            {
                b.CustomBanes = mask;
                b.BuffProfile_Banes = 1;
            }
            return true;
        }
        if (Known.TryGetValue(name, out var o))
        {
            if (o.Get(ctx) is null || ParseBool(value) is not bool flag) return false;
            o.Set(ctx, flag);
            return true;
        }
        if (!Numbers.TryGetValue(name, out var n) || n.Get(ctx) is null ||
            !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ||
            !double.IsFinite(v)) return false;
        if (n.Distance) v = Math.Round(v * 240, 4);
        if (v < n.Min || v > n.Max || (n.Distance ? !n.AllowZero && v <= 0 : !n.Fractional && v != Math.Truncate(v))) return false;
        n.Set(ctx, v);
        return true;
    }

    /// <summary>VTank's yes/no text: true/false in any case, or a number (non-zero is true).</summary>
    public static bool? ParseBool(string text)
    {
        text = text.Trim();
        if (bool.TryParse(text, out bool b)) return b;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)) return d != 0;
        return text.ToLowerInvariant() switch { "on" or "yes" => true, "off" or "no" => false, _ => null };
    }
}
