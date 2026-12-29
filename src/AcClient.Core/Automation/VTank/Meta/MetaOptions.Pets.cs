namespace AcClient.Core.Automation.VTank.Meta;

public static partial class MetaOptions
{
    private static void RegisterPets()
    {
        Numbers["PetRefillCount-Idle"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.PetRefillIdle,
            (c, n) => c.Module<MaintenanceModule>().Settings.PetRefillIdle = (int)n, 50, Min: -1);
        Numbers["PetRefillCount-Normal"] = new(c => c.TryModule<MaintenanceModule>()?.Settings.PetRefillNormal,
            (c, n) => c.Module<MaintenanceModule>().Settings.PetRefillNormal = (int)n, 50, Min: -1);
    }
}
