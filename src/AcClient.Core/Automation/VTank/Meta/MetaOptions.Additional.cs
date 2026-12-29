using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.FellowCommands;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;

namespace AcClient.Core.Automation.VTank.Meta;

public static partial class MetaOptions
{
    private static void RegisterAdditional()
    {
        // The aliases are used by several older routes and metas.
        Numbers["OpenDoorRange"] = Numbers["DoorOpenRange"];
        Numbers["NavCloseTopRange"] = Numbers["NavCloseStopRange"];
        Numbers["NavFarStopRange"] = new(c => c.TryModule<NavModule>()?.Settings.NavFarStopRange,
            (c, v) => c.Module<NavModule>().Settings.NavFarStopRange = v, 2400, Distance: true, AllowZero: true);
        Numbers["UsePortalDistance"] = new(c => c.TryModule<NavModule>()?.Settings.UsePortalDistance,
            (c, v) => c.Module<NavModule>().Settings.UsePortalDistance = (float)v, 25, Distance: true, AllowZero: true);
        Numbers["CorpseApproachRange-Min"] = new(c => c.TryModule<LootModule>()?.Settings.MinCorpseRange,
            (c, v) => c.Module<LootModule>().Settings.MinCorpseRange = v, 240, Distance: true, AllowZero: true);
        Numbers["CorpseCacheTimeoutMinutes"] = new(c => c.TryModule<LootModule>()?.Settings.CorpseCacheTimeoutMinutes,
            (c, v) => c.Module<LootModule>().Settings.CorpseCacheTimeoutMinutes = (int)v, 1440, Min: 1);
        Numbers["CorpseItemAppearanceTimeoutSeconds"] = new(c => c.TryModule<LootModule>()?.Settings.CorpseItemAppearanceTimeoutSeconds,
            (c, v) => c.Module<LootModule>().Settings.CorpseItemAppearanceTimeoutSeconds = v, 120, Fractional: true);
        Numbers["CorpseItemIDTimeoutSeconds"] = new(c => c.TryModule<LootModule>()?.Settings.CorpseItemIDTimeoutSeconds,
            (c, v) => c.Module<LootModule>().Settings.CorpseItemIDTimeoutSeconds = v, 120, Min: 0.1, Fractional: true);
        Known["CombineSalvage"] = new(c => c.TryModule<SalvageModule>()?.Settings.CombineSalvage,
            (c, v) => c.Module<SalvageModule>().Settings.CombineSalvage = v);
        Known["GoToPeaceModeToUseKits"] = new(c => c.TryModule<HealingModule>()?.Settings.UsePeaceHeal,
            (c, v) => c.Module<HealingModule>().Settings.UsePeaceHeal = v);
        Numbers["BuffCastRecast_Seconds"] = new(c => c.TryModule<RebuffModule>()?.Settings.RecastSeconds,
            (c, v) => c.Module<RebuffModule>().Settings.RecastSeconds = (int)v, 7200);
        Numbers["BuffCastRecastReset_Seconds"] = new(c => c.TryModule<RebuffModule>()?.Settings.RecastResetSeconds,
            (c, v) => c.Module<RebuffModule>().Settings.RecastResetSeconds = (int)v, 7200);
        Numbers["ManaToHealthMultiplier"] = new(c => c.TryModule<HealingModule>()?.Settings.ManaToHealthMultiplier,
            (c, v) => c.Module<HealingModule>().Settings.ManaToHealthMultiplier = v, 10, Fractional: true);
        Numbers["HelperDistanceHitP"] = new(c => c.TryModule<FellowHealModule>()?.Settings is { } s ? s.HealthRange ?? s.AssistRange : null,
            (c, v) => c.Module<FellowHealModule>().Settings.HealthRange = v, 240, Distance: true);
        Numbers["HelperDistanceStam"] = new(c => c.TryModule<FellowHealModule>()?.Settings is { } s ? s.StamRange ?? s.AssistRange : null,
            (c, v) => c.Module<FellowHealModule>().Settings.StamRange = v, 240, Distance: true);
        Numbers["HelperDistanceMana"] = new(c => c.TryModule<FellowHealModule>()?.Settings is { } s ? s.ManaRange ?? s.AssistRange : null,
            (c, v) => c.Module<FellowHealModule>().Settings.ManaRange = v, 240, Distance: true);
        Known["DoHelp"] = new(c => c.TryModule<FellowHealModule>()?.Settings is { } s
            ? s.HealFellow || s.StamFellow || s.ManaFellow : null, (c, v) =>
        {
            var s = c.Module<FellowHealModule>().Settings;
            s.HealFellow = s.StamFellow = s.ManaFellow = v;
        });
        Numbers["Recharge-NoTarg-HitP"] = new(c => c.TryModule<HealingModule>()?.Settings.NoTargetHealthThreshold,
            (c, v) => c.Module<HealingModule>().Settings.NoTargetHealthThreshold = (int)v, 100);
        Numbers["Recharge-NoTarg-Stam"] = new(c => c.TryModule<RestamModule>()?.Settings.NoTargetStamThreshold,
            (c, v) => c.Module<RestamModule>().Settings.NoTargetStamThreshold = (int)v, 100);
        Numbers["Recharge-NoTarg-Mana"] = new(c => c.TryModule<RestamModule>()?.Settings.NoTargetManaThreshold,
            (c, v) => c.Module<RestamModule>().Settings.NoTargetManaThreshold = (int)v, 100);
        Numbers["Recharge-Helper-HitP"] = new(c => c.TryModule<FellowHealModule>()?.Settings.FellowHealthThreshold,
            (c, v) => c.Module<FellowHealModule>().Settings.FellowHealthThreshold = (int)v, 100);
        Numbers["Recharge-Helper-Stam"] = new(c => c.TryModule<FellowHealModule>()?.Settings.FellowStamThreshold,
            (c, v) => c.Module<FellowHealModule>().Settings.FellowStamThreshold = (int)v, 100);
        Numbers["Recharge-Helper-Mana"] = new(c => c.TryModule<FellowHealModule>()?.Settings.FellowManaThreshold,
            (c, v) => c.Module<FellowHealModule>().Settings.FellowManaThreshold = (int)v, 100);
        Numbers["MinimumHealKitSuccessChance"] = new(c => c.TryModule<HealingModule>()?.Settings.MinimumHealKitSuccessChance,
            (c, v) => c.Module<HealingModule>().Settings.MinimumHealKitSuccessChance = (int)v, 100);
        Known["UseKitsInMagicMode"] = new(c => c.TryModule<HealingModule>()?.Settings.UseKitsInMagicMode,
            (c, v) => c.Module<HealingModule>().Settings.UseKitsInMagicMode = v);
        Numbers["StaminaToHealthMultiplier"] = new(c => c.TryModule<HealingModule>()?.Settings.StaminaToHealthMultiplier,
            (c, v) => c.Module<HealingModule>().Settings.StaminaToHealthMultiplier = v, 10, Fractional: true);
        Known["FollowAroundCorners"] = new(c => c.TryModule<NavModule>()?.Settings.FollowAroundCorners,
            (c, v) => c.Module<NavModule>().Settings.FollowAroundCorners = v);
        Known["ReadUnknownScrolls"] = new(c => c.TryModule<ScrollModule>()?.Settings.LearnScrolls,
            (c, v) => c.Module<ScrollModule>().Settings.LearnScrolls = v);
        Known["LootAllCorpses"] = new(c => c.TryModule<LootModule>()?.Settings.LootAllCorpses,
            (c, v) => c.Module<LootModule>().Settings.LootAllCorpses = v);
        Numbers["BlacklistCorpseOpenAttemptCount"] = new(c => c.TryModule<LootModule>()?.Settings.BlacklistCorpseOpenAttemptCount,
            (c, v) => c.Module<LootModule>().Settings.BlacklistCorpseOpenAttemptCount = (int)v, 100, Min: 1);
        Numbers["BlacklistCorpseOpenTimeoutSeconds"] = new(c => c.TryModule<LootModule>()?.Settings.BlacklistCorpseOpenTimeoutSeconds,
            (c, v) => c.Module<LootModule>().Settings.BlacklistCorpseOpenTimeoutSeconds = (int)v, 3600);
        Numbers["CorpseOpenTimeoutSeconds"] = new(c => c.TryModule<LootModule>()?.Settings.CorpseOpenTimeoutSeconds,
            (c, v) => c.Module<LootModule>().Settings.CorpseOpenTimeoutSeconds = (int)v, 60, Min: 1);
        Numbers["CorpseLootItemMaxAttempts"] = new(c => c.TryModule<LootModule>()?.Settings.CorpseLootItemMaxAttempts,
            (c, v) => c.Module<LootModule>().Settings.CorpseLootItemMaxAttempts = (int)v, 100, Min: 1);
        Known["RefillWornMana"] = new(c => c.TryModule<ManaModule>()?.Settings.UseManaCharge,
            (c, v) => c.Module<ManaModule>().Settings.UseManaCharge = v);
        Known["ManaChargesWhenOff"] = new(c => c.TryModule<ManaModule>()?.Settings.ManaChargesWhenOff,
            (c, v) => c.Module<ManaModule>().Settings.ManaChargesWhenOff = v);
        Numbers["ManaTankMinimumMana"] = new(c => c.TryModule<ManaModule>()?.Settings.ManaTankMinimumMana,
            (c, v) => c.Module<ManaModule>().Settings.ManaTankMinimumMana = (int)v, 1000000);
        Numbers["ManaStoneLootCount"] = new(c => c.TryModule<ManaModule>()?.Settings.ManaStoneLootCount,
            (c, v) => c.Module<ManaModule>().Settings.ManaStoneLootCount = (int)v, 100);
        Known["IdleBuffTopoff"] = new(c => c.TryModule<RebuffModule>()?.Settings.IdleBuffTopoff,
            (c, v) => c.Module<RebuffModule>().Settings.IdleBuffTopoff = v);
        Numbers["IdleBuffTopoffTimeSeconds"] = new(c => c.TryModule<RebuffModule>()?.Settings.IdleBuffTopoffTimeSeconds,
            (c, v) => c.Module<RebuffModule>().Settings.IdleBuffTopoffTimeSeconds = (int)v, 7200);
        Known["FastCastBuffs"] = new(c => c.TryModule<RebuffModule>()?.Settings.FastCastBuffs,
            (c, v) => c.Module<RebuffModule>().Settings.FastCastBuffs = v);
        Numbers["SpellDiffExcessThreshold-Buff"] = new(c => c.TryModule<RebuffModule>() is { } m ? m.Settings.SpellDifficultyMargin ?? 0 : null,
            (c, v) => c.Module<RebuffModule>().Settings.SpellDifficultyMargin = (int)v, 500, Min: -500);
        Numbers["BuffProfile_Banes"] = new(c => c.TryModule<RebuffModule>()?.Settings.BuffProfile_Banes,
            (c, v) => c.Module<RebuffModule>().Settings.BuffProfile_Banes = (int)v, 8);
        Numbers["BuffProfile_Prots"] = new(c => c.TryModule<RebuffModule>()?.Settings.BuffProfile_Prots,
            (c, v) => c.Module<RebuffModule>().Settings.BuffProfile_Prots = (int)v, 8);
        Known["AutoStack"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.AutoStack,
            (c, v) => c.Module<MaintenanceModule>().Settings.AutoStack = v);
        Known["AutoCram"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.AutoCram,
            (c, v) => c.Module<MaintenanceModule>().Settings.AutoCram = v);
        Known["IdlePeaceMode"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.IdlePeaceMode,
            (c, v) => c.Module<MaintenanceModule>().Settings.IdlePeaceMode = v);
        Known["UseDispelItems"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.UseDispelItems,
            (c, v) => c.Module<MaintenanceModule>().Settings.UseDispelItems = v);
        Known["SummonPets"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.SummonPets,
            (c, v) => c.Module<MaintenanceModule>().Settings.SummonPets = v);
        Numbers["PetRangeMode"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.PetRangeMode,
            (c, v) => c.Module<MaintenanceModule>().Settings.PetRangeMode = (int)v, 1);
        Numbers["PetMonsterDensity"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.PetMonsterDensity,
            (c, v) => c.Module<MaintenanceModule>().Settings.PetMonsterDensity = (int)v, 100, Min: 1);
        Numbers["PetCustomRange"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.PetCustomRange,
            (c, v) => c.Module<MaintenanceModule>().Settings.PetCustomRange = v, 240, Distance: true);
        Known["AutoFellowManagement"] = new(c => c.TryModule<FellowCommandModule>()?.Settings.EnableAutoFellow,
            (c, v) =>
            {
                var s = c.Module<FellowCommandModule>().Settings;
                s.EnableAutoFellow = s.AutoFellowList = v;
            });
    }
}
