using AcClient.Core.Automation.Buffs;

namespace AcClient.Core.Automation.VTank.Meta;

public static partial class MetaOptions
{
    private static void RegisterHelpers()
    {
        Known["RandomHelperBuffs"] = new(c => c.TryModule<RandomHelperModule>()?.Settings.RandomHelperBuffs,
            (c, v) => c.Module<RandomHelperModule>().Settings.RandomHelperBuffs = v);
        Numbers["RandomHelperIntervalSeconds"] = new(c => c.TryModule<RandomHelperModule>()?.Settings.RandomHelperIntervalSeconds,
            (c, v) => c.Module<RandomHelperModule>().Settings.RandomHelperIntervalSeconds = (int)v, 86400, Min: 1);
        Known["CastDispelSelf"] = new(c => c.TryModule<SelfDispelModule>()?.Settings.CastDispelSelf,
            (c, v) => c.Module<SelfDispelModule>().Settings.CastDispelSelf = v);
    }
}
