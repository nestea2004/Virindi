using System.Text;
using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.MagTools;

public sealed class ItemToolsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "virindi-magtools-" + Guid.NewGuid().ToString("N"));
    private readonly FakeBotHost _host = new();
    private DateTime _now = new(2026, 1, 1, 12, 0, 0);
    private uint _guid = 0x80030000;

    public ItemToolsTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    // ------------------------------------------------------------------ helpers

    private static string Req(params string[] lines) =>
        $"{lines.Sum(l => Encoding.UTF8.GetByteCount(l) + 2)}\r\n" + string.Concat(lines.Select(l => l + "\r\n"));

    /// <summary>A rule matching item names by a pattern (StringValueMatch on Name).</summary>
    private static string NameRule(string name, int action, string pattern, int keep = 0) =>
        $"{name}\r\n\r\n0;{action};1\r\n" + (action == 10 ? keep + "\r\n" : "") + Req(pattern, "1");

    private void WriteProfile(string fileName, params string[] rules) =>
        File.WriteAllText(Path.Combine(_folder, fileName + ".utl"), $"UTL\r\n1\r\n{rules.Length}\r\n" + string.Concat(rules));

    private WorldObject Item(string name, ItemType type = ItemType.Misc, int stack = 0, int maxStack = 0, int value = 10)
    {
        var o = new WorldObject(_guid++) { Name = name, Type = type };
        o.Details.Value = value;
        if (maxStack > 0) { o.Details.MaxStackSize = maxStack; o.Details.StackSize = stack; }
        return o;
    }

    private BotEngine Engine(params BotModule[] modules) => new(_host, modules);

    private void Run(BotEngine engine, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.1) engine.Tick(_now = _now.AddSeconds(0.1));
    }

    // ------------------------------------------------------------------ mana

    [Fact]
    public void Low_mana_warning_appraises_a_stone_then_uses_it_on_oneself()
    {
        var recharge = new ManaRechargerModule();
        var engine = Engine(recharge);
        recharge.Settings.AutoRecharge = true;
        var stone = _host.Carry(Item("Great Mana Stone", ItemType.ManaStone));

        _host.Say(new ChatLine(ChatMessageType.Speech, "Someone", "Your Gold Ring is low on Mana."));
        Run(engine, 0.5);
        Assert.False(recharge.Running); // someone saying it doesn't count

        _host.Say(new ChatLine(ChatMessageType.System, "", "Your Gold Ring is low on Mana."));
        Run(engine, 0.3);
        Assert.Contains($"Appraise {stone.Guid:X}", _host.Sent);

        var a = new ItemAppraisal { Guid = stone.Guid, Success = true };
        a.Ints[Prop.Int.ItemCurMana] = 5000;
        engine.Tick(_now);
        _host.RaiseAppraisal(a);
        Run(engine, 0.3);
        Assert.Contains($"UseWith {stone.Guid:X} {FakeBotHost.Me:X}", _host.Sent);

        _host.Say(new ChatLine(ChatMessageType.System, "", "The Mana Stone gives 4,000 points of mana to the following items: Gold Ring."));
        Assert.False(recharge.Running);
    }

    [Fact]
    public void Without_stones_the_smallest_mana_charge_is_used()
    {
        var recharge = new ManaRechargerModule();
        var engine = Engine(recharge);
        var big = _host.Carry(Item("Mana Charge", ItemType.ManaStone));
        var small = _host.Carry(Item("Mana Charge", ItemType.ManaStone));
        var a = new ItemAppraisal { Guid = big.Guid }; a.Ints[Prop.Int.ItemCurMana] = 3000; _host.RaiseAppraisal(a);
        var b = new ItemAppraisal { Guid = small.Guid }; b.Ints[Prop.Int.ItemCurMana] = 500; _host.RaiseAppraisal(b);

        recharge.Start(engine.Context);
        Run(engine, 0.3);
        Assert.Equal(new[] { $"UseWith {small.Guid:X} {FakeBotHost.Me:X}" }, _host.Sent.Where(s => s.StartsWith("UseWith")));
    }

    // ------------------------------------------------------------------ vendor

    [Fact]
    public void A_vendor_profile_sells_junk_then_buys_up_to_the_count()
    {
        WriteProfile("Thorsten the Jeweler", NameRule("Junk", 3, "^Junk$"), NameRule("Peas", 10, "^Peas$", keep: 10));
        var buySell = new AutoBuySellModule();
        var engine = Engine(buySell);
        buySell.Settings.Enabled = true;
        buySell.Settings.Folder = _folder;

        var vendor = _host.Add(new WorldObject(0x7000_0001) { Name = "Thorsten the Jeweler", Type = ItemType.Creature });
        var junk = _host.Carry(Item("Junk"));
        _host.Carry(Item("Peas", ItemType.Food, stack: 3, maxStack: 100));
        var peas = Item("Peas", ItemType.Food, stack: 1, maxStack: 100);
        _host.OpenVendor(new VendorInfo(vendor.Guid, ItemType.Misc | ItemType.Food, 0, 0, false, 0.5f, 1.2f, 0, 0, "", [new VendorItem(-1, peas)]));

        Run(engine, 1.2);
        Assert.Contains($"Sell 1x{junk.Guid:X}", _host.Sent);
        Run(engine, 1.2);
        Assert.Contains($"Buy 7x{peas.Guid:X}", _host.Sent);
    }

    [Fact]
    public void No_vendor_profile_does_nothing()
    {
        var buySell = new AutoBuySellModule();
        var engine = Engine(buySell);
        buySell.Settings.Enabled = true;
        buySell.Settings.Folder = _folder;
        var vendor = _host.Add(new WorldObject(0x7000_0002) { Name = "Unknown Vendor", Type = ItemType.Creature });
        _host.Carry(Item("Junk"));
        _host.OpenVendor(new VendorInfo(vendor.Guid, ItemType.Misc, 0, 0, false, 0.5f, 1.2f, 0, 0, "", []));
        Run(engine, 3);
        Assert.DoesNotContain(_host.Sent, s => s.StartsWith("Sell") || s.StartsWith("Buy"));
    }

    // ------------------------------------------------------------------ trades

    [Fact]
    public void Trades_are_accepted_only_from_the_whitelist()
    {
        var trade = new AutoTradeModule();
        var engine = Engine(trade);
        trade.Settings.AutoAccept = true;
        trade.Settings.Whitelist = ["^Mule"];
        var mule = _host.Add(new WorldObject(0x5000_0010) { Name = "Mule Two", Type = ItemType.Creature });
        var stranger = _host.Add(new WorldObject(0x5000_0011) { Name = "Stranger", Type = ItemType.Creature });

        _host.RaiseTrade(new TradeEvent(TradeEventKind.Accepted, stranger.Guid));
        Assert.DoesNotContain(_host.Sent, s => s.StartsWith("TradeAccept"));
        _host.RaiseTrade(new TradeEvent(TradeEventKind.Accepted, mule.Guid));
        Assert.Contains($"TradeAccept {mule.Guid:X}", _host.Sent);
    }

    [Fact]
    public void Opening_a_trade_adds_what_the_partners_profile_keeps()
    {
        WriteProfile("Mule", NameRule("Gems", 1, "Sapphire"));
        var trade = new AutoTradeModule();
        var engine = Engine(trade);
        trade.Settings.AutoAdd = true;
        trade.Settings.Folder = _folder;
        var mule = _host.Add(new WorldObject(0x5000_0012) { Name = "Mule", Type = ItemType.Creature });
        var gem = _host.Carry(Item("Sapphire", ItemType.Gem));
        var rock = _host.Carry(Item("Rock"));

        _host.RaiseTrade(new TradeEvent(TradeEventKind.Registered, FakeBotHost.Me, mule.Guid));
        Run(engine, 2);
        Assert.Contains($"TradeAdd {gem.Guid:X}", _host.Sent);
        Assert.DoesNotContain($"TradeAdd {rock.Guid:X}", _host.Sent);
        Assert.False(trade.Adding);
    }

    // ------------------------------------------------------------------ packing

    [Fact]
    public void Pack_numbers_are_the_digits_of_the_count() =>
        Assert.Equal(new[] { 3, 1 }, InventoryPackerModule.PackNumbers(31));

    [Fact]
    public void Part_stacks_in_one_pack_are_joined()
    {
        var packer = new InventoryPackerModule();
        var engine = Engine(packer);
        var a = _host.Carry(Item("Prismatic Taper", ItemType.SpellComponents, stack: 40, maxStack: 100));
        var b = _host.Carry(Item("Prismatic Taper", ItemType.SpellComponents, stack: 20, maxStack: 100));
        Assert.True(packer.Start(engine.Context, stackOnly: true));
        Run(engine, 0.3);
        Assert.Contains(_host.Sent, s => s == $"Merge {a.Guid:X} onto {b.Guid:X} x40" || s == $"Merge {b.Guid:X} onto {a.Guid:X} x20");
    }

    [Fact]
    public void Items_go_to_the_first_pack_of_their_rule_with_room()
    {
        WriteProfile("Tester.AutoPack", NameRule("Scrolls to pack 2, else 1", 10, "Scroll", keep: 21));
        var packer = new InventoryPackerModule();
        var engine = Engine(packer);
        packer.Settings.Folder = _folder;
        var pack1 = _host.Carry(Item("Pack One", ItemType.Container));
        var pack2 = _host.Carry(Item("Pack Two", ItemType.Container));
        _host.SidePacks.AddRange([pack1, pack2]);
        _host.PackFreeSlots[pack2.Guid] = 0; // full: falls back to pack 1
        var scroll = _host.Carry(Item("Scroll of Blades"));

        Assert.True(packer.Start(engine.Context));
        Run(engine, 0.5);
        Assert.Contains($"Move {scroll.Guid:X} to {pack1.Guid:X}", _host.Sent);
    }

    [Fact]
    public void Without_an_autopack_profile_packing_does_not_start()
    {
        var packer = new InventoryPackerModule();
        var engine = Engine(packer);
        packer.Settings.Folder = _folder;
        Assert.False(packer.Start(engine.Context));
        Assert.Contains("Default.AutoPack.utl", packer.Status);
    }

    // ------------------------------------------------------------------ looting

    [Fact]
    public void An_opened_chest_is_looted_by_the_profile_while_the_macro_is_off()
    {
        string path = Path.Combine(_folder, "loot.utl");
        WriteProfile("loot", NameRule("Gems", 1, "Sapphire"));
        var looter = new ContainerLooterModule();
        var engine = Engine(looter);
        looter.Settings.AutoLootChests = true;
        looter.Settings.UseLifeTankProfile = false;
        looter.Settings.ProfilePath = path;

        var chest = _host.Add(new WorldObject(0x7000_0010) { Name = "Ornate Chest", Type = ItemType.Misc });
        var gem = _host.AddToContainer(chest.Guid, Item("Sapphire", ItemType.Gem));
        var rock = _host.AddToContainer(chest.Guid, Item("Rock"));
        _host.Open(chest.Guid);
        _host.OpenGround.Add(chest);

        Run(engine, 0.5);
        Assert.Contains($"Move {gem.Guid:X} to {FakeBotHost.Me:X}", _host.Sent);
        Assert.DoesNotContain($"Move {rock.Guid:X} to {FakeBotHost.Me:X}", _host.Sent);
    }

    [Fact]
    public void A_metas_chest_is_looted_while_the_macro_runs()
    {
        string path = Path.Combine(_folder, "loot.utl");
        WriteProfile("loot", NameRule("Gems", 1, "Sapphire"));
        var looter = new ContainerLooterModule();
        var loot = new AcClient.Core.Automation.Loot.LootModule();
        var engine = Engine(looter, loot);
        looter.Settings.UseLifeTankProfile = false;
        looter.Settings.ProfilePath = path;
        engine.Start();

        var chest = _host.Add(new WorldObject(0x7000_0010) { Name = "Sturdy Coffer", Type = ItemType.Misc });
        var gem = _host.AddToContainer(chest.Guid, Item("Sapphire", ItemType.Gem));
        _host.Open(chest.Guid);
        _host.OpenGround.Add(chest);
        looter.ChestsForMeta = true;
        loot.Settings.EnableLooting = false;
        Run(engine, 0.5);
        Assert.DoesNotContain(_host.Sent, s => s.StartsWith("Move"));

        loot.Settings.EnableLooting = true;
        Run(engine, 0.5);
        Assert.Contains($"Move {gem.Guid:X} to {FakeBotHost.Me:X}", _host.Sent);
        Assert.Null(looter.Wants(_host, new WorldObject(1) { Name = "Corpse of Drudge" }, running: true)); // the looter's own work
    }

    [Fact]
    public void Storage_and_unlisted_containers_are_left_alone()
    {
        var looter = new ContainerLooterModule();
        _ = Engine(looter);
        looter.Settings.AutoLootChests = true;
        Assert.Null(looter.Wants(_host, new WorldObject(1) { Name = "Storage" }));
        Assert.Null(looter.Wants(_host, new WorldObject(2) { Name = "Barrel" }));
        Assert.False(looter.Wants(_host, new WorldObject(3) { Name = "Locked Vault" }));
    }

    // ------------------------------------------------------------------ tinkering

    [Theory]
    [InlineData("You determine that you have a 67 percent chance to succeed.", 60, true)]
    [InlineData("You determine that you have a 33.3 percent chance to succeed.", 60, false)]
    [InlineData("Do you want to join the fellowship?", 0, false)]
    public void The_tinkering_question_is_answered_at_or_above_the_minimum(string text, double minimum, bool answered)
    {
        var tinker = new TinkeringModule();
        _ = Engine(tinker);
        tinker.Settings.AutoClickYes = true;
        tinker.Settings.MinimumPercent = minimum;
        _host.RaiseQuestion(new ConfirmationRequest(ConfirmationRequest.Craft, 77, text));
        Assert.Equal(answered, _host.Sent.Contains("Confirm 77 yes"));
    }

    [Fact]
    public void Chances_with_decimals_are_read() =>
        Assert.Equal(33.3, TinkeringModule.Chance(new ConfirmationRequest(5, 1, "You determine that you have a 33.3 percent chance to succeed.")));

    // ------------------------------------------------------------------ search

    [Fact]
    public void Inventory_search_matches_names_case_ignored()
    {
        _host.Carry(Item("Sapphire", ItemType.Gem));
        _host.Carry(Item("Rock"));
        Assert.Equal(new[] { "Sapphire" }, InventorySearch.Find(_host, "sapph").Select(o => o.Name));
        Assert.Empty(InventorySearch.Find(_host, "(")); // a broken pattern finds nothing rather than failing
    }
}
