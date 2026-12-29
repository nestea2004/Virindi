using AcClient.Core.Automation.Combat;

namespace AcClient.Core.Automation.VTank.Meta;

public static partial class MetaOptions
{
    private static void RegisterCombat()
    {
        static CombatSettings? Read(BotContext ctx) => ctx.TryModule<CombatModule>()?.Settings;
        static CombatSettings Write(BotContext ctx) => ctx.Module<CombatModule>().Settings;

        Numbers["DebuffSelectionMethod"] = new(c => Read(c)?.DebuffSelectionMethod,
            (c, v) => Write(c).DebuffSelectionMethod = (int)v, 2, Min: 1);
        Known["UseRecklessness"] = new(c => Read(c)?.UseRecklessness, (c,v) => Write(c).UseRecklessness = v);
        Numbers["DropToPeaceModeRetryCount"] = new(c => Read(c)?.DropToPeaceModeRetryCount,
            (c,v) => Write(c).DropToPeaceModeRetryCount = (int)v, 100);
        // Native LifeTank uses a strict greater-than comparison. VTank specifies the inclusive minimum.
        Numbers["MinimumRingTargets"] = new(c => Read(c)?.RingNum + 1, (c,v) => Write(c).RingNum = (int)v - 1, 100, Min: 1);
        Known["AutoAttackPower"] = new(c => Read(c)?.AutoAttackPower, (c,v) => Write(c).AutoAttackPower = v);
        Known["DoJiggle"] = new(c => Read(c)?.DoJiggle, (c,v) => Write(c).DoJiggle = v);
        Known["DeleteGhostMonsters"] = new(c => Read(c)?.DeleteGhostMonsters, (c,v) => Write(c).DeleteGhostMonsters = v);
        Known["DeleteGhostMonsterByHPTracker"] = Known["DeleteGhostMonstersByHPTracker"] = new(c => Read(c)?.DeleteGhostMonstersByHPTracker,
            (c,v) => Write(c).DeleteGhostMonstersByHPTracker = v);
        Known["SwitchWandToDebuff"] = Known["SwitchWandsToDebuff"] =
            new(c => Read(c)?.SwitchWandToDebuff, (c,v) => Write(c).SwitchWandToDebuff = v);
        Numbers["AttackMinimumDistance"] = new(c => Read(c)?.AttackMinimumDistance,
            (c,v) => Write(c).AttackMinimumDistance = v, 240, Distance: true, AllowZero: true);
        Numbers["ApproachDistance"] = new(c => Read(c)?.ApproachDistance,
            (c,v) => Write(c).ApproachDistance = v, 240, Distance: true, AllowZero: true);
        Numbers["TargetSelectAngleRange"] = new(c => Read(c)?.TargetSelectAngleRange,
            (c,v) => Write(c).TargetSelectAngleRange = v, 240, Distance: true);
        Numbers["TargetSelectMethod"] = new(c => Read(c)?.TargetSelectMethod,
            (c,v) => Write(c).TargetSelectMethod = (int)v, 3, Min: 1);
        Numbers["ArcRange"] = new(c => Read(c)?.ArcRange, (c,v) => Write(c).ArcRange = v, 240, Distance: true, AllowZero: true);
        Numbers["RingDistance"] = new(c => Read(c)?.RingRange, (c,v) => Write(c).RingRange = v, 240, Distance: true);
        Numbers["UseArcs"] = new(c => Read(c) is { } s ? !s.UseArcs ? 1 : s.PreferArcs ? 3 : 2 : null, // No, At Range, Yes
            (c,v) => { Write(c).UseArcs = v != 1; Write(c).PreferArcs = v == 3; }, 3, Min: 1);
        Known["AllowDebuffFallback"] = new(c => Read(c)?.AllowDebuffFallback, (c,v) => Write(c).AllowDebuffFallback = v);
        Known["UseProjectileAwareness"] = new(c => Read(c)?.UseProjectileAwareness, (c,v) => Write(c).UseProjectileAwareness = v);
        // Plain metres in VTank too. Setting it turns the range calculation on.
        Numbers["SpellRangeFudge"] = new(c => Read(c) is { } s ? s.SpellRangeFudge ?? 0 : null,
            (c,v) => Write(c).SpellRangeFudge = v, 75, Fractional: true);
        // None, Raider, SCurrency, Both.
        Numbers["UseSpecialAmmo"] = new(c => Read(c)?.UseSpecialAmmo, (c,v) => Write(c).UseSpecialAmmo = (int)v, 3);
        Numbers["DebuffEachFirst"] = new(c => Read(c) is { } s ? !s.DebuffFirst ? 1 : s.DebuffByPriority ? 2 : 3 : null,
            (c,v) => { Write(c).DebuffFirst = v != 1; Write(c).DebuffByPriority = v == 2; }, 3, Min: 1);
        Numbers["DebuffPrecastSeconds"] = new(c => Read(c)?.DebuffPrecastSeconds, (c,v) => Write(c).DebuffPrecastSeconds = v, 120, Fractional: true);
        Numbers["SpellDiffExcessThreshold-Hunt"] = new(c => Read(c) is { } s ? s.HuntDifficultyMargin ?? 0 : null,
            (c,v) => Write(c).HuntDifficultyMargin = (int)v, 1000, Min: -1000);
        Numbers["BlacklistMonsterAttemptCount"] = new(c => Read(c)?.BlacklistMonsterAttemptCount,
            (c,v) => Write(c).BlacklistMonsterAttemptCount = (int)v, 1000, Min: 1);
        Numbers["BlacklistMonsterTimeoutSeconds"] = new(c => Read(c)?.BlacklistMonsterTimeoutSeconds,
            (c,v) => Write(c).BlacklistMonsterTimeoutSeconds = (int)v, 86400, Min: 1);
        Numbers["GhostMonsterSpellAttemptCount"] = new(c => Read(c)?.GhostMonsterSpellAttemptCount,
            (c,v) => Write(c).GhostMonsterSpellAttemptCount = (int)v, 1000, Min: 1);
        Numbers["GhostDeleteHPTrackerSeconds"] = new(c => Read(c)?.GhostDeleteHPTrackerSeconds,
            (c,v) => Write(c).GhostDeleteHPTrackerSeconds = (int)v, 86400, Min: 1);
    }
}
