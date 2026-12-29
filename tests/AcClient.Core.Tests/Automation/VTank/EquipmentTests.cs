using AcClient.Core.Automation;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.VTank;

public class EquipmentTests
{
    private static WorldObject Item(uint id, string name, EquipMask slot)
    {
        var item = new WorldObject(id) { Name = name, Type = ItemType.Armor };
        item.Details.ValidLocations = slot;
        return item;
    }

    [Fact]
    public void Captures_exact_items_and_restores_after_a_profile_round_trip_without_starting_macro()
    {
        var host = new FakeBotHost();
        var engine = new BotEngine(host, [new EquipmentModule(), new MetaModule()]);
        host.Equip(Item(2, "Ring", EquipMask.FingerWearLeft | EquipMask.FingerWearRight), EquipMask.FingerWearRight);
        engine.Module<MetaModule>().Ub(engine.Context, "equip create Main Gear");
        var profile = BotProfile.FromJson(engine.Save().ToJson());

        var session = new FakeBotHost();
        var next = new BotEngine(session, [new EquipmentModule()], profile);
        var gear = next.Module<EquipmentModule>();
        var ring = session.Carry(Item(2, "Ring", EquipMask.FingerWearLeft | EquipMask.FingerWearRight));
        session.Carry(Item(3, "Ring", EquipMask.FingerWearLeft | EquipMask.FingerWearRight));
        session.Equip(Item(4, "Helmet", EquipMask.HeadWear), EquipMask.HeadWear);
        Assert.True(VTankChatCommands.TryRun(next.Context, "/ub equip load Main Gear", _ => { }));
        next.Tick(next.Now);
        Assert.Equal("Wield 2 FingerWearRight", Assert.Single(session.Sent));
        session.Equip(ring, EquipMask.FingerWearRight);
        next.Tick(next.Now.AddSeconds(1));
        Assert.False(gear.Pending);
        Assert.False(next.Running);
        Assert.Single(session.Sent);
    }

    [Fact]
    public void Missing_item_or_full_pack_blocks_removal_and_stopping_cancels_change()
    {
        var host = new FakeBotHost();
        var engine = new BotEngine(host, [new EquipmentModule()]);
        var gear = engine.Module<EquipmentModule>();
        gear.Settings.Sets.Add(new("Main", [new(2, "Cap", EquipMask.HeadWear)]));
        host.Equip(Item(3, "Helmet", EquipMask.HeadWear), EquipMask.HeadWear);
        Assert.Contains("Missing", gear.Command(engine.Context, "load Main"));
        host.Carry(Item(2, "Cap", EquipMask.HeadWear));
        host.LootCharacter.MainPackFreeSlots = 0;
        engine.Start();
        gear.Command(engine.Context, "load Main");
        engine.Tick(engine.Now);
        Assert.Empty(host.Sent);
        Assert.False(gear.Pending);
        host.LootCharacter.MainPackFreeSlots = 2;
        gear.Command(engine.Context, "load Main");
        engine.Tick(engine.Now.AddSeconds(1));
        Assert.Equal($"Move 3 to {FakeBotHost.Me:X}", Assert.Single(host.Sent));
        engine.Stop();
        engine.Tick(engine.Now.AddSeconds(1));
        Assert.False(gear.Pending);
        Assert.Single(host.Sent);
    }

    [Fact]
    public void Reads_character_utl_keep_rules_and_tests_without_wielding()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var host = new FakeBotHost();
            var engine = new BotEngine(host, [new EquipmentModule()]);
            var gear = engine.Module<EquipmentModule>();
            gear.Settings.Folder = temp.FullName;
            string dir = Directory.CreateDirectory(Path.Combine(temp.FullName, host.ExprWorldName, "Tester")).FullName;
            File.WriteAllText(Path.Combine(dir, "Main.utl"), "UTL\n1\n1\nHat\n\n0;1;1\n10\n^Cap$\n1\n");
            host.Carry(Item(2, "Cap", EquipMask.HeadWear));
            host.Carry(Item(3, "Helm", EquipMask.HeadWear));
            Assert.Contains("Main.utl", gear.Command(engine.Context, "list"));
            Assert.Contains("Cap", gear.Command(engine.Context, "test Main"));
            Assert.Empty(host.Sent);
            Assert.False(gear.Pending);
            Assert.Contains("path", gear.Command(engine.Context, "load ../Main"));
            gear.Command(engine.Context, "load Main.utl");
            engine.Tick(engine.Now);
            Assert.Equal("Wield 2 HeadWear", Assert.Single(host.Sent));
            engine.Tick(engine.Now.AddSeconds(1));
            engine.Tick(engine.Now.AddSeconds(1));
            engine.Tick(engine.Now.AddSeconds(1));
            Assert.False(gear.Pending);
            Assert.Equal(3, host.Sent.Count);
        }
        finally { temp.Delete(recursive: true); }
    }
}
