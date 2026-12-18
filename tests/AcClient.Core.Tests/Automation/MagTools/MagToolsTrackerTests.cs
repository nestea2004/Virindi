using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Corpses;
using AcClient.Core.Automation.MagTools.Inventory;
using AcClient.Core.Automation.MagTools.ItemInfo;
using AcClient.Core.Automation.MagTools.Players;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.MagTools;

public sealed class MagToolsRig : IDisposable
{
    public static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    public readonly FakeBotHost Host = new();
    public readonly BotEngine Engine;
    public DateTime Now = T0;
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "virindi-magtools-" + Guid.NewGuid().ToString("N"));

    public MagToolsRig(params BotModule[] modules)
    {
        Host.MagToolsDataFolder = Folder;
        Engine = new BotEngine(Host, modules);
    }

    public void Run(double seconds)
    {
        for (double t = 0; t < seconds; t += 0.5)
        {
            Now = Now.AddSeconds(0.5);
            Engine.Tick(Now);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static Position At(float x, float y, uint cell = 0xA9B40011) => new(cell, new Vector3(x, y, 0), Quaternion.Identity);
}

public class ValueHistoryTests
{
    private static readonly DateTime T0 = MagToolsRig.T0;

    [Fact]
    public void Rates_are_the_change_over_the_window_scaled_to_an_hour()
    {
        var h = new ValueHistory();
        h.Record(T0, 100);
        h.Record(T0.AddMinutes(10), 90);
        h.Record(T0.AddMinutes(30), 70);

        // Over the last hour (since the first record, 30 minutes): -30 in half an hour.
        Assert.Equal(-60, h.PerHour(T0.AddMinutes(30), TimeSpan.FromHours(1))!.Value, 3);
        // Over the last 5 minutes: the value fell 20 between minute 10 and 30; at minute 25 it was still 90.
        Assert.Equal(-240, h.PerHour(T0.AddMinutes(30), TimeSpan.FromMinutes(5))!.Value, 3);
        Assert.Equal(90, h.ValueAt(T0.AddMinutes(25)));
    }

    [Fact]
    public void Time_left_comes_from_the_rate_of_use()
    {
        var h = new ValueHistory();
        h.Record(T0, 120);
        h.Record(T0.AddMinutes(60), 60);
        Assert.Equal(TimeSpan.FromHours(1), h.TimeLeft(T0.AddMinutes(60), TimeSpan.FromHours(1)));
        h.Record(T0.AddMinutes(61), 200); // restocked: rising, no estimate
        Assert.Null(h.TimeLeft(T0.AddMinutes(61), TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void Too_short_a_time_gives_no_rate()
    {
        var h = new ValueHistory();
        h.Record(T0, 10);
        h.Record(T0.AddSeconds(5), 5);
        Assert.Null(h.PerHour(T0.AddSeconds(5), TimeSpan.FromMinutes(5)));
    }
}

public class InventoryTrackerTests
{
    private static WorldObject Item(uint guid, string name, ItemType type, int stack = 1, int value = 0) =>
        new(guid) { Name = name, Type = type, Details = { StackSize = stack, Value = value } };

    [Fact]
    public void Counts_what_mag_tools_counts_and_groups_notes_and_salvage()
    {
        var tracker = new InventoryTrackerModule();
        var items = new[]
        {
            Item(1, "Prismatic Taper", ItemType.SpellComponents, 300, 300 * 20),
            Item(2, "Prismatic Taper", ItemType.SpellComponents, 50, 50 * 20),
            Item(3, "Hyssop", ItemType.SpellComponents, 10, 50),          // not a taper or scarab
            Item(4, "Trade Note (250,000)", ItemType.PromissoryNote, 2, 500_000),
            Item(5, "Trade Note (100,000)", ItemType.PromissoryNote, 1, 100_000),
            Item(6, "Salvaged Gold", ItemType.TinkeringMaterial, 1, 4000),
            Item(7, "Salvaged Iron", ItemType.TinkeringMaterial, 1, 1000),
            Item(8, "Major Mana Stone", ItemType.ManaStone, 3),
            Item(9, "Healing Elixir", ItemType.Food, 7),
            new(10) { Name = "Deadly Arrow", Type = ItemType.MissileWeapon, Details = { StackSize = 250, ValidLocations = EquipMask.MissileAmmo } },
            Item(11, "Pyreals", ItemType.Money, 5000, 5000),
            Item(12, "Copper Pea", ItemType.SpellComponents, 4, 4 * 75),
        };
        tracker.Scan(MagToolsRig.T0, items);
        var counts = tracker.Supplies.ToDictionary(s => s.Name, s => s.Count);

        Assert.Equal(350, counts["Prismatic Taper"]);
        Assert.False(counts.ContainsKey("Hyssop"));
        Assert.Equal(3, counts["Trade Note"]);
        Assert.Equal(2, counts["Salvage"]);
        Assert.Equal(3, counts["Major Mana Stone"]);
        Assert.Equal(7, counts["Healing Elixir"]);
        Assert.Equal(250, counts["Deadly Arrow"]);
        Assert.Equal(SupplyKind.Component, tracker.Supplies[0].Kind);

        var values = tracker.Values.ToDictionary(v => v.Name, v => v.Value);
        Assert.Equal(300, values["Peas"]);
        Assert.Equal(7000 + 50, values["Comps"]);
        Assert.Equal(5000, values["Salvage"]);
        Assert.Equal(300 + 7050 + 5000 + 600_000 + 5000, values["Net Profit"]);
    }

    [Fact]
    public void Use_per_hour_and_time_left_follow_the_counts()
    {
        var tracker = new InventoryTrackerModule();
        var t0 = MagToolsRig.T0;
        tracker.Scan(t0, [Item(1, "Prismatic Taper", ItemType.SpellComponents, 300)]);
        tracker.Scan(t0.AddMinutes(30), [Item(1, "Prismatic Taper", ItemType.SpellComponents, 200)]);
        var taper = tracker.Supplies.Single();

        Assert.Equal(200, taper.UsePerHour(t0.AddMinutes(30), InventoryTrackerModule.Long)!.Value, 3);
        Assert.Equal(TimeSpan.FromHours(1), taper.TimeLeft(t0.AddMinutes(30), InventoryTrackerModule.Long));

        // Used up: the row stays, at zero.
        tracker.Scan(t0.AddMinutes(40), []);
        Assert.Equal(0, tracker.Supplies.Single().Count);
    }

    [Fact]
    public void Profit_is_shown_in_mmds()
    {
        Assert.Equal("2.0", InventoryTrackerModule.Mmd(500_000));
    }

    [Fact]
    public void Tracks_the_pack_while_running_and_logs_it()
    {
        var tracker = new InventoryTrackerModule();
        using var rig = new MagToolsRig(tracker);
        rig.Host.Carry(Item(0x700, "Prismatic Taper", ItemType.SpellComponents, 120));
        rig.Run(2);
        Assert.Equal(120, tracker.Supplies.Single().Count);
        var log = InventoryExporter.Logged(rig.Host).Single();
        Assert.Equal("Tester", log.Character);
        Assert.Contains(log.Items, i => i.Name == "Prismatic Taper" && i.Count == 120);
    }

    [Fact]
    public void Export_writes_a_csv_with_quoted_fields()
    {
        string csv = InventoryExporter.Csv([new InventoryRow("Sword, Fine", 0x7001, 1, 500, 200, "MeleeWeapon", "Main pack", "Sword \"x\"")]);
        Assert.StartsWith("Name,Id,Count", csv);
        Assert.Contains("\"Sword, Fine\",0x00007001,1,500,200,MeleeWeapon,Main pack,\"Sword \"\"x\"\"\"", csv);
    }
}

public class CorpseTrackerTests
{
    private static WorldObject Corpse(uint guid, string name, Position at) => new(guid)
    {
        Name = name, Type = ItemType.Container, DescriptionFlags = ObjectDescriptionFlags.Corpse, Position = at,
    };

    [Fact]
    public void Your_own_corpse_is_tracked_with_where_it_lies()
    {
        var corpses = new CorpseTrackerModule();
        using var rig = new MagToolsRig(corpses);
        rig.Run(0.5);
        rig.Host.Add(Corpse(0x8000_0100, "Corpse of Tester", MagToolsRig.At(60, 70)));
        rig.Host.Add(Corpse(0x8000_0101, "Corpse of Drudge Skulker", MagToolsRig.At(12, 10)));

        var c = Assert.Single(corpses.Corpses);
        Assert.True(c.Mine);
        Assert.Equal("A9B4", c.Landblock);
        Assert.Contains("N", c.Coords);
        Assert.Contains(rig.Host.Notices, n => n.Contains("Corpse of Tester"));
    }

    [Fact]
    public void Every_corpse_when_asked_and_opened_ones_are_marked()
    {
        var corpses = new CorpseTrackerModule();
        using var rig = new MagToolsRig(corpses);
        corpses.Settings.TrackAllCorpses = true; // after the engine loaded its (empty) profile
        rig.Run(0.5);
        rig.Host.Add(Corpse(0x8000_0101, "Corpse of Drudge Skulker", MagToolsRig.At(12, 10)));
        rig.Host.Open(0x8000_0101);
        rig.Run(1);
        Assert.True(Assert.Single(corpses.Corpses).Opened);
    }

    [Fact]
    public void A_corpse_you_killed_is_tracked_once_identified()
    {
        var corpses = new CorpseTrackerModule();
        using var rig = new MagToolsRig(corpses);
        rig.Run(0.5);
        rig.Host.Add(Corpse(0x8000_0102, "Corpse of Drudge Skulker", MagToolsRig.At(12, 10)));
        Assert.Empty(corpses.Corpses);
        var a = new ItemAppraisal { Guid = 0x8000_0102, Success = true };
        a.Strings[Prop.Str.LongDesc] = "Killed by Tester.";
        rig.Host.RaiseAppraisal(a);
        Assert.False(Assert.Single(corpses.Corpses).Mine);
    }

    [Fact]
    public void Gone_close_by_is_dropped_but_gone_far_away_is_kept()
    {
        var corpses = new CorpseTrackerModule();
        using var rig = new MagToolsRig(corpses);
        corpses.Settings.TrackAllCorpses = true; // after the engine loaded its (empty) profile
        rig.Run(0.5);
        rig.Host.Add(Corpse(1, "Corpse of Near", MagToolsRig.At(14, 10)));
        rig.Host.Add(Corpse(2, "Corpse of Far", MagToolsRig.At(150, 150)));
        rig.Host.Remove(1);
        rig.Host.Remove(2);
        Assert.Equal("Corpse of Far", Assert.Single(corpses.Corpses).Name);
    }

    [Fact]
    public void Corpses_are_kept_per_character_and_age_out()
    {
        string folder;
        {
            var corpses = new CorpseTrackerModule();
            var rig = new MagToolsRig(corpses);
            folder = rig.Folder;
            rig.Run(0.5);
            rig.Host.Add(Corpse(0x8000_0100, "Corpse of Tester", MagToolsRig.At(60, 70)));
            rig.Run(6); // saved after a few seconds
        }
        var again = new CorpseTrackerModule();
        using var rig2 = new MagToolsRig(again);
        rig2.Host.MagToolsDataFolder = folder;
        rig2.Run(1);
        Assert.Single(again.Corpses);
        rig2.Now = rig2.Now.AddDays(8);
        rig2.Run(1);
        Assert.Empty(again.Corpses);
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }
}

public class PlayerTrackerTests
{
    [Fact]
    public void Players_seen_are_remembered_with_their_last_place()
    {
        var players = new PlayerTrackerModule();
        using var rig = new MagToolsRig(players);
        rig.Run(0.5);
        var other = rig.Host.Add(new WorldObject(0x5000_0002) { Name = "Some Player", Type = ItemType.Creature, Position = MagToolsRig.At(20, 20) });
        rig.Run(1);
        rig.Host.Move(other, MagToolsRig.At(100, 100, 0xA9B5000A));

        var p = Assert.Single(players.Players);
        Assert.Equal("Some Player", p.Name);
        Assert.Equal("A9B5", p.Landblock);
        Assert.True(p.LastSeen > p.FirstSeen);
    }

    [Fact]
    public void You_and_creatures_are_not_players_to_track()
    {
        var players = new PlayerTrackerModule();
        using var rig = new MagToolsRig(players);
        rig.Host.Add(new WorldObject(0x8000_0005) { Name = "Drudge", Type = ItemType.Creature, Position = MagToolsRig.At(20, 20) });
        rig.Host.Move(rig.Host.Player!, MagToolsRig.At(30, 30));
        Assert.Empty(players.Players);
    }

    [Fact]
    public void Kept_per_server()
    {
        var players = new PlayerTrackerModule();
        using var rig = new MagToolsRig(players);
        rig.Run(0.5);
        rig.Host.Add(new WorldObject(0x5000_0002) { Name = "Some Player", Type = ItemType.Creature, Position = MagToolsRig.At(20, 20) });
        rig.Run(1);
        Assert.True(File.Exists(Path.Combine(rig.Folder, "players", "Test Server.json")));

        var other = new PlayerTrackerModule();
        var rig2 = new MagToolsRig(other);
        rig2.Host.MagToolsDataFolder = rig.Folder;
        rig2.Run(0.5);
        Assert.Single(other.Players);
        rig2.Host.MagToolsServer = "Another";
        rig2.Run(0.5);
        Assert.Single(other.Players); // seen this session still counts here; nothing loaded from the other server
    }
}

public class ItemInfoTests
{
    private static ItemAppraisal Bow()
    {
        var a = new ItemAppraisal { Guid = 0x7000_0001, Success = true };
        a.Ints[Prop.Int.ItemType] = (int)ItemType.MissileWeapon;
        a.Ints[Prop.Int.MaterialType] = 61; // a wood
        a.Ints[Prop.Int.WeaponType] = 8;
        a.Ints[Prop.Int.EquipmentSetId] = 13;
        a.Ints[Prop.Int.ImbuedEffect] = 0x1;
        a.Ints[Prop.Int.NumTimesTinkered] = 3;
        a.Ints[Prop.Int.ElementalDamageBonus] = 22;
        a.Ints[Prop.Int.WieldRequirements] = 2;
        a.Ints[Prop.Int.WieldSkillType] = 47;
        a.Ints[Prop.Int.WieldDifficulty] = 370;
        a.Ints[Prop.Int.ItemDifficulty] = 285;
        a.Ints[Prop.Int.ItemWorkmanship] = 8;
        a.Ints[Prop.Int.Value] = 12000;
        a.Ints[Prop.Int.EncumbranceVal] = 450;
        a.Ints[Prop.Int.CritDamageRating] = 2;
        a.Floats[Prop.Float.WeaponDefense] = 1.22;
        a.Spells.AddRange([4000, 3000, 2000]);
        return a.WithProfiles(weapon: new WeaponProfile(0, 30, 47, 0, 0, 2.75, 0, 0, 1));
    }

    private static readonly Dictionary<uint, string> Spells = new()
    {
        [4000] = "Legendary Coordination", [3000] = "Strength Self VI", [2000] = "Incantation of Defender",
    };

    [Fact]
    public void The_line_reads_like_mag_tools()
    {
        var item = new WorldObject(0x7000_0001) { Name = "Elysa's Bow", Type = ItemType.MissileWeapon };
        string line = ItemInfoText.Line(item, Bow(), Spells.GetValueOrDefault);

        Assert.StartsWith(AppraisalText.MaterialName(61) + " Elysa's Bow (Bow), " + AppraisalSheet.SetName(13) + ", CS, Tinks 3, +22, +175%, 22%md", line);
        Assert.Contains("Legendary Coordination", line);
        Assert.DoesNotContain("Strength Self VI", line);      // weak buffs on loot are left out
        Assert.DoesNotContain("Incantation of Defender", line);
        Assert.Contains("Missile Weapons 370, Diff 285, Craft 8, Value 12,000, BU 450, [CD 2]", line);
    }

    [Fact]
    public void Without_a_material_every_spell_shows()
    {
        var a = Bow();
        a.Ints.Remove(Prop.Int.MaterialType);
        var item = new WorldObject(0x7000_0001) { Name = "Quest Bow", Type = ItemType.MissileWeapon };
        Assert.Contains("Strength Self VI", ItemInfoText.Line(item, a, Spells.GetValueOrDefault));
    }

    [Fact]
    public void Armour_shows_its_level_and_salvage_its_workmanship()
    {
        var a = new ItemAppraisal { Guid = 1, Success = true };
        a.Ints[Prop.Int.ItemType] = (int)ItemType.Armor;
        a.Ints[Prop.Int.ArmorLevel] = 200;
        Assert.Equal("Breastplate, AL 200", ItemInfoText.Line(new WorldObject(1) { Name = "Breastplate" }, a, options: new ItemInfoOptions { ShowValueAndBurden = false }));

        var s = new ItemAppraisal { Guid = 2, Success = true };
        s.Ints[Prop.Int.ItemType] = (int)ItemType.TinkeringMaterial;
        s.Ints[Prop.Int.MaterialType] = 61;
        var bag = new WorldObject(2) { Name = "Salvaged Wood", Details = { Workmanship = 7.25f } };
        Assert.Equal("Salvaged Wood, Work 7.25", ItemInfoText.Line(bag, s, options: new ItemInfoOptions { ShowValueAndBurden = false }));
    }

    [Fact]
    public void Prints_items_you_identify_and_not_the_looters()
    {
        var info = new ItemInfoModule();
        using var rig = new MagToolsRig(info);
        rig.Host.SpellNames[4000] = "Legendary Coordination";
        rig.Host.Carry(new WorldObject(0x7000_0001) { Name = "Elysa's Bow", Type = ItemType.MissileWeapon });
        rig.Run(0.5);

        rig.Host.RaiseAppraisal(Bow()); // the looter's own identify
        Assert.Empty(rig.Host.Notices);

        info.UserAsked(0x7000_0001);
        rig.Host.RaiseAppraisal(Bow());
        Assert.Contains("Elysa's Bow (Bow)", Assert.Single(rig.Host.Notices));
    }

    [Fact]
    public void A_rule_hook_marks_the_line()
    {
        var info = new ItemInfoModule { LootRuleName = o => o.Name.Contains("Bow") ? "Bows" : null };
        using var rig = new MagToolsRig(info);
        rig.Host.Carry(new WorldObject(0x7000_0001) { Name = "Elysa's Bow", Type = ItemType.MissileWeapon });
        rig.Run(0.5);
        info.UserAsked(0x7000_0001);
        rig.Host.RaiseAppraisal(Bow());
        Assert.StartsWith("+(Bows) ", rig.Host.Notices.Single());
    }
}
