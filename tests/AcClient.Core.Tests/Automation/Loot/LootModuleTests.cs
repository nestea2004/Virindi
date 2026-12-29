using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.Loot;

public class LootModuleTests
{
    [Fact]
    public void Loot_all_respects_range_and_open_blacklist_expiry()
    {
        var rig = new Rig();
        rig.Loot.Settings.LootAllCorpses = true;
        rig.Loot.Settings.MinCorpseRange = 6;
        rig.Loot.Settings.BlacklistCorpseOpenAttemptCount = 1;
        rig.Loot.Settings.BlacklistCorpseOpenTimeoutSeconds = 5;
        rig.Loot.Settings.CorpseOpenTimeoutSeconds = 1;
        rig.AddCorpse(killer: "Stranger");
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(1.5);
        Assert.DoesNotContain($"Use {Corpse:X}", rig.Host.Sent);
        rig.Loot.Settings.MinCorpseRange = 0;
        rig.Run(4);
        Assert.Single(rig.Host.Sent, s => s == $"Use {Corpse:X}");
        rig.Run(4);
        Assert.Equal(2, rig.Host.Sent.Count(s => s == $"Use {Corpse:X}"));
    }

    private const uint Corpse = 0x80001000;
    private static readonly DateTime T0 = new(2026, 1, 1);

    private sealed class Rig
    {
        public readonly FakeBotHost Host = new();
        public readonly LootModule Loot = new();
        public readonly SalvageModule Salvage = new();
        public readonly BotEngine Engine;
        public DateTime Now = T0;

        public Rig(params BotModule[] extra)
        {
            Engine = new BotEngine(Host, new BotModule[] { Loot, Salvage }.Concat(extra));
            Loot.Settings.EnableLooting = true;
            Engine.Start();
        }

        public void Run(double seconds)
        {
            for (double t = 0; t < seconds; t += 0.1)
            {
                Now = Now.AddSeconds(0.1);
                Engine.Tick(Now);
            }
        }

        public WorldObject AddCorpse(uint guid = Corpse, float x = 14, string? killer = "Tester", string extra = "")
        {
            var corpse = Host.Add(new WorldObject(guid)
            {
                Name = "Corpse of Drudge Skulker", Type = ItemType.Container, DescriptionFlags = ObjectDescriptionFlags.Corpse,
                Position = new Position(0xA9B40011, new Vector3(x, 10, 0), Quaternion.Identity),
            });
            if (killer is not null)
            {
                var a = new ItemAppraisal { Guid = guid, Success = true };
                a.Strings[Prop.Str.LongDesc] = $"Killed by {killer}.{extra}";
                PendingCorpseAppraisal = a;
            }
            return corpse;
        }

        public ItemAppraisal? PendingCorpseAppraisal;

        /// <summary>Answers the corpse appraisal once it was asked for.</summary>
        public void AnswerCorpse()
        {
            Assert.Contains($"Appraise {PendingCorpseAppraisal!.Guid:X}", Host.Sent);
            Host.RaiseAppraisal(PendingCorpseAppraisal);
        }
    }

    [Fact]
    public void Rare_only_requires_a_confirmed_rare_before_opening()
    {
        var rig = new Rig();
        rig.Loot.Settings.LootOnlyRareCorpses = true;
        rig.AddCorpse();
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(1.5);
        Assert.DoesNotContain($"Use {Corpse:X}", rig.Host.Sent);
        rig.AddCorpse(Corpse + 1, extra: " Contains a rare.");
        rig.Run(0.5);
        rig.AnswerCorpse();
        rig.Run(1.5);
        Assert.Contains($"Use {Corpse + 1:X}", rig.Host.Sent);
    }

    [Fact]
    public void Opens_my_corpse_appraises_items_and_moves_the_wanted_ones_to_the_pack()
    {
        var rig = new Rig();
        rig.Loot.Settings.LootArmors = true;
        rig.Loot.Settings.Filters.Add(new LootFilter { Kind = LootFilterKind.Armor, ArmorMinAL = 200 });

        rig.AddCorpse();
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(1.5);
        Assert.Equal(MacroState.Loot, rig.Engine.State);
        Assert.Contains($"Use {Corpse:X}", rig.Host.Sent);

        var (good, goodA) = LootFilterTests.Item("Celdon Breastplate", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 250);
        var (junk, junkA) = LootFilterTests.Item("Leather Cap", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 40);
        rig.Host.AddToContainer(Corpse, good);
        rig.Host.AddToContainer(Corpse, junk);
        rig.Host.Open(Corpse);
        rig.Run(0.5);
        Assert.Contains($"Appraise {good.Guid:X}", rig.Host.Sent);
        Assert.Contains($"Appraise {junk.Guid:X}", rig.Host.Sent);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Move"));

        rig.Host.RaiseAppraisal(goodA);
        rig.Host.RaiseAppraisal(junkA);
        rig.Run(0.3);
        Assert.Contains($"Move {good.Guid:X} to {FakeBotHost.Me:X}", rig.Host.Sent);
        Assert.DoesNotContain($"Move {junk.Guid:X} to {FakeBotHost.Me:X}", rig.Host.Sent);

        rig.Host.PutInPack(good.Guid);
        rig.Run(0.5);
        Assert.Equal(1, rig.Loot.ItemsLooted);
        Assert.Equal(1, rig.Loot.CorpsesLooted);
        Assert.Contains($"Close {Corpse:X}", rig.Host.Sent);
        Assert.NotEqual(MacroState.Loot, rig.Engine.State);

        // Looted: not opened again.
        int uses = rig.Host.Sent.Count(s => s == $"Use {Corpse:X}");
        rig.Run(3);
        Assert.Equal(uses, rig.Host.Sent.Count(s => s == $"Use {Corpse:X}"));
    }

    [Fact]
    public void Leaves_corpses_someone_else_killed_and_corpses_out_of_range()
    {
        var rig = new Rig();
        rig.AddCorpse(killer: "Someone Else");
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.AddCorpse(Corpse + 1, x: 200, killer: null);
        rig.Run(3);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Use"));

        rig.Loot.Settings.LootFellowshipKills = true;
        rig.Run(2);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Use")); // not a fellow
        rig.Host.SocialFellowship = new AcClient.Core.World.Social.Fellowship("Fellows", FakeBotHost.Me, true, true, false, false,
            new[] { new AcClient.Core.World.Social.Fellow(0x50000002, "Someone Else", 100, default, default, default, ShareLoot: true) });
        rig.Run(2);
        Assert.Contains($"Use {Corpse:X}", rig.Host.Sent);
        Assert.DoesNotContain($"Use {Corpse + 1:X}", rig.Host.Sent);
    }

    [Fact]
    public void Stops_when_the_pack_is_full()
    {
        var rig = new Rig();
        rig.Loot.Settings.Pickup.Add(new LootNameEntry { Name = "Pyreal" });
        rig.Host.FreeSlots = 0;
        rig.AddCorpse();
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(3);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Use"));

        // Room again: it opens the corpse; the pack fills while looting: it stops.
        rig.Host.FreeSlots = 1;
        rig.Run(1.5);
        Assert.Contains($"Use {Corpse:X}", rig.Host.Sent);
        var coins = rig.Host.AddToContainer(Corpse, new WorldObject(0x80003000) { Name = "Pyreal", Type = ItemType.Money });
        rig.Host.AddToContainer(Corpse, new WorldObject(0x80003001) { Name = "Pyreal", Type = ItemType.Money });
        rig.Host.Open(Corpse);
        rig.Run(0.3);
        Assert.Contains($"Move {coins.Guid:X} to {FakeBotHost.Me:X}", rig.Host.Sent);
        rig.Host.PutInPack(coins.Guid);
        rig.Host.FreeSlots = 0;
        rig.Run(1);
        Assert.DoesNotContain(rig.Host.Sent, s => s == $"Move {0x80003001:X} to {FakeBotHost.Me:X}");
        Assert.NotEqual(MacroState.Loot, rig.Engine.State);
        Assert.Contains(rig.Engine.LogLines, l => l.Text.Contains("full"));
        Assert.NotEmpty(rig.Host.Notices);
    }

    [Fact]
    public void A_corpse_that_never_opens_is_left_for_a_while()
    {
        var rig = new Rig();
        rig.AddCorpse();
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(12);
        int uses = rig.Host.Sent.Count(s => s == $"Use {Corpse:X}");
        Assert.InRange(uses, 2, 4);
        Assert.Contains(rig.Engine.LogLines, l => l.Level == BotLogLevel.Warning);
        rig.Run(5);
        Assert.Equal(uses, rig.Host.Sent.Count(s => s == $"Use {Corpse:X}"));
    }

    [Fact]
    public void A_rare_corpse_is_looted_even_with_looting_off()
    {
        var rig = new Rig();
        rig.Loot.Settings.EnableLooting = false;
        rig.AddCorpse(extra: " This corpse generated a rare item!");
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(1.5);
        Assert.Contains($"Use {Corpse:X}", rig.Host.Sent);
        var (rare, rareA) = LootFilterTests.Item("Pearl of Spell Purging", ItemType.Gem, a => a.Ints[LootItem.RareIdProperty] = 7);
        rig.Host.AddToContainer(Corpse, rare);
        rig.Host.Open(Corpse);
        rig.Run(0.3);
        Assert.Contains($"Appraise {rare.Guid:X}", rig.Host.Sent);
        rig.Host.RaiseAppraisal(rareA);
        rig.Run(0.3);
        Assert.Contains($"Move {rare.Guid:X} to {FakeBotHost.Me:X}", rig.Host.Sent);
    }

    private sealed class FakeCombat : BotModule
    {
        public bool Wants;
        public override MacroState State => MacroState.Combat;
        public override int Priority => 40;
        public override bool WantsControl(BotContext ctx) => Wants;
        public override BotStatus Tick(BotContext ctx) => Wants ? BotStatus.Running : BotStatus.Done;
    }

    [Fact]
    public void Without_boosted_priority_loot_waits_for_the_fight()
    {
        var combat = new FakeCombat { Wants = true };
        var rig = new Rig(combat);
        rig.Loot.Settings.Pickup.Add(new LootNameEntry { Name = "Pyreal" });
        rig.AddCorpse();
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(2);
        Assert.Equal(MacroState.Combat, rig.Engine.State);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Use"));

        rig.Loot.Settings.BoostLootPriority = true;
        rig.Run(1.5);
        Assert.Equal(MacroState.Loot, rig.Engine.State);
        Assert.Contains($"Use {Corpse:X}", rig.Host.Sent);
    }

    [Fact]
    public void Salvages_looted_items_with_partial_bags_and_resets_the_count()
    {
        var rig = new Rig();
        var loot = rig.Loot.Settings;
        loot.LootSalvages = true;
        loot.Filters.Add(new LootFilter { Kind = LootFilterKind.Salvage, SalvageMaterial = 64, MinWork = 5 });
        rig.Salvage.Settings.EnableSalvage = true;
        rig.Salvage.Settings.SalvagerFrequency = 2;

        var ust = rig.Host.Carry(new WorldObject(0x80004000) { Name = "Ust", Type = ItemType.TinkeringTool });
        var bag = new WorldObject(0x80004001) { Name = "Salvaged Steel", Type = ItemType.TinkeringMaterial };
        bag.Details.MaterialType = 64; bag.Details.Workmanship = 7; bag.Details.Structure = 60;
        rig.Host.Carry(bag);
        var full = new WorldObject(0x80004002) { Name = "Salvaged Steel", Type = ItemType.TinkeringMaterial };
        full.Details.MaterialType = 64; full.Details.Workmanship = 7; full.Details.Structure = 100;
        rig.Host.Carry(full);

        var (mace, maceA) = LootFilterTests.Item("Steel Mace", ItemType.MeleeWeapon, work: 8, material: 64);
        var (axe, axeA) = LootFilterTests.Item("Steel Axe", ItemType.MeleeWeapon, work: 6, material: 64);
        rig.AddCorpse();
        rig.Run(0.3);
        rig.AnswerCorpse();
        rig.Run(1.5);
        rig.Host.AddToContainer(Corpse, mace);
        rig.Host.AddToContainer(Corpse, axe);
        rig.Host.Open(Corpse);
        rig.Run(0.3);
        rig.Host.RaiseAppraisal(maceA);
        rig.Host.RaiseAppraisal(axeA);
        for (int i = 0; i < 2; i++)
        {
            rig.Run(0.3);
            var move = rig.Host.Sent.Last(s => s.StartsWith("Move"));
            rig.Host.PutInPack(move.Contains(mace.Guid.ToString("X")) ? mace.Guid : axe.Guid);
        }
        rig.Run(0.5);
        Assert.Equal(2, rig.Loot.ItemsSinceSalvage);
        Assert.Equal(2, rig.Salvage.Pending.Count);

        rig.Run(11);
        var salvage = Assert.Single(rig.Host.Sent, s => s.StartsWith("Salvage"));
        Assert.Equal($"Salvage {ust.Guid:X} {bag.Guid:X},{mace.Guid:X},{axe.Guid:X}", salvage);
        Assert.Equal(MacroState.Salvage, rig.Engine.State);
        Assert.False(rig.Salvage.CanBeInterrupted);

        rig.Host.Destroy(mace.Guid);
        rig.Host.Destroy(axe.Guid);
        rig.Host.Destroy(bag.Guid);
        rig.Run(1);
        Assert.NotEqual(MacroState.Salvage, rig.Engine.State);
        Assert.Equal(0, rig.Loot.ItemsSinceSalvage);
        Assert.Contains(rig.Engine.LogLines, l => l.Text.Contains("Complete"));
    }

    [Fact]
    public void Batches_follow_lifetanks_bag_rules()
    {
        var rig = new Rig();
        rig.Loot.Settings.Filters.Add(new LootFilter { Kind = LootFilterKind.Salvage, SalvageMaterial = 61, MinWork = 1, SalvageCombine = false });
        WorldObject Bag(uint guid, int units, float work)
        {
            var b = new WorldObject(guid) { Name = "Salvaged Iron", Type = ItemType.TinkeringMaterial };
            b.Details.MaterialType = 61; b.Details.Workmanship = work; b.Details.Structure = (ushort)units;
            return rig.Host.Carry(b);
        }
        Bag(0x80005001, 50, 5);
        Bag(0x80005002, 40, 5);
        Bag(0x80005003, 30, 5);  // 50 + 40 + 30 > 106: left out
        Bag(0x80005004, 80, 9);  // other workmanship: not mixed without combining

        // A lone bag nothing fits with is not a batch.
        Assert.Empty(rig.Salvage.MakeSingleBatch(rig.Engine.Context, rig.Loot.Settings, 61, 9, 9));
        // Without combining, each workmanship is its own batch: the fullest work-5 bags that fit in one (50 + 40; 30 more is too much).
        Assert.Equal(new uint[] { 0x80005001, 0x80005002 }, rig.Salvage.MakeAllBatches(rig.Engine.Context).ToArray());
        // Combining up to 10 mixes them: 80 (work 9) is the fullest, and nothing else fits with it, so no batch.
        rig.Loot.Settings.Filters[0].SalvageCombine = true;
        Assert.Empty(rig.Salvage.MakeAllBatches(rig.Engine.Context));
        rig.Salvage.Settings.SalvageSortWork = 5;
        Assert.Equal(new uint[] { 0x80005001, 0x80005002 }, rig.Salvage.MakeAllBatches(rig.Engine.Context).ToArray());
    }

    [Fact]
    public void Commands_turn_looting_and_salvaging_on()
    {
        var rig = new Rig();
        var said = new List<string>();
        Assert.True(rig.Loot.TryCommand(rig.Engine.Context, "loot", new[] { "off" }, said.Add));
        Assert.False(rig.Loot.Settings.EnableLooting);
        Assert.True(rig.Salvage.TryCommand(rig.Engine.Context, "salvage", Array.Empty<string>(), said.Add));
        Assert.True(rig.Salvage.ForceSalvage);
        Assert.Contains(said, s => s.Contains("No Ust"));
        Assert.False(rig.Salvage.TryCommand(rig.Engine.Context, "rebuff", Array.Empty<string>(), said.Add));
    }

    [Fact]
    public void Rare_tracker_notices_discoveries_even_while_stopped()
    {
        var host = new FakeBotHost();
        var rares = new RareTrackerModule();
        var engine = new BotEngine(host, new BotModule[] { rares });
        host.Say(new ChatLine(ChatMessageType.System, "", "Tester has discovered the Pearl of Spell Purging!"));
        host.Say(new ChatLine(ChatMessageType.System, "", "Bob has discovered the Gelidite Mitre!"));
        host.Say(new ChatLine(ChatMessageType.Speech, "Bob", "hello"));
        Assert.Equal(2, rares.Settings.Found.Count);
        Assert.True(rares.Settings.Found[0].Mine);
        Assert.Equal("Pearl of Spell Purging", rares.Settings.Found[0].Item);
        Assert.Equal("Bob", rares.Settings.Found[1].Finder);
        Assert.Equal(1, rares.MineCount);
        rares.Settings.TrackOthers = false;
        host.Say(new ChatLine(ChatMessageType.System, "", "Alice has discovered the Smelting Pot!"));
        Assert.Equal(2, rares.Settings.Found.Count);
        Assert.False(engine.Running);
    }

    [Fact]
    public void Fletcher_makes_arrows_when_an_archer_runs_out_and_equips_them()
    {
        var host = new FakeBotHost();
        var fletcher = new FletcherModule();
        var engine = new BotEngine(host, new BotModule[] { fletcher }); // loads (default) settings
        fletcher.Settings.EnableFletching = true;
        fletcher.Settings.ArrowName = "Arrow";
        fletcher.Settings.ArrowHeadName = "Arrowhead";
        engine.Macro.CombatType = CombatType.Archer;
        var head = host.Carry(new WorldObject(0x80006001) { Name = "Arrowhead" });
        var shaft = host.Carry(new WorldObject(0x80006002) { Name = "Arrowshaft" });
        engine.Start();
        var now = T0;
        void Run(double s) { for (double t = 0; t < s; t += 0.1) engine.Tick(now = now.AddSeconds(0.1)); }

        Run(0.3);
        Assert.Equal(MacroState.Fletching, engine.State);
        Assert.Contains($"UseWith {head.Guid:X} {shaft.Guid:X}", host.Sent);
        Assert.Contains("CombatMode NonCombat", host.Sent);

        var arrows = new WorldObject(0x80006003) { Name = "Arrow" };
        arrows.Details.StackSize = 10;
        host.Carry(arrows);
        host.RaiseUseDone();
        Run(2);
        Assert.Contains($"Wield {arrows.Guid:X} MissileAmmo", host.Sent);
        Assert.Equal(10, fletcher.Fletched);
        Assert.NotEqual(MacroState.Fletching, engine.State);

        // Not an archer: no fletching.
        engine.Macro.CombatType = CombatType.Melee;
        host.Destroy(arrows.Guid);
        int sent = host.Sent.Count;
        Run(6);
        Assert.Equal(sent, host.Sent.Count);
    }

    [Fact]
    public void Supply_counter_counts_tapers_used_while_running()
    {
        var host = new FakeBotHost();
        var supplies = new SupplyCounterModule();
        var engine = new BotEngine(host, new BotModule[] { supplies });
        var tapers = new WorldObject(0x80007001) { Name = "Prismatic Taper" };
        tapers.Details.StackSize = 50;
        host.Carry(tapers);
        engine.Start();
        var now = T0;
        for (int i = 0; i < 15; i++) engine.Tick(now = now.AddSeconds(0.1));
        tapers.Details.StackSize = 47;
        for (int i = 0; i < 15; i++) engine.Tick(now = now.AddSeconds(0.1));
        Assert.Equal(3, supplies.TapersCount);
        Assert.True(supplies.TapersHour > 0);
    }
}
