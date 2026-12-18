using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.World;
using Godot;
using Virindi.Ui.LifeTank;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Mag-Tools' item tools (after Mag-Tools by Mag-nus): mana recharging, vendor and trade
/// automation by VTank profiles, the pack sorter, the hand looter, inventory search and the
/// tinkering helper, a section each.
/// </summary>
public partial class ToolsPage : MagToolsPage
{
    public override string Title => "Tools";
    public override int Order => 70;

    private ManaRechargerModule? _mana;
    private AutoBuySellModule? _vendor;
    private AutoTradeModule? _trade;
    private InventoryPackerModule? _packer;
    private ContainerLooterModule? _looter;
    private TinkeringModule? _tinker;

    private Label _manaStatus = null!, _vendorStatus = null!, _tradeStatus = null!, _packStatus = null!, _lootStatus = null!, _tinkerStatus = null!, _found = null!;
    private VBoxContainer _searchRows = null!, _tinkerRows = null!;
    private Label _description = null!;
    private OptionButton _tinkerPick = null!;
    private readonly List<uint> _pickable = new();
    private string _pattern = "";
    private string _shownTinker = "";

    protected override void Build(Control content)
    {
        _mana = Engine.TryModule<ManaRechargerModule>();
        _vendor = Engine.TryModule<AutoBuySellModule>();
        _trade = Engine.TryModule<AutoTradeModule>();
        _packer = Engine.TryModule<InventoryPackerModule>();
        _looter = Engine.TryModule<ContainerLooterModule>();
        _tinker = Engine.TryModule<TinkeringModule>();

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(scroll);
        var columns = LootKit.Row(24);
        columns.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(columns);
        var left = LootKit.Column(4);
        left.CustomMinimumSize = new Vector2(400, 0);
        var right = LootKit.Column(4);
        right.CustomMinimumSize = new Vector2(390, 0);
        right.SizeFlagsHorizontal = SizeFlags.Fill;
        left.SizeFlagsHorizontal = SizeFlags.Fill;
        columns.AddChild(left);
        columns.AddChild(right);

        BuildMana(left);
        BuildVendor(left);
        BuildTrade(left);
        BuildPacking(left);
        BuildLooter(right);
        BuildSearch(right);
        BuildTinkering(right);
        var credit = MenuKit.Text("After Mag-Tools by Mag-nus. Vendor, trader and AutoPack profiles are VTank .utl files in the profile folder, named after the vendor, the trader or \"<character>.AutoPack\" (else \"Default.AutoPack\").", MenuKit.Muted);
        credit.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        credit.CustomMinimumSize = new Vector2(380, 0);
        left.AddChild(credit);
        Refresh();
    }

    private static Label Status(VBoxContainer into)
    {
        var label = MenuKit.Text("", MenuKit.Muted);
        into.AddChild(label);
        return label;
    }

    private void BuildMana(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Mana recharge"));
        if (_mana is not { } mana) return;
        col.AddChild(MenuKit.Check("Recharge when an item is low on mana", mana.Settings.AutoRecharge, v => { mana.Settings.AutoRecharge = v; Changed(); }));
        var row = LootKit.Row();
        row.AddChild(MenuKit.Button("Recharge now", () => mana.Start(Engine.Context)));
        _manaStatus = MenuKit.Text("", MenuKit.Muted);
        row.AddChild(_manaStatus);
        col.AddChild(row);
    }

    private void BuildVendor(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Vendors"));
        if (_vendor is not { } vendor) return;
        var s = vendor.Settings;
        col.AddChild(MenuKit.Check("Buy and sell by \"<vendor name>.utl\"", s.Enabled, v => { s.Enabled = v; Changed(); }));
        col.AddChild(LootKit.Indented(MenuKit.Check("Test mode: only list what it would do", s.TestMode, v => { s.TestMode = v; Changed(); })));
        col.AddChild(LootKit.Labelled("Profile folder", LootKit.Name(s.Folder, ItemProfiles.DefaultFolder, v => { s.Folder = v; if (_trade is { } t) t.Settings.Folder = v; if (_packer is { } p) p.Settings.Folder = v; Changed(); }, 250), 110));
        _vendorStatus = Status(col);
    }

    private void BuildTrade(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Trades"));
        if (_trade is not { } trade) return;
        var s = trade.Settings;
        col.AddChild(MenuKit.Check("Accept when these players accept", s.AutoAccept, v => { s.AutoAccept = v; Changed(); }));
        col.AddChild(LootKit.Indented(LootKit.Name(string.Join(", ", s.Whitelist), "names or patterns, comma separated", v =>
        {
            s.Whitelist = v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            Changed();
        }, 330)));
        col.AddChild(MenuKit.Check("Add what \"<partner>.utl\" keeps when a trade opens", s.AutoAdd, v => { s.AutoAdd = v; Changed(); }));
        _tradeStatus = Status(col);
    }

    private void BuildPacking(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Packs"));
        if (_packer is not { } packer) return;
        var row = LootKit.Row();
        row.AddChild(MenuKit.Button("Auto pack", () => { packer.Start(Engine.Context); Refresh(); }));
        row.AddChild(MenuKit.Button("Stack all", () => { packer.Start(Engine.Context, stackOnly: true); Refresh(); }));
        col.AddChild(row);
        col.AddChild(MenuKit.Text("Keep Up To N rules name the packs: a digit each, 0 the main pack,\n1-7 side packs from the top. Also \"/mt autopack\".", MenuKit.Muted));
        _packStatus = Status(col);
    }

    private void BuildLooter(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Looting what I open (macro off)"));
        if (_looter is not { } looter) return;
        var s = looter.Settings;
        var row = LootKit.Row(16);
        row.AddChild(MenuKit.Check("Corpses", s.AutoLootCorpses, v => { s.AutoLootCorpses = v; Changed(); }));
        row.AddChild(MenuKit.Check("Chests", s.AutoLootChests, v => { s.AutoLootChests = v; Changed(); }));
        row.AddChild(MenuKit.Check("My corpse (all)", s.AutoLootMyCorpses, v => { s.AutoLootMyCorpses = v; Changed(); }));
        col.AddChild(row);
        col.AddChild(MenuKit.Check("Take salvage", s.LootSalvage, v => { s.LootSalvage = v; Changed(); }));
        col.AddChild(MenuKit.Check("Use LifeTank's loot profile (Loot page)", s.UseLifeTankProfile, v => { s.UseLifeTankProfile = v; Changed(); }));
        col.AddChild(LootKit.Labelled("Else profile", LootKit.Name(s.ProfilePath, @"C:\...\Loot.utl", v => { s.ProfilePath = v; Changed(); }, 270), 110));
        _lootStatus = Status(col);
    }

    private void BuildSearch(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Find items"));
        var row = LootKit.Row();
        var field = LootKit.Name("", "pattern, e.g. Epic|Major", v => { _pattern = v; ShowSearch(); }, 260);
        row.AddChild(field);
        _found = MenuKit.Text("", MenuKit.Muted);
        row.AddChild(_found);
        col.AddChild(row);
        var (box, rows) = LootKit.List(110);
        _searchRows = rows;
        col.AddChild(box);
        _description = MenuKit.Text("", MenuKit.Ink, size: 13);
        _description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _description.CustomMinimumSize = new Vector2(380, 0);
        col.AddChild(_description);
        ShowSearch();
    }

    private void ShowSearch()
    {
        LootKit.Clear(_searchRows);
        if (MagToolsPreview.Active)
        {
            foreach (var (name, where) in new[] { ("Major Strength Gold Ring", "Main pack"), ("Epic Coordination Necklace", "Pack 2"), ("Salvaged Iron (W10)", "Pack 3") })
                _searchRows.AddChild(SearchRow(name, where, () => _description.Text = name + "\nSample item (preview)."));
            _found.Text = "3 found";
            return;
        }
        var items = InventorySearch.Find(Host, _pattern);
        foreach (var o in items.Take(200))
        {
            var item = o;
            _searchRows.AddChild(SearchRow(o.Name, PackName(o.ContainerId), () => _description.Text = InventorySearch.Describe(Host, item)));
        }
        _found.Text = $"{items.Count} found";
    }

    private string PackName(uint container)
    {
        if (container == Host.PlayerGuid) return "Main pack";
        var packs = ItemToolsHostInfo.Packs(Host);
        int i = packs.ToList().IndexOf(container);
        return i > 0 ? $"Pack {i}" : (Host.Find(container)?.Name ?? "");
    }

    private static Control SearchRow(string name, string where, Action clicked)
    {
        var row = LootKit.Row(8);
        var button = new Button { Text = name, Flat = true, Alignment = HorizontalAlignment.Left, SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        button.AddThemeColorOverride("font_color", MenuKit.Ink);
        button.Pressed += clicked;
        row.AddChild(button);
        row.AddChild(MenuKit.Text(where, MenuKit.Muted, size: 13));
        return row;
    }

    private void BuildTinkering(VBoxContainer col)
    {
        col.AddChild(MenuKit.Heading("Tinkering"));
        if (_tinker is not { } tinker) return;
        var s = tinker.Settings;
        var yes = LootKit.Row();
        yes.AddChild(MenuKit.Check("Answer Yes at or above", s.AutoClickYes, v => { s.AutoClickYes = v; Changed(); }));
        yes.AddChild(LootKit.Spin(s.MinimumPercent, 0, 100, v => { s.MinimumPercent = v; Changed(); }, 80));
        yes.AddChild(MenuKit.Text("% chance", MenuKit.Ink));
        col.AddChild(yes);
        var appraise = LootKit.Row();
        appraise.AddChild(LootKit.Choice(TinkeringModule.Materials, Array.IndexOf(TinkeringModule.Materials, s.Material), i => { s.Material = TinkeringModule.Materials[i]; Changed(); }, 140));
        appraise.AddChild(MenuKit.Button("Appraise salvage", () => tinker.Start(Engine.Context), 140));
        appraise.AddChild(MenuKit.Button("Stop", tinker.Stop, 60));
        col.AddChild(appraise);
        var add = LootKit.Row();
        _tinkerPick = new OptionButton { CustomMinimumSize = new Vector2(260, 28), FocusMode = FocusModeEnum.None };
        add.AddChild(_tinkerPick);
        add.AddChild(MenuKit.Button("Add", () =>
        {
            if (_tinkerPick.Selected >= 0 && _tinkerPick.Selected < _pickable.Count) tinker.Add(Engine.Context, _pickable[_tinkerPick.Selected]);
            Refresh();
        }, 60));
        col.AddChild(add);
        var (box, rows) = LootKit.List(90);
        _tinkerRows = rows;
        col.AddChild(box);
        _tinkerStatus = Status(col);
    }

    private void ShowTinkering()
    {
        if (_tinker is not { } tinker) return;
        var lines = new List<(uint Guid, string Text)>();
        if (MagToolsPreview.Active)
            lines.AddRange([(0, "Olthoi Amuli Leggings   work 8   tinks 3"), (0, "Heavy Crossbow   work 6   tinks 0")]);
        foreach (uint guid in tinker.Items)
        {
            if (Host.Find(guid) is not { } o) continue;
            var (work, tinks) = TinkeringModule.Info(Host, o);
            lines.Add((guid, $"{o.Name}   work {(work is { } w ? w.ToString("0.##") : "?")}   tinks {(tinks?.ToString() ?? "?")}"));
        }
        string key = string.Join("|", lines.Select(l => l.Text));
        if (key != _shownTinker)
        {
            _shownTinker = key;
            LootKit.Clear(_tinkerRows);
            foreach (var (guid, text) in lines)
            {
                var row = LootKit.Row(8);
                var label = MenuKit.Text(text, MenuKit.Ink, size: 13);
                label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                row.AddChild(label);
                uint g = guid;
                if (g != 0) row.AddChild(MenuKit.Button("x", () => { tinker.Remove(g); Refresh(); }, 28, low: true));
                _tinkerRows.AddChild(row);
            }
        }
        // Carried tinkerables not yet listed, for the Add choice.
        var pick = MagToolsPreview.Active
            ? new List<(uint, string)> { (0, "Olthoi Amuli Leggings") }
            : Host.LootCarried().Where(o => TinkeringModule.Tinkerable(o) && !tinker.Items.Contains(o.Guid)).Select(o => (o.Guid, o.Name)).ToList();
        if (!pick.Select(p => p.Item1).SequenceEqual(_pickable) || _tinkerPick.ItemCount != pick.Count)
        {
            _pickable.Clear();
            _tinkerPick.Clear();
            foreach (var (g, n) in pick) { _pickable.Add(g); _tinkerPick.AddItem(n); }
        }
        _tinkerStatus.Text = (tinker.Appraising ? "Appraising salvage...  " : "") + (tinker.LastChance == "" ? "" : "Last chance: " + tinker.LastChance);
    }

    public override void Refresh()
    {
        if (_manaStatus is not null && _mana is { } mana) _manaStatus.Text = mana.Running ? "Recharging..." : "";
        if (_vendorStatus is not null && _vendor is { } vendor) _vendorStatus.Text = vendor.Status;
        if (_tradeStatus is not null && _trade is { } trade) _tradeStatus.Text = trade.Status;
        if (_packStatus is not null && _packer is { } packer) _packStatus.Text = packer.Running ? packer.Status + "..." : packer.Status;
        if (_lootStatus is not null && _looter is { } looter)
            _lootStatus.Text = MagToolsPreview.Active ? "Preview: nothing open" : Engine.Running ? "LifeTank is running: its looter handles loot" : looter.Status;
        if (_tinkerRows is not null) ShowTinkering();
    }
}
