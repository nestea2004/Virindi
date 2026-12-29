using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using Xunit;

namespace AcClient.Core.Tests.Automation.VTank;

public class CraftTests
{
    [Fact]
    public void Idle_crafting_requires_both_settings_and_non_rare_appraised_ingredients_and_waits_for_output()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "gameinfodb.ugd"),
                "2\nAmmunitionOptions\n0\n0\nCraftInteractions\n5\nUseItem1\nUseItem2\nResultItem\nReqSkill\nReqDiff\n" +
                "n\nn\nn\nn\nn\n1\ns\nSoft Bandages\ns\nCombined Hyssop and Mandrake\ns\nPlentiful Healing Kit\ni\n21\ni\n0");
            Exercise(temp.FullName);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void Reads_installed_recipe_database_when_available()
    {
        const string path = @"C:\Turbine\Plugins\VirindiTank";
        if (File.Exists(Path.Combine(path, "gameinfodb.ugd"))) Exercise(path);
    }

    private static void Exercise(string path)
    {
        var host = new FakeBotHost();
        var gear = new CraftModule();
        var engine = new BotEngine(host, [gear, new HealingModule(), new MetaModule()]);
        var ctx = engine.Context;
        ctx.Module<MetaModule>().Settings.Folder = path;
        ctx.Module<HealingModule>().Settings.HealItems = ["Plentiful Healing Kit"];
        host.Carry(new WorldObject(2) { Name = "Soft Bandages" });
        host.Carry(new WorldObject(3) { Name = "Combined Hyssop and Mandrake" });
        Assert.False(gear.Enabled);
        Assert.True(MetaOptions.Set(ctx, "AutoCraftItems", "true"));
        Assert.False(gear.WantsControl(ctx));
        Assert.True(MetaOptions.Set(ctx, "IdleCraftCount_HealthKits", "1"));
        Assert.True(gear.WantsControl(ctx));
        gear.Tick(ctx);
        Assert.Equal("Appraise 2", Assert.Single(host.Sent));
        host.RaiseAppraisal(new ItemAppraisal { Guid = 2, Success = true, Ints = { [LootItem.RareIdProperty] = 10 } });
        host.RaiseAppraisal(new ItemAppraisal { Guid = 3, Success = true });
        gear.Tick(ctx);
        Assert.Single(host.Sent);
        host.RaiseAppraisal(new ItemAppraisal { Guid = 2, Success = true });
        gear.Tick(ctx);
        Assert.Equal("UseWith 2 3", host.Sent.Last());
        engine.Tick(engine.Now.AddSeconds(35));
        gear.Tick(ctx);
        Assert.False(gear.WantsControl(ctx));
        Assert.Equal(2, host.Sent.Count);
    }
}
