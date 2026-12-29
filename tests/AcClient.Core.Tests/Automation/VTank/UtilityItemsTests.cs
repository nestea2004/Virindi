using System.Numerics;
using System.Text;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.VTank;

public sealed class UtilityItemsTests : IDisposable
{
    private const int Keep = 1, Salvage = 2, Sell = 3, KeepUpTo = 10;
    private const uint Npc = 0x70000001, Player = 0x50000002, Shop = 0x70000009;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly FakeBotHost _host = new();
    private readonly LootModule _loot = new();
    private readonly UtilityItemsModule _items = new();
    private readonly MetaModule _meta = new();
    private readonly BotEngine _engine;
    private DateTime _now = new(2026, 1, 1);
    private uint _next = 0x80030000;

    public UtilityItemsTests()
    {
        _engine = new BotEngine(_host, [_loot, new SalvageModule(), _items, _meta]);
        _items.Settings.Folder = _root.FullName;
        _meta.Settings.Folder = Directory.CreateDirectory(Path.Combine(_root.FullName, "vtank")).FullName;
        Run(0.1);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static string Rule(string pattern, int action, int count = 0) =>
        $"{pattern}\r\n\r\n0;{action};1\r\n" + (action == KeepUpTo ? count + "\r\n" : "") + $"{Encoding.UTF8.GetByteCount(pattern) + 5}\r\n{pattern}\r\n1\r\n";

    private string Profile(string folder, string name, params string[] rules)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(_root.FullName, folder)).FullName, name + ".utl");
        File.WriteAllText(path, $"UTL\r\n1\r\n{rules.Length}\r\n" + string.Concat(rules));
        return path;
    }

    private void LootProfile(params string[] rules)
    {
        _loot.Settings.UseVTankProfile = true;
        _loot.Settings.VTankProfilePath = Profile("loot", "loot", rules);
    }

    private WorldObject Item(string name, int stack = 1, int material = 60, Action<ItemAppraisal>? known = null, bool identified = true, ItemType type = ItemType.Armor)
    {
        var o = new WorldObject(_next++) { Name = name, Type = type };
        o.Details.StackSize = stack;
        o.Details.MaterialType = (uint)material;
        o.Details.Workmanship = 5;
        o.Details.Value = 10;
        _host.Carry(o);
        if (identified) Identify(o, known);
        return o;
    }

    private void Identify(WorldObject o, Action<ItemAppraisal>? known = null)
    {
        var a = new ItemAppraisal { Guid = o.Guid, Success = true };
        known?.Invoke(a);
        _host.RaiseAppraisal(a);
    }

    private WorldObject Ust() => Item("Ust", type: ItemType.TinkeringTool, material: 0);

    private WorldObject Person(uint id, string name, float x = 15, bool player = false) => _host.Add(new WorldObject(id)
    {
        Name = name, Type = ItemType.Creature, DescriptionFlags = player ? ObjectDescriptionFlags.Player : 0,
        Position = new Position(0xA9B40011, new Vector3(x, 10, 0), Quaternion.Identity),
    });

    private void Run(double seconds) { for (double t = 0; t < seconds; t += 0.1) _engine.Tick(_now = _now.AddSeconds(0.1)); }
    private void Ub(string command) => VTankChatCommands.TryRun(_engine.Context, "/ub " + command, _ => { });
    private IEnumerable<string> Sent(string verb) => _host.Sent.Where(s => s.StartsWith(verb));
    private bool Told(string text) => _host.Notices.Any(n => n.Contains(text));

    private void AddUnsafe(string name)
    {
        Item(name, known: a => a.Ints[LootItem.TinkersProperty] = 1);
        Item(name, known: a => a.Ints[Prop.Int.ImbuedEffect] = 1);
        Item(name, known: a => a.Strings[Prop.Str.Inscription] = "Mine");
        Item(name, known: a => a.Bools[91] = true);
        Item(name, known: a => a.Ints[LootItem.RareIdProperty] = 7);
        _host.Equip(Item(name), EquipMask.HeadWear);
    }

    // ------------------------------------------------------------------ autosalvage

    [Fact]
    public void Autosalvage_force_salvages_only_safe_items_marked_so_with_the_macro_stopped()
    {
        LootProfile(Rule("^Good", Keep), Rule("Helm", Salvage));
        var ust = Ust();
        var helm = Item("Helm", identified: false);
        Item("Good Helm");
        Item("Cap");
        Item("Helm", material: 0);
        Item("Helm", known: a => a.Ints[Prop.Int.Attuned] = 1);
        AddUnsafe("Helm");
        var bag = Item("Salvaged Helm Steel", type: ItemType.TinkeringMaterial);
        bag.Details.Structure = 20;
        Ub("autosalvage force");
        Run(0.3);
        Assert.Equal($"Appraise {helm.Guid:X}", Assert.Single(_host.Sent));
        Identify(helm);
        Run(0.5);
        Assert.Equal($"Salvage {ust.Guid:X} {helm.Guid:X}", Assert.Single(Sent("Salvage")));
        Ub("autosalvage force"); // the rule fires again meanwhile
        _host.Destroy(helm.Guid);
        Run(5);
        Assert.Single(Sent("Salvage"));
        Assert.True(Told("AutoSalvage complete. Salvaged 1"));
        Assert.False(_items.Pending);
        Assert.False(_engine.Running);
    }

    [Fact]
    public void Autosalvage_without_force_only_lists_and_an_unidentified_item_stays()
    {
        LootProfile(Rule("Helm|Shield", Salvage));
        Item("Helm");
        Item("Shield", identified: false);
        Ub("autosalvage");
        Run(6);
        Assert.Equal(2, Sent("Appraise").Count());
        Assert.Empty(Sent("Salvage"));
        Assert.True(Told("Would salvage 1: Helm"));
        Assert.True(Told("1 couldn't be identified"));
    }

    [Fact]
    public void Autosalvage_refuses_without_an_ust_or_beside_an_open_vendor_or_container()
    {
        LootProfile(Rule("Helm", Salvage));
        Item("Helm");
        Ub("autosalvage force");
        Assert.True(Told("no Ust"));
        Ust();
        _host.OpenGround.Add(new WorldObject(9) { Name = "Chest" });
        Ub("autosalvage force");
        Assert.True(Told("close the open container"));
        _host.OpenGround.Clear();
        OpenShop();
        Ub("autosalvage force");
        Assert.True(Told("close the vendor"));
        Run(3);
        Assert.Empty(_host.Sent);
    }

    [Fact]
    public void Autosalvage_runs_under_the_macro_too_and_stopping_the_macro_ends_it()
    {
        LootProfile(Rule("Helm", Salvage));
        var ust = Ust();
        var helm = Item("Helm");
        _engine.Start();
        Ub("autosalvage force");
        Run(0.5);
        Assert.Equal($"Salvage {ust.Guid:X} {helm.Guid:X}", Assert.Single(Sent("Salvage")));
        _engine.Stop();
        Run(8);
        Assert.Single(Sent("Salvage"));
        Assert.False(_items.Pending);
        Assert.Empty(_engine.Module<SalvageModule>().Pending);
    }

    // ------------------------------------------------------------------ item giver

    [Fact]
    public void Giver_hands_over_what_the_profile_keeps_with_its_counts()
    {
        Profile("itemgiver", "drop", Rule("^Letter$", Keep), Rule("^Token$", KeepUpTo, 3), Rule("^Pea$", KeepUpTo, -4), Rule("^Junk$", Sell));
        Person(Npc, "Almars Drop Off");
        Person(Player, "Almars", player: true);
        var letter = Item("Letter", 7);
        var token = Item("Token", 5);
        var peas = Item("Pea", 10);
        Item("Junk");
        AddUnsafe("Letter");
        Ub("igp drop.utl to almars drop");
        Run(0.3);
        Assert.Equal($"Give {letter.Guid:X} x7 to {Npc:X}", Assert.Single(_host.Sent));
        Ub("igp drop.utl to almars drop"); // the rule fires again meanwhile
        _host.Destroy(letter.Guid);
        Run(0.3);
        token.Details.StackSize = 2;
        Run(0.3);
        peas.Details.StackSize = 4;
        Run(0.3);
        Assert.Equal([$"Give {letter.Guid:X} x7 to {Npc:X}", $"Give {token.Guid:X} x3 to {Npc:X}", $"Give {peas.Guid:X} x6 to {Npc:X}"], _host.Sent);
        Assert.True(Told("to give 16 item(s)"));
        Assert.True(Told("keeps back"));
        Assert.False(_items.Pending);
    }

    [Fact]
    public void Giver_serves_players_but_not_attuned_items_and_finds_profiles_in_VTanks_folder()
    {
        Profile("vtank", "drop", Rule("Letter", Keep));
        Person(Player, "Mule", player: true);
        Item("Letter", known: a => a.Ints[Prop.Int.Attuned] = 1);
        var letter = Item("Letter");
        Ub("ig drop to Mule");
        Run(0.3);
        Assert.Equal($"Give {letter.Guid:X} x1 to {Player:X}", Assert.Single(_host.Sent));
    }

    [Fact]
    public void Giver_stops_after_three_failures_or_when_told()
    {
        Profile("itemgiver", "drop", Rule("Letter", Keep));
        Person(Npc, "Crier");
        Item("Letter");
        Item("Letter");
        Ub("ig drop to Crier");
        Run(8);
        Assert.Equal(3, _host.Sent.Count);
        Assert.True(Told("doesn't take Letter"));
        Ub("ig drop to Crier");
        Run(0.3);
        Ub("ig stop");
        Run(8);
        Assert.Equal(4, _host.Sent.Count);
    }

    [Fact]
    public void Giver_refuses_unknown_profiles_paths_oneself_and_distant_or_partly_named_people()
    {
        Profile("itemgiver", "drop", Rule("Letter", Keep));
        Profile("", "outside", Rule("Letter", Keep));
        Item("Letter");
        Person(Npc, "Town Crier");
        Person(Npc + 1, "Far", x: 80);
        foreach (var order in new[] { "ig nothere to Town Crier", "ig ../outside to Town Crier", "ig drop to Tester", "ig drop to Far", "ig drop to Crier", "ig drop" })
            Ub(order);
        Run(1);
        Assert.Empty(_host.Sent);
        Assert.True(Told("no profile named nothere"));
        Assert.True(Told("without a path"));
        Assert.True(Told("no one named Tester"));
    }

    // ------------------------------------------------------------------ autovendor

    private WorldObject OpenShop(params VendorItem[] stock)
    {
        var vendor = Person(Shop, "Thorsten");
        _host.OpenVendor(new VendorInfo(Shop, ItemType.Armor, 0, 0, false, 0.5f, 1f, 0, 0, "", stock));
        return vendor;
    }

    private static WorldObject Ware(uint id, string name)
    {
        var o = new WorldObject(id) { Name = name, Type = ItemType.Food };
        o.Details.Value = 10;
        return o;
    }

    [Fact]
    public void Autovendor_sells_then_buys_what_the_money_allows()
    {
        Profile("autovendor", "Thorsten", Rule("^Junk$", Sell), Rule("^Pea$", KeepUpTo, 50));
        Profile("autovendor", "default", Rule("Letter", Sell));
        var junk = Item("Junk");
        Item("Letter");
        AddUnsafe("Junk");
        Item("Pyreal", 75, type: ItemType.Money);
        OpenShop(new VendorItem(-1, Ware(0x99, "Pea")));
        Run(2);
        Assert.Empty(_host.Sent); // only on command
        Ub("autovendor");
        Run(0.3);
        Assert.Equal($"Sell 1x{junk.Guid:X}", Assert.Single(_host.Sent));
        _host.Destroy(junk.Guid);
        Run(2);
        Assert.Equal([$"Sell 1x{junk.Guid:X}", "Buy 7x99"], _host.Sent);
        Assert.True(Told("AutoVendor finished: Thorsten"));
    }

    [Fact]
    public void Autovendor_prefers_the_characters_folder_falls_back_to_default_and_needs_a_vendor()
    {
        Ub("autovendor");
        Assert.True(Told("no vendor open"));
        OpenShop();
        var junk = Item("Junk");
        Ub("autovendor");
        Assert.True(Told("nor default.utl"));
        Profile("autovendor", "default", Rule("Nothing", Sell));
        Profile(Path.Combine(_host.ExprWorldName, "Tester", "autovendor"), "default", Rule("Junk", Sell));
        Ub("autovendor missing.utl"); // a file asked for by name doesn't fall back
        Ub("autovendor");
        Run(0.3);
        Assert.Equal($"Sell 1x{junk.Guid:X}", Assert.Single(_host.Sent));
        _host.Vendor = null;
        Run(1);
        Assert.True(Told("the vendor closed"));
    }

    [Fact]
    public void A_rule_that_cant_be_read_or_a_cut_off_profile_sells_nothing()
    {
        Profile("autovendor", "Thorsten", "Mystery\r\n\r\n0;1;4242\r\n3\r\nx\r\n", Rule("Junk", Sell));
        Item("Junk");
        OpenShop();
        Ub("autovendor");
        Run(8);
        Assert.Empty(Sent("Sell"));
        string path = Profile("autovendor", "cut", Rule("Junk", Sell));
        File.WriteAllText(path, File.ReadAllText(path).Replace("UTL\r\n1\r\n1", "UTL\r\n1\r\n2"));
        Ub("autovendor cut");
        Assert.True(Told("incomplete"));
        Run(3);
        Assert.Empty(Sent("Sell"));
    }

    // ------------------------------------------------------------------ bc and the rest

    [Fact]
    public void Broadcast_runs_here_once_and_never_nests_or_speaks_aloud()
    {
        _host.Carry(new WorldObject(0xA) { Name = "Gem", Type = ItemType.Gem });
        Ub("bc /ub usei Gem");
        Ub("bc 500 /ub usei Gem");
        Assert.Equal(["Use A", "Use A"], _host.Sent);
        Ub("bc /ub bc /ub usei Gem");
        Ub("bc 5 /utilitybelt bc 5 /ub usei Gem");
        Ub("bc hello");
        Ub("bc");
        Assert.Equal(2, _host.Sent.Count);
        Assert.Single(_engine.LogLines, l => l.Text.Contains("other clients aren't reached"));
    }

    [Fact]
    public void Clearbugged_is_noted_once()
    {
        Ub("clearbugged");
        Ub("clearbugged");
        Assert.Empty(_host.Sent);
        Assert.Single(_engine.LogLines, l => l.Text.Contains("clearbugged"));
    }

    [Fact]
    public void Listpvars_shows_the_kept_variables_to_the_player_only()
    {
        Ub("listpvars");
        Assert.True(Told("No variables are kept"));
        Ub("mexec setpvar[runs,3]"); // no character name in the fake game: nothing is written to disk
        Ub("listpvars");
        Assert.True(Told("runs = 3"));
        Assert.Empty(_host.Sent);
        Assert.DoesNotContain(_engine.LogLines, l => l.Text.Contains("runs = 3"));
    }
}
