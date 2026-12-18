using AcClient.Core.World.Inventory;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.World;
using AcClient.Core.World.Social;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class RebuffTests
{
    private static (BuffsTestKit Kit, RebuffModule Rebuff) Make(params string[] buffs)
    {
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        rebuff.Settings.Buffs = buffs.ToList();
        rebuff.Settings.RebuffOnStart = false;
        return (kit, rebuff);
    }

    /// <summary>Answers the cast in flight as the server would.</summary>
    private static void Succeed(BuffsTestKit kit)
    {
        kit.Host.RaiseUseDone(0);
        kit.Tick();
    }

    [Fact]
    public void Casts_a_missing_buff_at_the_highest_level_allowed()
    {
        var (kit, rebuff) = Make("Strength Self");
        rebuff.Settings.BuffsSpellsLevel = 7;
        kit.Start();
        kit.Tick();
        Assert.Equal(MacroState.Rebuff, kit.Engine.State);
        Assert.Equal($"Cast {Str7} on {FakeBotHost.Me:X}", kit.Host.Sent.Single());
    }

    [Fact]
    public void Leaves_a_buff_with_time_to_spare_and_renews_one_about_to_run_out()
    {
        var (kit, rebuff) = Make("Strength Self", "Armor Self");
        kit.Buff(Str8, 1800);
        kit.Buff(Armor6, 60);
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { Armor6 }, kit.Casts());
        var status = rebuff.Status(kit.Engine.Context);
        Assert.False(status.Single(s => s.Family == "Strength Self").Due);
        Assert.True(status.Single(s => s.Family == "Armor Self").Due);
    }

    [Fact]
    public void A_weaker_version_in_effect_is_upgraded()
    {
        var (kit, _) = Make("Strength Self");
        kit.Buff(Str1, 3600);
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { Str8 }, kit.Casts());
    }

    [Fact]
    public void A_stronger_buff_from_someone_else_counts()
    {
        var (kit, rebuff) = Make("Strength Self");
        rebuff.Settings.BuffsSpellsLevel = 6;
        kit.Buff(Str8, 3600);
        kit.Start();
        kit.Tick(3);
        Assert.Empty(kit.Host.Sent);
    }

    [Fact]
    public void Casts_the_list_in_order_masteries_first_one_at_a_time()
    {
        var (kit, _) = Make("Strength Self", "Armor Self", "Creature Enchantment Mastery Self");
        kit.Start();
        kit.Tick(3);
        Assert.Equal(new[] { CreatureMastery6 }, kit.Casts());
        kit.Buff(CreatureMastery6, 3600);
        Succeed(kit);
        kit.Buff(Str8, 3600);
        Succeed(kit);
        kit.Buff(Armor6, 3600);
        Succeed(kit);
        kit.Tick(3);
        Assert.Equal(new[] { CreatureMastery6, Str8, Armor6 }, kit.Casts());
        Assert.Equal(MacroState.Idle, kit.Engine.State);
    }

    [Fact]
    public void Rebuff_mode_stops_the_macro_once_everything_is_up()
    {
        var (kit, _) = Make("Strength Self");
        kit.Engine.Macro.Mode = MacroMode.Rebuff;
        kit.Start();
        kit.Tick();
        kit.Buff(Str8, 3600);
        Succeed(kit);
        kit.Tick(2);
        Assert.False(kit.Engine.Running);
    }

    [Fact]
    public void Survive_mode_does_not_buff()
    {
        var (kit, _) = Make("Strength Self");
        kit.Engine.Macro.Mode = MacroMode.Survive;
        kit.Start();
        kit.Tick(3);
        Assert.Empty(kit.Host.Sent);
    }

    [Fact]
    public void Item_buffs_are_timed_from_their_cast_and_renewed_on_expiry()
    {
        var (kit, rebuff) = Make("Blood Drinker Self");
        rebuff.Settings.RebuffInterval = 30;
        rebuff.Settings.RebuffOnStart = true; // item buffs cannot be seen: without it they are trusted for one interval
        kit.Start();
        kit.Tick();
        Assert.Equal($"Cast {Bd6}", kit.Host.Sent.Single()); // aimed at the weapon: untargeted
        Succeed(kit);
        kit.Tick(4);
        Assert.Single(kit.Casts());

        kit.Advance(TimeSpan.FromMinutes(20));
        kit.Tick(2);
        Assert.Single(kit.Casts());

        kit.Host.ServerSays("The spell Blood Drinker Self VI on Sword has expired.");
        kit.Tick(2);
        Assert.Equal(2, kit.Casts().Count);
    }

    [Fact]
    public void Missing_components_put_a_buff_aside()
    {
        var (kit, _) = Make("Strength Self", "Armor Self");
        kit.Start();
        kit.Tick();
        kit.Host.ServerSays("You don't have all the components for this spell.");
        kit.Host.RaiseUseDone(0x0400);
        kit.Tick(3);
        Assert.Equal(new[] { Str8, Armor6 }, kit.Casts());
    }

    [Fact]
    public void Rebuff_on_start_renews_buffs_that_would_run_out_soon()
    {
        var (kit, rebuff) = Make("Strength Self");
        rebuff.Settings.RebuffOnStart = true;
        kit.Buff(Str8, 600); // 10 minutes: not due normally, but under the 15 minutes of a start
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { Str8 }, kit.Casts());
        Succeed(kit);
        kit.Tick(3);
        Assert.Single(kit.Casts());
    }

    [Fact]
    public void Force_rebuff_casts_everything_once()
    {
        var (kit, rebuff) = Make("Strength Self", "Armor Self");
        kit.Buff(Str8, 3600);
        kit.Buff(Armor6, 3600);
        kit.Start();
        kit.Tick(2);
        Assert.Empty(kit.Host.Sent);
        rebuff.ForceRebuff();
        kit.Tick();
        Succeed(kit);
        Succeed(kit);
        kit.Tick(3);
        Assert.Equal(new[] { Str8, Armor6 }, kit.Casts());
    }

    [Fact]
    public void Cancel_force_stops_a_forced_rebuff()
    {
        var (kit, rebuff) = Make("Strength Self", "Armor Self");
        kit.Buff(Str8, 3600);
        kit.Buff(Armor6, 3600);
        kit.Start();
        kit.Tick(2);
        rebuff.ForceRebuff();
        kit.Tick(); // the first is being cast
        rebuff.CancelForce();
        Assert.False(rebuff.Forcing);
        Succeed(kit);
        kit.Tick(4);
        Assert.Equal(new[] { Str8 }, kit.Casts()); // the second, still up an hour, is left alone
    }

    [Fact]
    public void Continuous_buffing_casts_a_few_and_gives_the_turn_back()
    {
        var (kit, rebuff) = Make("Strength Self", "Armor Self");
        rebuff.Settings.ContinuousBuffing = true;
        rebuff.Settings.NumContinuousBuffs = 1;
        kit.Start();
        kit.Tick();
        Succeed(kit);
        kit.Tick(4);
        Assert.Single(kit.Casts());
        kit.Advance(TimeSpan.FromSeconds(rebuff.Settings.ContinuousPauseSeconds + 1));
        kit.Tick(2);
        Assert.Equal(2, kit.Casts().Count);
    }

    [Fact]
    public void Buddies_in_range_get_the_other_buffs_once_per_interval()
    {
        var buddy = new BuddyRebuffModule();
        var kit = new BuffsTestKit(buddy);
        buddy.Settings.EnableBuffBuddy = true;
        buddy.Settings.Buddies = ["Ally"];
        buddy.Settings.BuddyBuffs = ["Strength Other"];
        buddy.Settings.BuddySpellsLevel = 8;
        var me = kit.Host.Player!;
        kit.Host.Add(new WorldObject(0x50000002) { Name = "Ally", Type = ItemType.Creature, Position = me.Position });
        kit.Host.Add(new WorldObject(0x50000003) { Name = "Stranger", Type = ItemType.Creature, Position = me.Position });
        kit.Start();
        kit.Tick();
        Assert.Equal(MacroState.BuddyRebuff, kit.Engine.State);
        Assert.Equal($"Cast {StrOther6} on 50000002", kit.Host.Sent.Single());
        Succeed(kit);
        kit.Tick(4);
        Assert.Single(kit.Casts());

        kit.Advance(TimeSpan.FromMinutes(buddy.Settings.BuddyRebuffInterval + 1));
        kit.Tick(2);
        Assert.Equal(2, kit.Casts().Count);
    }

    [Fact]
    public void Heals_a_fellow_in_range_under_the_threshold()
    {
        var fellow = new FellowHealModule();
        var kit = new BuffsTestKit(fellow);
        fellow.Settings.HealFellow = true;
        fellow.Settings.FellowHealthThreshold = 30;
        var me = kit.Host.Player!;
        kit.Host.Add(new WorldObject(0x50000002) { Name = "Ally", Type = ItemType.Creature, Position = me.Position });
        kit.Host.Fellowship = new Fellowship("Hunters", FakeBotHost.Me, true, true, false, false,
        [
            new Fellow(FakeBotHost.Me, "Tester", 100, new Vital(10, 100), new Vital(100, 100), new Vital(100, 100), true),
            new Fellow(0x50000002, "Ally", 100, new Vital(25, 100), new Vital(100, 100), new Vital(100, 100), true),
        ]);
        kit.Start();
        kit.Tick();
        Assert.Equal(MacroState.FellowHeal, kit.Engine.State);
        Assert.Equal($"Cast {HealOther6} on 50000002", kit.Host.Sent.Single());
    }

    [Fact]
    public void A_low_on_mana_notice_uses_the_emptiest_charged_stone_on_the_character()
    {
        var mana = new ManaModule();
        var kit = new BuffsTestKit(mana);
        kit.Carry(0x600, "Mana Stone", ItemType.ManaStone);
        kit.Carry(0x601, "Mana Stone", ItemType.ManaStone);
        kit.Host.Appraisals[0x600] = Appraisal(0x600, 5000);
        kit.Host.Appraisals[0x601] = Appraisal(0x601, 900);
        kit.Start();
        kit.Tick(2);
        Assert.Empty(kit.Host.Sent);
        kit.Host.ServerSays("Your Robe is low on Mana.");
        kit.Tick();
        Assert.Equal($"UseWith 601 {FakeBotHost.Me:X}", kit.Host.Sent.Single());
        kit.Host.RaiseUseDone(0);
        kit.Tick(3);
        Assert.False(mana.NeedManaCharge);
        Assert.Equal(MacroState.Idle, kit.Engine.State);
    }

    private static WorldObject Robe(BuffsTestKit kit, uint guid)
    {
        var robe = kit.Host.Add(new WorldObject(guid) { Name = "Robe", Type = ItemType.Clothing, WielderId = FakeBotHost.Me });
        robe.Details.UiEffects = UiEffects.Magical;
        return robe;
    }

    private static AcClient.Core.World.Appraisal.ItemAppraisal Mana(uint guid, int now, int max)
    {
        var a = Appraisal(guid, now);
        a.Ints[AcClient.Core.World.Appraisal.Prop.Int.ItemMaxMana] = max;
        return a;
    }

    [Fact]
    public void A_worn_item_below_the_set_share_of_its_mana_is_refilled_before_the_game_warns()
    {
        var mana = new ManaModule();
        mana.Settings.RefillBelowPercent = 25;
        var kit = new BuffsTestKit(mana);
        Robe(kit, 0x700);
        kit.Host.Appraisals[0x700] = Mana(0x700, 200, 1000);
        kit.Carry(0x600, "Mana Stone", ItemType.ManaStone);
        kit.Host.Appraisals[0x600] = Appraisal(0x600, 5000);
        kit.Start();
        kit.Tick(2);
        Assert.Contains($"UseWith 600 {FakeBotHost.Me:X}", kit.Host.Sent);
    }

    [Fact]
    public void Worn_items_with_enough_mana_are_left_alone_and_unknown_ones_are_appraised()
    {
        var mana = new ManaModule();
        var kit = new BuffsTestKit(mana);
        Robe(kit, 0x700);
        kit.Host.Appraisals[0x700] = Mana(0x700, 800, 1000);
        Robe(kit, 0x701);
        kit.Carry(0x600, "Mana Stone", ItemType.ManaStone);
        kit.Host.Appraisals[0x600] = Appraisal(0x600, 5000);
        kit.Start();
        kit.Tick(2);
        Assert.DoesNotContain(kit.Host.Sent, s => s.StartsWith("UseWith"));
        Assert.Contains("Appraise 701", kit.Host.Sent);
    }

    [Fact]
    public void Aetheria_mana_stones_are_not_used_for_mana()
    {
        var mana = new ManaModule();
        var kit = new BuffsTestKit(mana);
        kit.Carry(0x602, "Aetheria Mana Stone", ItemType.ManaStone);
        kit.Host.Appraisals[0x602] = Appraisal(0x602, 5000);
        kit.Start();
        kit.Host.ServerSays("Your Robe is low on Mana.");
        kit.Tick(3);
        Assert.DoesNotContain(kit.Host.Sent, s => s.StartsWith("UseWith 602"));
    }

    [Fact]
    public void A_stone_the_server_refuses_is_not_tried_again_and_again()
    {
        var mana = new ManaModule();
        var kit = new BuffsTestKit(mana);
        kit.Carry(0x603, "Mana Stone", ItemType.ManaStone);
        kit.Host.Appraisals[0x603] = Appraisal(0x603, 5000);
        kit.Start();
        kit.Host.ServerSays("Your Robe is low on Mana.");
        kit.Tick();
        Assert.Single(kit.Host.Sent, s => s.StartsWith("UseWith 603"));
        kit.Host.RaiseUseDone(0x0437);
        kit.Tick(3);
        kit.Host.ServerSays("Your Robe is low on Mana.");
        kit.Tick(5);
        Assert.Single(kit.Host.Sent, s => s.StartsWith("UseWith 603"));
    }

    [Fact]
    public void Unknown_stones_are_appraised_first()
    {
        var mana = new ManaModule();
        var kit = new BuffsTestKit(mana);
        kit.Carry(0x600, "Mana Stone", ItemType.ManaStone);
        kit.Start();
        kit.Host.ServerSays("Your Robe is out of mana.");
        kit.Tick();
        Assert.Equal("Appraise 600", kit.Host.Sent.Single());
        kit.Host.Appraisals[0x600] = Appraisal(0x600, 2000);
        kit.Tick();
        Assert.Equal($"UseWith 600 {FakeBotHost.Me:X}", kit.Host.Sent.Last());
    }

    [Fact]
    public void The_rebuff_timer_counts_down_to_the_first_buff_due()
    {
        var (kit, rebuff) = Make("Strength Self", "Armor Self");
        rebuff.Settings.RebuffSecondsLeft = 180;
        kit.Buff(Str8, 3600);
        kit.Buff(Armor6, 1000);
        var next = rebuff.NextRebuffIn!.Value;
        Assert.InRange(next.TotalSeconds, 815, 820);
        kit.Buff(Armor6, 100);
        Assert.Equal(TimeSpan.Zero, rebuff.NextRebuffIn);
    }

    [Fact]
    public void Lt_rebuff_forces_a_rebuff()
    {
        var (kit, rebuff) = Make("Strength Self");
        kit.Buff(Str8, 3600);
        var lines = new List<string>();
        Assert.True(rebuff.TryCommand(kit.Engine.Context, "rebuff", [], lines.Add));
        Assert.True(rebuff.Forcing);
        Assert.False(rebuff.TryCommand(kit.Engine.Context, "salvage", [], lines.Add));
    }

    [Fact]
    public void A_fellow_asking_for_a_heal_gets_one_above_the_threshold()
    {
        var fellow = new FellowHealModule();
        var kit = new BuffsTestKit(fellow);
        var me = kit.Host.Player!;
        kit.Host.Add(new WorldObject(0x50000002) { Name = "Ally", Type = ItemType.Creature, Position = me.Position });
        kit.Host.Fellowship = new Fellowship("Hunters", FakeBotHost.Me, true, true, false, false,
            [new Fellow(0x50000002, "Ally", 100, new Vital(90, 100), new Vital(100, 100), new Vital(100, 100), true)]);
        kit.Start();
        kit.Tick(2);
        Assert.Empty(kit.Host.Sent);
        Assert.True(fellow.Accept(kit.Engine.Context, new AcClient.Core.Automation.Options.FellowRequest(AcClient.Core.Automation.Options.FellowRequestKind.Heal, "Ally", 0x50000002, kit.Now)));
        kit.Tick();
        Assert.Equal($"Cast {HealOther6} on 50000002", kit.Host.Sent.Single());
        kit.Host.RaiseUseDone(0);
        kit.Tick(4);
        Assert.Single(kit.Casts());
    }

    [Fact]
    public void A_fellow_asking_for_buffs_gets_the_buddy_buffs()
    {
        var buddy = new BuddyRebuffModule();
        var kit = new BuffsTestKit(buddy);
        buddy.Settings.BuddyBuffs = ["Strength Other"];
        var me = kit.Host.Player!;
        kit.Host.Add(new WorldObject(0x50000002) { Name = "Ally", Type = ItemType.Creature, Position = me.Position });
        kit.Start();
        kit.Tick(2);
        Assert.Empty(kit.Host.Sent);
        Assert.True(buddy.Accept(kit.Engine.Context, new AcClient.Core.Automation.Options.FellowRequest(AcClient.Core.Automation.Options.FellowRequestKind.Buffs, "Ally", 0x50000002, kit.Now)));
        kit.Tick();
        Assert.Equal($"Cast {StrOther6} on 50000002", kit.Host.Sent.Single());
    }

    private static AcClient.Core.World.Appraisal.ItemAppraisal Appraisal(uint guid, int mana)
    {
        var a = new AcClient.Core.World.Appraisal.ItemAppraisal { Guid = guid, Success = true };
        a.Ints[AcClient.Core.World.Appraisal.Prop.Int.ItemCurMana] = mana;
        return a;
    }
}
