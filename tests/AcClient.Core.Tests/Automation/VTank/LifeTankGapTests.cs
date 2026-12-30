using System.Drawing;
using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.MagTools.Commands;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Automation.MagTools.Macros;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Expressions;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using static AcClient.Core.Tests.Automation.VTank.Meta.Met;
using ConfirmationRequest = AcClient.Core.Automation.MagTools.Macros.ConfirmationRequest;
using MetaList = AcClient.Core.Automation.VTank.Expressions.MetaList;

namespace AcClient.Core.Tests.Automation.VTank;

/// <summary>What VirindiTank and UtilityBelt had and LifeTank didn't: functions, commands, the dialog condition, the colour rules.</summary>
public class LifeTankGapTests
{
    private readonly FakeBotHost _host = new();
    private readonly MetaModule _meta = new();
    private readonly CombatModule _combat = new();
    private readonly NavModule _nav = new();
    private readonly BotEngine _engine;
    private static readonly DateTime Start = new(2026, 1, 1);

    public LifeTankGapTests()
    {
        _engine = new BotEngine(_host, [_meta, _combat, _nav, new MagCommandsModule(), new AutoConfirmModule(), new UtilityItemsModule(), new InventoryPackerModule()]);
        _engine.Tick(Start);
        // Goes to "Asked" when a question pops up; the second one only for a question about the chance.
        _meta.Load(Parse(Meta.Met.File(("Default", 27, I(0), 1, S("Asked")), ("Text", 27, S("percent chance"), 1, S("Chance")))));
        _engine.Start();
    }

    private void Do(string line) => _meta.Command(_engine.Context, line);
    private WorldObject Carry(uint id, string name, int count = 1, uint pack = FakeBotHost.Me)
    {
        var o = new WorldObject(id) { Name = name, ContainerId = pack, Type = ItemType.Misc };
        o.Details.StackSize = count;
        o.Details.MaxStackSize = 100;
        _host.Carry(o);
        o.ContainerId = pack;
        return o;
    }
    private void Stand(float x = 10, float y = 10) => _host.Player!.Position = new Position(0xA9B40011, new Vector3(x, y, 0), Quaternion.Identity);
    private WorldObject World(uint id, string name, ItemType type, float x, ObjectDescriptionFlags flags = 0) => _host.Add(new WorldObject(id)
        { Name = name, Type = type, DescriptionFlags = flags, Position = new Position(0xA9B40011, new Vector3(x, 10, 0), Quaternion.Identity) });

    // ------------------------------------------------------------------ the dialog condition

    [Fact]
    public void A_question_from_the_server_fires_the_dialog_condition_once()
    {
        _meta.Pass(_engine.Context);
        Assert.Equal("Default", _meta.CurrentState);
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 1, "Are you sure?"));
        _meta.Pass(_engine.Context);
        Assert.Equal("Asked", _meta.CurrentState);

        _meta.SetState("Text");
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.YesNo, 2, "Are you sure?"));
        _meta.Pass(_engine.Context);
        _meta.Pass(_engine.Context);
        Assert.Equal("Text", _meta.CurrentState);
        _host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.Craft, 3, "You determine that you have a 33 percent chance to succeed."));
        _meta.Pass(_engine.Context);
        Assert.Equal("Chance", _meta.CurrentState);
    }

    // ------------------------------------------------------------------ "/vt"

    [Fact]
    public void Routes_can_be_added_to_and_turned_round()
    {
        Stand();
        Do("/vt addnavpt 12.5N, 30.2E");
        Do("/vt addnavpt");
        Do("/vt addnavjump 90 true 400");
        Do("/vt addnavcheckpoint 13.0N, 30.2E");
        Do("/vt addnavjump 90 true 400 strafeleft"); // can't be done: not added
        Assert.Equal([NavWaypointKind.Point, NavWaypointKind.Point, NavWaypointKind.Jump, NavWaypointKind.Checkpoint], _nav.Route.Waypoints.Select(w => w.Kind));
        var jump = _nav.Route.Waypoints[2];
        Assert.Equal((90, true, 400), (jump.Heading, jump.Shift, jump.HoldMs));
        Assert.Equal(10, jump.X);
        Do("/vt reverseroute");
        Assert.Equal([NavWaypointKind.Checkpoint, NavWaypointKind.Jump, NavWaypointKind.Point, NavWaypointKind.Point], _nav.Route.Waypoints.Select(w => w.Kind));
    }

    [Fact]
    public void Monsters_can_be_taken_off_the_list_and_their_weapons_equipped()
    {
        Carry(0xA, "Ice Sword").Details.ValidLocations = EquipMask.MeleeWeapon;
        _combat.Settings.Monsters.Add(new MonsterEntry { Name = "Fire Olthoi", PrimaryGuid = 0xA, SecondaryGuid = 0xB });
        _combat.Settings.Monsters.Add(new MonsterEntry { Name = "Drudge" });
        _combat.Targets.MonstersChanged();
        Do("/vt equipitemsfor Fire Olthoi");
        Assert.Equal(["Wield A MeleeWeapon"], _host.Sent);
        int changed = 0;
        _combat.MonsterListChanged += () => changed++;
        World(0xC, "Drudge", ItemType.Creature, 15, ObjectDescriptionFlags.Attackable);
        _host.ExprSelected = 0xC;
        Do("/vt deletemonster");
        Do("/vt deletemonster Nobody");
        Assert.Equal("Fire Olthoi", Assert.Single(_combat.Settings.Monsters).Name);
        Assert.Equal(1, changed);
        Assert.Null(_combat.Targets.ExactEntry("Drudge"));
    }

    // ------------------------------------------------------------------ "/ub"

    [Fact]
    public void Delayed_commands_wait_and_dont_follow_to_another_character()
    {
        _host.ExprSelected = null;
        Carry(0xA, "Ivory Key");
        Do("/ub delay 500 /ub select Ivory Key");
        Do("/ub delay 500 hello"); // it would be said aloud
        Do("/ub delay soon /ub select Ivory Key");
        _engine.Tick(Start.AddMilliseconds(300));
        Assert.Empty(_host.Sent);
        _engine.Tick(Start.AddMilliseconds(600));
        Assert.Equal(["Select A"], _host.Sent);
        _engine.Tick(Start.AddMilliseconds(1200));
        Assert.Equal(["Select A"], _host.Sent);
    }

    [Fact]
    public void Counts_items_and_players()
    {
        Carry(1, "Lead Scarab", 40);
        Carry(2, "Lead Scarab", 2);
        Carry(3, "Iron Scarab", 5);
        Carry(4, "Apple");
        Do("/ub count item scarab$");
        Assert.Equal(["[UB] Item Count: Lead Scarab - 42", "[UB] Item Count: Iron Scarab - 5", "[UB] Total Item Count: 47"], _host.Notices);
        _host.Notices.Clear();
        Stand();
        World(0x50000009, "Someone", ItemType.Creature, 20, ObjectDescriptionFlags.Player);
        World(0x5000000A, "Far Off", ItemType.Creature, 60, ObjectDescriptionFlags.Player);
        Do("/ub count player 20 think");
        Do("/ub count item [");
        Assert.Equal(["You think, \"Player Count: 1\""], _host.Notices);
    }

    [Fact]
    public void Autocram_empties_the_main_pack_into_side_packs_with_room()
    {
        _host.SidePacks.Add(new WorldObject(0x100));
        _host.SidePacks.Add(new WorldObject(0x200));
        _host.PackFreeSlots[0x100] = 0;
        Carry(1, "Apple");
        Carry(2, "Bread", pack: 0x200);
        Carry(3, "Cheese").Details.CurrentWieldedLocation = EquipMask.Held;
        Carry(4, "Foci of Verdancy").DescriptionFlags = ObjectDescriptionFlags.RequiresPackSlot;
        Do("/ub autocram");
        for (int i = 1; i < 6; i++) _engine.Tick(Start.AddSeconds(i));
        Assert.Equal(["Move 1 to 200"], _host.Sent);
        Assert.Contains(_host.Notices, n => n.Contains("AutoCram finished: 1 item(s) moved"));
    }

    [Fact]
    public void The_nearest_portal_is_used_and_only_the_open_kind_closed()
    {
        Stand();
        World(0xA, "Far Portal", ItemType.Portal, 40);
        World(0xB, "Near Portal", ItemType.Portal, 15);
        World(0xC, "Town Crier", ItemType.Creature, 11);
        Do("/ub closestportal");
        Assert.Equal(["Use B"], _host.Sent);
        _host.Sent.Clear();
        World(0xD, "Corpse of Drudge", ItemType.Container, 12, ObjectDescriptionFlags.Corpse);
        _host.ExprOpenContainer = 0xD;
        Do("/ub close chest");
        Assert.Empty(_host.Sent);
        Do("/ub close corpse");
        Assert.Equal(["Close D"], _host.Sent);
    }

    [Fact]
    public void None_of_the_commands_is_unknown()
    {
        Stand();
        foreach (string line in new[]
        {
            "/vt tapjump", "/vt fakedeath", "/vt testitem", "/vt refresh", "/vt nav save x", "/ub simplejump 300", "/ub setmotion Forward 0", "/ub clearmotion",
            "/ub listvars", "/ub listgvars", "/ub quests check something", "/ub vitae", "/ub pos", "/ub id", "/ub date", "/ub netclients", "/ub opt list",
            "/ub opt toggle Vendor.Test", "/ub swearallegiance Nobody", "/ub breakallegiance Nobody", "/ub fellow status", "/ub autostack",
        }) Do(line);
        Assert.DoesNotContain(_engine.LogLines, l => l.Text.Contains("isn't supported"));
        Assert.Equal("True", _meta.GetUbOption("Vendor.Test"));
        Do("/ub nonsense");
        Assert.Contains(_engine.LogLines, l => l.Text.Contains("\"/ub nonsense\" isn't supported"));
    }

    // ------------------------------------------------------------------ expressions

    private MetaExpressionEngine Expressions(List<string>? log = null) => new(new BotHostMetaWorld(_host), log: log is null ? null : log.Add);

    [Fact]
    public void Every_function_does_something()
    {
        var log = new List<string>();
        var e = Expressions(log);
        Assert.Equal("", e.Evaluate("getequippedweapontype[]"));
        var bow = Carry(1, "Bow");
        (bow.Details.ValidLocations, bow.Details.CurrentWieldedLocation, bow.WielderId) = (EquipMask.MissileWeapon, EquipMask.MissileWeapon, FakeBotHost.Me);
        Assert.Equal("Missile", e.Evaluate("getequippedweapontype[]"));
        Assert.Equal(0.0, e.Evaluate("dictsize[spelldata[999999]]"));
        Assert.Equal("", e.Evaluate("componentname[5]"));
        Assert.Equal(0.0, e.Evaluate("chatboxpaste[`/t someone, `]"));
        Assert.IsType<MetaList>(e.Evaluate("netclients[]"));
        Assert.DoesNotContain(log, l => l.Contains("not supported"));
        // By the meta: there is no such profile, so nothing was given.
        Assert.Equal(0.0, _meta.Expressions!.Evaluate("actiontrygiveprofile[`no such profile here`,Nobody]"));
    }

    [Theory] // .NET Framework's own answers, 32 bit
    [InlineData("a", "CDCAB7BF")]
    [InlineData("ab", "CDE8B7BF")]
    [InlineData("hello", "FFF561E1")]
    [InlineData("someaccount", "A43EA9A1")]
    [InlineData("testaccount1", "4BA0B0EF")]
    public void Accounts_hash_as_UtilityBelt_hashed_them(string account, string hash) => Assert.Equal(hash, MetaFunctions.AccountHash(account));

    [Fact]
    public void Spells_and_components_read_whole_from_the_dat()
    {
        string file = TestDats.File("client_portal.dat");
        if (!System.IO.File.Exists(file)) return;
        using var portal = new DatDatabase(file);
        _host.SpellTable = SpellTable.Load(portal)!.Spells.ToDictionary();
        var e = Expressions();
        object Of(string key) => e.Evaluate($"dictgetitem[spelldata[2],{key}]"); // Strength Self I
        Assert.Equal("Strength Self I", Of("Name"));
        Assert.Equal("Creature Enchantment", Of("School"));
        Assert.Equal(1800.0, Of("Duration"));
        Assert.Equal(1.0, Of("Difficulty"));
        Assert.Equal(0.0, Of("IsDebuff"));
        Assert.True(Assert.IsType<MetaList>(Of("ComponentIds")).Items.Count >= 4);
        Assert.All(_host.SpellTable.Values, s => Assert.InRange(s.Duration, -1, 1e9));

        var taper = SpellComponents.Load(portal).First(c => c.Name == "Prismatic Taper");
        Assert.InRange(taper.BurnRate, 0f, 1f);
        Assert.Contains(SpellComponents.Load(portal), c => c.Word.Length > 0);
    }

    // ------------------------------------------------------------------ colour rules

    private static readonly uint[] Grey = Enumerable.Repeat(0xFF808080, 2048).ToArray();

    private static LootItem Dyed(params SubPalette[] swaps) =>
        new(new WorldObject(0x80000001) { Name = "Coat", Type = ItemType.Armor, Appearance = new ObjDesc { SubPalettes = swaps } }, null);

    private static VTankLootEvaluator Colours(Dictionary<uint, uint[]> palettes) => new(new VTankLootProfile()) { Palettes = palettes.GetValueOrDefault };

    private static VTankLootRequirement Q(VTankLootRuleType type, params string[] data) => VTankLootRequirement.Create((int)type, data);

    [Fact]
    public void Colour_rules_look_at_the_middle_of_each_palette()
    {
        var red = (uint[])Grey.Clone();
        red[10 * 8 + 6 * 4] = 0xFFC81414; // the middle of 6 rows from row 10
        var blue = Enumerable.Repeat(0xFF1414C8, 2048).ToArray();
        var vt = Colours(new() { [0x04000001] = red, [0x04000002] = blue });
        var coat = Dyed(new SubPalette(0x04000002, 0, 4), new SubPalette(0x04000001, 10, 6));

        string[] likeRed = ["200", "20", "20", "10", "0.1"];
        Assert.Equal(VTankMatch.Yes, vt.Match(Q(VTankLootRuleType.AnySimilarColor, likeRed), coat));
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.AnySimilarColor, "20", "200", "20", "10", "0.1"), coat)); // green
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.AnySimilarColor, "90", "9", "9", "10", "0.1"), coat));    // a much darker red
        Assert.Equal(VTankMatch.Yes, vt.Match(Q(VTankLootRuleType.SlotSimilarColor, [.. likeRed, "1"]), coat));
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.SlotSimilarColor, [.. likeRed, "0"]), coat));
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.SlotSimilarColor, [.. likeRed, "2"]), coat));
        Assert.Equal("Slot 1 colour like #C81414", Q(VTankLootRuleType.SlotSimilarColor, [.. likeRed, "1"]).ToString());
        // No appraisal is needed, and an item that wasn't dyed has no colour.
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.AnySimilarColor, likeRed), Dyed()));
        Assert.All(new[] { VTankLootRuleType.AnySimilarColor, VTankLootRuleType.SlotSimilarColor, VTankLootRuleType.DamagePercentGE }, t =>
        {
            Assert.True(Q(t, "1").Supported);
            Assert.False(Q(t, "1").MayNeedAppraisal);
        });
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.DamagePercentGE, "0"), coat));
    }

    [Fact]
    public void Palettes_that_dont_read_are_black_and_no_dats_is_no_colour()
    {
        Assert.Equal(Color.Black.ToArgb(), VTankColors.Example(new(1, 0, 0), _ => null)!.Value.ToArgb());
        Assert.Equal(Color.Black.ToArgb(), VTankColors.Example(new(1, 255, 255), _ => new uint[2048])!.Value.ToArgb());
        Assert.Null(VTankColors.Example(new(1, 0, 0), null));
        // The hue circle isn't joined up, as in VTClassic.
        Assert.False(VTankColors.Similar(Color.FromArgb(200, 0, 1), Color.FromArgb(200, 1, 0), 10, 0.1));
    }

    [Fact]
    public void Armour_groups_come_from_VTClassics_own_list()
    {
        string folder = Path.Combine(Path.GetTempPath(), "virindi-colours-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            System.IO.File.WriteAllText(Path.Combine(folder, "ColorSlots.Default.xml"),
                "<?xml version=\"1.0\"?><I><!-- x --><slotdef name=\"Coat (Trim)\"><entry value=\"2\"/><entry value=\"3\"/></slotdef><slotdef name=\"Coat (Base)\"><entry value=\"0\"/></slotdef></I>");
            System.IO.File.WriteAllText(Path.Combine(folder, "ColorSlots.User.xml"), "<I><slotdef name=\"Coat (Base)\"><entry value=\"5\"/></slotdef></I>");
            var groups = VTankColors.ReadGroups(folder);
            Assert.Equal([2, 3], groups["Coat (Trim)"]);
            Assert.Equal([5], groups["Coat (Base)"]);
            System.IO.File.WriteAllText(Path.Combine(folder, "ColorSlots.Default.xml"), "<I><slotdef");
            Assert.Single(VTankColors.ReadGroups(folder));
        }
        finally { Directory.Delete(folder, true); }

        if (!System.IO.File.Exists(Path.Combine(VTankColors.Folder, "ColorSlots.Default.xml"))) return;
        Assert.True(VTankColors.ReadGroups(VTankColors.Folder).Count >= 60);
        var red = Enumerable.Repeat(0xFFC81414, 2048).ToArray();
        var vt = Colours(new() { [1] = red, [2] = Grey });
        string[] rule = ["200", "20", "20", "10", "0.1", "Celdon (Veins)"];
        Assert.Equal(VTankMatch.Yes, vt.Match(Q(VTankLootRuleType.SimilarColorArmorType, rule), Dyed(new(2, 0, 1), new(2, 1, 1), new(1, 2, 1))));
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.SimilarColorArmorType, rule), Dyed(new(1, 0, 1), new(2, 1, 1), new(2, 2, 1))));
        rule[5] = "No such armour";
        Assert.False(Q(VTankLootRuleType.SimilarColorArmorType, rule).Supported); // so an item it might keep isn't sold
        Assert.Equal(VTankMatch.No, vt.Match(Q(VTankLootRuleType.SimilarColorArmorType, rule), Dyed(new SubPalette(1, 0, 1))));
    }
}
