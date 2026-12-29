namespace AcClient.Core.Automation.VTank.Meta;

public static partial class MetaOptions
{
    private static void RegisterCraft()
    {
        Known["AutoCraftItems"] = new(c => c.TryModule<CraftModule>()?.Settings.AutoCraftItems,
            (c, value) => c.Module<CraftModule>().Settings.AutoCraftItems = value);
        foreach (var name in CraftModule.Categories)
            Numbers["IdleCraftCount_" + name] = new(c => c.TryModule<CraftModule>()?.Settings.Counts.GetValueOrDefault(name),
                (c, value) => c.Module<CraftModule>().Settings.Counts[name] = (int)value, 1000);
    }
}
