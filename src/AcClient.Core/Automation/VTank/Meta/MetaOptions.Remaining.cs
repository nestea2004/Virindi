using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;

namespace AcClient.Core.Automation.VTank.Meta;

public static partial class MetaOptions
{
    private static void RegisterRemaining()
    {
        // Until these are set, LifeTank's own behaviour stands: every known buff is cast, any arrowhead is tried
        // and locked doors are left alone.
        Numbers["BuffWithUntrained-Creature"] = new(c => c.TryModule<RebuffModule>()?.Settings.UntrainedCreatureMaxLevel,
            (c, v) => c.Module<RebuffModule>().Settings.UntrainedCreatureMaxLevel = (int)v, RebuffSettings.AnyLevel);
        Numbers["BuffWithUntrained-Item"] = new(c => c.TryModule<RebuffModule>()?.Settings.UntrainedItemMaxLevel,
            (c, v) => c.Module<RebuffModule>().Settings.UntrainedItemMaxLevel = (int)v, RebuffSettings.AnyLevel);
        Numbers["BuffWithUntrained-Life"] = new(c => c.TryModule<RebuffModule>()?.Settings.UntrainedLifeMaxLevel,
            (c, v) => c.Module<RebuffModule>().Settings.UntrainedLifeMaxLevel = (int)v, RebuffSettings.AnyLevel);
        Numbers["ArrowheadFletchDiffExcessThreshold"] = new(c => c.TryModule<FletcherModule>()?.Settings is { } s ? s.DifficultyMargin ?? 0 : null,
            (c, v) => c.Module<FletcherModule>().Settings.DifficultyMargin = (int)v, 500, Min: -500);
        Numbers["DoorIDRange"] = new(c => c.TryModule<NavModule>()?.Settings.DoorIDRange,
            (c, v) => c.Module<NavModule>().Settings.DoorIDRange = v, 240, Distance: true, AllowZero: true);
        Numbers["DoorLockpickDiffExcessThreshold"] = new(c => c.TryModule<NavModule>()?.Settings is { } s ? s.DoorLockpickMargin ?? 0 : null,
            (c, v) => c.Module<NavModule>().Settings.DoorLockpickMargin = (int)v, 500, Min: -500);
        Known["UseHealersHeart"] = new(c => c.TryModule<FellowHealModule>()?.Settings.UseHealersHeart,
            (c, v) => c.Module<FellowHealModule>().Settings.UseHealersHeart = v);
        Known["JumpOutWandCasting"] = new(c => c.TryModule<FellowHealModule>()?.Settings.JumpOutWandCasting,
            (c, v) => c.Module<FellowHealModule>().Settings.JumpOutWandCasting = v);
    }
}
