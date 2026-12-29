using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Tests.Automation.Buffs;
using AcClient.Core.Tests.Automation.Nav;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Social;

namespace AcClient.Core.Tests.Automation.VTank;

public class RemainingSettingsTests
{
    private const uint Me = FakeBotHost.Me, Ally = 0x50000002, Heart = 0x700, Wand = 0x701;

    [Fact]
    public void Options_reach_their_modules_persist_and_refuse_bad_values()
    {
        var engine = new BotEngine(new FakeBotHost());
        var ctx = engine.Context;
        Assert.Null(engine.Module<NavModule>().Settings.DoorLockpickMargin);
        Assert.Null(engine.Module<FletcherModule>().Settings.DifficultyMargin);
        Assert.False(engine.Module<FellowHealModule>().Settings.UseHealersHeart);
        Assert.True(MetaOptions.Set(ctx, "DoorIDRange", "0.0833333333333333"));
        Assert.True(MetaOptions.Set(ctx, "DoorLockpickDiffExcessThreshold", "-50"));
        Assert.True(MetaOptions.Set(ctx, "BuffWithUntrained-Item", "80"));
        Assert.True(MetaOptions.Set(ctx, "ArrowheadFletchDiffExcessThreshold", "10"));
        Assert.True(MetaOptions.Set(ctx, "UseHealersHeart", "True"));
        Assert.True(MetaOptions.Set(ctx, "JumpOutWandCasting", "True"));
        foreach (var (name, bad) in new[] { ("DoorIDRange", "-0.1"), ("DoorIDRange", "2"), ("DoorLockpickDiffExcessThreshold", "501"),
            ("BuffWithUntrained-Life", "1.5"), ("BuffWithUntrained-Creature", "-1"), ("ArrowheadFletchDiffExcessThreshold", "x"), ("UseHealersHeart", "maybe") })
            Assert.False(MetaOptions.Set(ctx, name, bad), name);
        engine.Load(BotProfile.FromJson(engine.Save().ToJson()));
        Assert.Equal(20, engine.Module<NavModule>().Settings.DoorIDRange, 3);
        Assert.Equal(-50, engine.Module<NavModule>().Settings.DoorLockpickMargin);
        Assert.Equal(80, engine.Module<RebuffModule>().Settings.UntrainedItemMaxLevel);
        Assert.Equal(10, engine.Module<FletcherModule>().Settings.DifficultyMargin);
        Assert.True(engine.Module<FellowHealModule>().Settings is { UseHealersHeart: true, JumpOutWandCasting: true });
    }

    // ------------------------------------------------------------------ untrained buffs

    [Fact]
    public void An_untrained_school_is_not_buffed_above_its_level()
    {
        var buffs = new RebuffModule();
        var kit = new BuffsTestKit(buffs);
        buffs.Settings.Buffs = ["Strength Self", "Armor Self"];
        var ctx = kit.Engine.Context;
        bool Due(string family) => buffs.StatusOf(ctx, family).Due;
        Assert.True(Due("Strength Self")); // default: untrained magic is used at any level
        buffs.Settings.UntrainedCreatureMaxLevel = 100; // the character's level
        Assert.True(Due("Strength Self"));
        buffs.Settings.UntrainedCreatureMaxLevel = 99;
        Assert.False(Due("Strength Self"));
        Assert.Contains("untrained", buffs.StatusOf(ctx, "Strength Self").Note);
        Assert.True(Due("Armor Self")); // another school
        kit.Host.Training[31] = SkillTraining.Trained;
        Assert.True(Due("Strength Self"));
    }

    // ------------------------------------------------------------------ doors

    private static NavSim Walking(out WorldObject door)
    {
        var sim = new NavSim { Speed = 0 };
        sim.Route(NavType.Normal, NavSim.At(0xA9, 0xB4, 30, 10));
        door = sim.Host.Add(new WorldObject(1)
        {
            Name = "Door", DescriptionFlags = ObjectDescriptionFlags.Door, Position = NavSim.At(0xA9, 0xB4, 11, 10),
        });
        sim.Nav.Settings.OpenDoors = true;
        sim.Engine.Start();
        return sim;
    }

    private static ItemAppraisal Lock(int difficulty) => new()
    {
        Guid = 1, Success = true, Bools = { [Interactions.PropertyLocked] = true }, Ints = { [NavModule.LockDifficulty] = difficulty },
    };

    private static IEnumerable<string> Acts(NavSim sim) => sim.Host.Sent.Where(s => s.StartsWith("Use") || s.StartsWith("Appraise"));

    private static void Locksmith(NavSim sim, int skill)
    {
        sim.Host.Training[NavModule.LockpickSkill] = SkillTraining.Trained;
        sim.Host.LootCharacter.Buffed[(int)NavModule.LockpickSkill] = skill;
        sim.Host.Add(new WorldObject(0xA) { Name = "Reliable Lockpick", ContainerId = Me });
    }

    [Fact]
    public void Locked_doors_are_left_alone_until_the_threshold_is_set()
    {
        var sim = Walking(out var door);
        Locksmith(sim, 400);
        door.IsLocked = true;
        sim.Host.Appraisals[1] = Lock(100);
        sim.Run(3);
        Assert.Empty(Acts(sim));
    }

    [Fact]
    public void A_locked_door_is_identified_picked_and_opened()
    {
        var sim = Walking(out var door);
        Locksmith(sim, 150);
        sim.Nav.Settings.DoorLockpickMargin = -50;
        door.IsLocked = true;
        sim.Run(0.5);
        Assert.Equal(["Appraise 1"], Acts(sim));
        Assert.False(sim.Host.FakeSteering.Running); // stands still meanwhile
        sim.Host.Appraisals[1] = Lock(200);
        sim.Run(2);
        Assert.Equal(["Appraise 1", "UseWith A 1"], Acts(sim));
        door.IsLocked = false; // the server's word outranks the old appraisal
        sim.Run(2.5);
        Assert.Equal("Use 1", Acts(sim).Last());
    }

    [Theory]
    [InlineData(149, true, true)]  // one point short of 200 - 50
    [InlineData(400, false, true)] // untrained
    [InlineData(400, true, false)] // no lockpick
    public void A_door_that_cant_be_picked_is_ignored(int skill, bool trained, bool pick)
    {
        var sim = Walking(out var door);
        Locksmith(sim, skill);
        if (!trained) sim.Host.Training.Clear();
        if (!pick) sim.Host.Remove(0xA);
        sim.Nav.Settings.DoorLockpickMargin = -50;
        door.IsLocked = true;
        sim.Host.Appraisals[1] = Lock(200);
        sim.Run(1);
        Assert.Empty(Acts(sim));
        Assert.True(sim.Host.FakeSteering.Running);
        Assert.Single(sim.Engine.LogLines, l => l.Text.StartsWith("Ignoring Door"));
    }

    [Fact]
    public void Lockpicks_spent_on_one_door_are_limited()
    {
        var sim = Walking(out var door);
        Locksmith(sim, 400);
        sim.Nav.Settings.DoorLockpickMargin = 0;
        door.IsLocked = true;
        sim.Host.Appraisals[1] = Lock(200);
        sim.Run(40);
        Assert.Equal(NavModule.MaxPicks, Acts(sim).Count());
    }

    [Fact]
    public void Doors_in_range_are_identified_once_and_a_lock_found_that_way_is_respected()
    {
        var sim = Walking(out _);
        sim.Host.Add(new WorldObject(2) { Name = "Door", DescriptionFlags = ObjectDescriptionFlags.Door, Position = NavSim.At(0xA9, 0xB4, 60, 10) });
        sim.Nav.Settings.DoorOpenRange = 0.5;
        sim.Nav.Settings.DoorIDRange = 20;
        sim.Run(2);
        Assert.Equal(["Appraise 1"], Acts(sim));
        sim.Host.Appraisals[1] = Lock(200);
        sim.Nav.Settings.DoorOpenRange = 2;
        sim.Run(1);
        Assert.Equal(["Appraise 1"], Acts(sim));
    }

    // ------------------------------------------------------------------ fletching

    [Theory]
    [InlineData(null, 50, true)]
    [InlineData(10, 64, false)]
    [InlineData(10, 65, true)]
    public void Arrowheads_too_difficult_are_not_fletched(int? margin, int skill, bool fletches)
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "gameinfodb.ugd"),
                "1\nCraftInteractions\n5\nUseItem1\nUseItem2\nResultItem\nReqSkill\nReqDiff\nn\nn\nn\nn\nn\n1\n" +
                "s\nArrowhead\ns\nArrowshaft\ns\nArrow\ni\n37\ni\n55");
            var host = new FakeBotHost();
            var fletcher = new FletcherModule();
            var engine = new BotEngine(host, [fletcher, new MetaModule()]);
            engine.Module<MetaModule>().Settings.Folder = temp.FullName;
            engine.Macro.CombatType = CombatType.Archer;
            fletcher.Settings.EnableFletching = true;
            fletcher.Settings.ArrowName = "Arrow";
            fletcher.Settings.ArrowHeadName = "Arrowhead";
            fletcher.Settings.DifficultyMargin = margin;
            host.LootCharacter.Buffed[37] = skill;
            host.Carry(new WorldObject(1) { Name = "Arrowhead" });
            host.Carry(new WorldObject(2) { Name = "Arrowshaft" });
            Assert.Equal(fletches, fletcher.WantsControl(engine.Context));
        }
        finally { temp.Delete(recursive: true); }
    }

    // ------------------------------------------------------------------ the Healer's Heart

    private static BuffsTestKit Healer(params BotModule[] modules)
    {
        var kit = new BuffsTestKit(modules);
        var s = kit.Engine.Module<FellowHealModule>().Settings;
        s.HealFellow = s.UseHealersHeart = true;
        kit.Host.CombatStance = CombatStances.Magic;
        kit.Host.Add(new WorldObject(Ally) { Name = "Ally", Type = ItemType.Creature, Position = kit.Host.Player!.Position });
        kit.Host.Fellowship = new Fellowship("Hunters", Me, true, true, false, false,
        [
            new Fellow(Me, "Tester", 100, new Vital(100, 100), new Vital(100, 100), new Vital(100, 100), true),
            new Fellow(Ally, "Ally", 100, new Vital(10, 100), new Vital(100, 100), new Vital(100, 100), true),
        ]);
        var heart = kit.Carry(Heart, "The Healer's Heart", ItemType.Caster);
        heart.Details.ValidLocations = EquipMask.Held;
        kit.Host.Appraisals[Heart] = new ItemAppraisal { Guid = Heart, Success = true, DataIds = { [Prop.Did.Spell] = BuffsTestKit.HealOther6 }, Ints = { [Prop.Int.ItemCurMana] = 500 } };
        return kit;
    }

    private static void Hold(WorldObject item)
    {
        item.ContainerId = 0;
        item.WielderId = Me;
        item.Details.CurrentWieldedLocation = EquipMask.Held;
    }

    [Fact]
    public void The_heart_is_equipped_and_used_without_becoming_the_default_wand()
    {
        var combat = new CombatModule();
        var kit = Healer(new FellowHealModule(), combat);
        var wand = kit.Carry(Wand, "Orb", ItemType.Caster);
        Hold(wand);
        kit.Engine.Macro.CombatType = CombatType.Caster;
        kit.Start();
        kit.Tick(2);
        Assert.Contains($"Wield {Heart:X} Held", kit.Host.Sent);
        Assert.Equal(Wand, combat.Settings.WandGuid);
        wand.WielderId = 0;
        wand.ContainerId = Me;
        wand.Details.CurrentWieldedLocation = EquipMask.None;
        Hold(kit.Host.Find(Heart)!);
        kit.Tick(8);
        Assert.Single(kit.Host.Sent, $"UseWith {Heart:X} {Ally:X}");
        Assert.Empty(kit.Casts());
    }

    [Fact]
    public void A_failed_empty_or_unwanted_heart_falls_back_to_the_spell()
    {
        var kit = Healer(new FellowHealModule());
        Hold(kit.Host.Find(Heart)!);
        kit.Start();
        kit.Tick(2);
        Assert.Equal($"UseWith {Heart:X} {Ally:X}", Assert.Single(kit.Host.Sent));
        kit.Host.RaiseUseDone(0x0402);
        kit.Tick(2);
        Assert.Equal([BuffsTestKit.HealOther6], kit.Casts());

        foreach (var spoil in new Action<BuffsTestKit>[]
        {
            k => k.Host.Appraisals[Heart].Ints[Prop.Int.ItemCurMana] = 0,
            k => k.Host.Appraisals[Heart].DataIds[Prop.Did.Spell] = BuffsTestKit.HealSelf6,
            k => k.Engine.Module<FellowHealModule>().Settings.UseHealersHeart = false,
        })
        {
            var next = Healer(new FellowHealModule());
            Hold(next.Host.Find(Heart)!);
            spoil(next);
            next.Start();
            next.Tick(2);
            Assert.Equal($"Cast {BuffsTestKit.HealOther6} on {Ally:X}", Assert.Single(next.Host.Sent));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Jumping_out_follows_the_heart_only_when_set(bool jumpOut)
    {
        var jump = new JumpModule();
        var kit = Healer(new FellowHealModule(), jump);
        Hold(kit.Host.Find(Heart)!);
        kit.Engine.Module<FellowHealModule>().Settings.JumpOutWandCasting = jumpOut;
        kit.Start();
        kit.Tick(1);
        Assert.Equal($"UseWith {Heart:X} {Ally:X}", Assert.Single(kit.Host.Sent));
        Assert.Equal(jumpOut, jump.Jumping);
        kit.Tick(4);
        Assert.Single(kit.Host.Sent, s => s.StartsWith("UseWith"));
        Assert.Empty(kit.Casts());
    }
}
