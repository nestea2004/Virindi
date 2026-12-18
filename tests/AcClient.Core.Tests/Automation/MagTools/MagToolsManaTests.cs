using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Mana;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.MagTools;

public class MagToolsManaTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static ItemAppraisal Item(uint guid, int mana, int max, double rate, params uint[] spells)
    {
        var a = new ItemAppraisal { Guid = guid, Success = true };
        a.Ints[Prop.Int.ItemCurMana] = mana;
        a.Ints[Prop.Int.ItemMaxMana] = max;
        a.Floats[Prop.Float.ManaRate] = rate;
        a.Spells.AddRange(spells);
        return a;
    }

    [Fact]
    public void Mana_burns_a_point_every_whole_number_of_ticks()
    {
        // -0.0333 a second: 1 point per 30 s (six 5-second ticks).
        var now = ManaTrackerModule.Estimate(1, "Ring", EquipMask.FingerWearLeft, Item(1, 100, 500, -1 / 30.0, 2000), TimeSpan.Zero);
        Assert.Equal((ManaItemState.Active, 100, 30.0), (now.State, now.Mana, now.SecondsPerPoint));
        Assert.Equal(TimeSpan.FromSeconds(3000), now.TimeLeft);
        Assert.Equal(400, now.Missing);

        var later = ManaTrackerModule.Estimate(1, "Ring", EquipMask.FingerWearLeft, Item(1, 100, 500, -1 / 30.0, 2000), TimeSpan.FromMinutes(10));
        Assert.Equal(80, later.Mana);

        // -0.07 a second rounds to a point every 3 ticks (15 s), as the server burns it.
        Assert.Equal(15.0, ManaTrackerModule.Estimate(1, "Ring", 0, Item(1, 10, 10, -0.07, 2000), TimeSpan.Zero).SecondsPerPoint);
    }

    [Fact]
    public void Items_without_spells_or_out_of_mana()
    {
        Assert.Equal(ManaItemState.NotActivatable, ManaTrackerModule.Estimate(1, "Shirt", 0, Item(1, 0, 0, 0), TimeSpan.Zero).State);
        // Enchantments cast on the item don't make it an item with spells of its own.
        Assert.Equal(ManaItemState.NotActivatable, ManaTrackerModule.Estimate(1, "Shirt", 0, Item(1, 50, 50, -0.01, ItemAppraisal.ActiveEnchantment | 1610), TimeSpan.Zero).State);
        Assert.Equal(ManaItemState.Empty, ManaTrackerModule.Estimate(1, "Ring", 0, Item(1, 2, 500, -1 / 30.0, 2000), TimeSpan.FromMinutes(5)).State);
        Assert.Equal(ManaItemState.Unknown, ManaTrackerModule.Estimate(1, "Ring", 0, null, TimeSpan.Zero).State);
    }

    [Fact]
    public void Worn_items_are_appraised_tracked_and_warned_about()
    {
        var host = new FakeBotHost();
        var ring = new WorldObject(0x7001) { Name = "Ring of Hope" };
        var shirt = new WorldObject(0x7002) { Name = "Shirt" };
        host.MagWorn.Add((EquipMask.FingerWearLeft, ring));
        host.MagWorn.Add((EquipMask.ChestWear, shirt));
        var mana = new ManaTrackerModule();
        mana.Settings.WarnMinutes = 5;
        var engine = new BotEngine(host, [mana]);

        mana.Update(engine.Context);
        Assert.Contains("Appraise 7001", host.Sent);
        Assert.Equal(ManaItemState.Unknown, mana.Items.Single(i => i.Guid == 0x7001).State);

        host.MagAppraise(Item(0x7001, 8, 500, -1 / 30.0, 2000)); // 4 minutes left
        host.MagAppraise(Item(0x7002, 0, 0, 0));
        mana.Update(engine.Context);
        var tracked = Assert.Single(mana.Items);
        Assert.Equal("Ring of Hope", tracked.Name);
        Assert.Equal(TimeSpan.FromMinutes(4), mana.TimeLeft);
        Assert.Equal(492, mana.TotalMissing);
        Assert.Single(host.Notices, n => n.Contains("Ring of Hope") && n.Contains("4:00"));

        mana.Update(engine.Context);
        Assert.Single(host.Notices); // warned once, not every second
    }

    [Fact]
    public void Time_left_reads_like_a_clock()
    {
        Assert.Equal("1:23:45", ManaTrackerModule.Format(new TimeSpan(1, 23, 45)));
        Assert.Equal("4:05", ManaTrackerModule.Format(TimeSpan.FromSeconds(245)));
        Assert.Equal("—", ManaTrackerModule.Format(null));
    }
}
