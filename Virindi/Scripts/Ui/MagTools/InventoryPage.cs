using System.Globalization;
using AcClient.Core.Automation.MagTools.Inventory;
using AcClient.Core.Automation.MagTools.ItemInfo;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Supplies and profit (after Mag-Tools' inventory tracker by Mag-nus): what you carry and how
/// fast it goes, what your loot is worth per hour, the item info options, and an export.
/// </summary>
public partial class MagToolsInventoryPage : MagToolsPage
{
    public override string Title => "Inventory";
    public override int Order => 30;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private TrackerTable? _supplies, _profit;
    private Label? _status;
    private InventoryTrackerModule Tracker => Engine.Module<InventoryTrackerModule>();
    private ItemInfoModule Info => Engine.Module<ItemInfoModule>();

    /// <summary>Where the trackers keep their files: user://magtools.</summary>
    public static string DataFolder => ProjectSettings.GlobalizePath("user://magtools");

    private static readonly HashSet<AcClient.Core.Automation.BotEngine> Hooked = new();

    protected override void Build(Control content)
    {
        Driver.Host.MagToolsDataFolder ??= DataFolder;
        // Items you identify (the inspect window, a chat summary) get Mag-Tools' line in chat.
        if (Hooked.Add(Engine)) Inspect.InspectController.UserAppraising += guid => Engine.TryModule<ItemInfoModule>()?.UserAsked(guid);
        if (MagToolsPreview.Active) Sample();

        var t = Tracker.Settings;
        var i = Info.Settings;
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 20);
        columns.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(columns);

        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.7f };
        left.AddThemeConstantOverride("separation", 6);
        columns.AddChild(left);
        left.AddChild(MenuKit.Heading("Supplies"));
        _supplies = new TrackerTable(250, ("Item", 150, false), ("Count", 64, true), ("Use/h ~5m", 84, true), ("Use/h ~1h", 84, true), ("Left", 70, true));
        left.AddChild(_supplies);
        left.AddChild(MenuKit.Heading("Profit (MMD per hour)"));
        _profit = new TrackerTable(110, ("", 150, false), ("Worth", 90, true), ("~5m", 84, true), ("~1h", 84, true));
        left.AddChild(_profit);
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        buttons.AddChild(MenuKit.Button("Reset", () => { Tracker.Reset(); Refresh(); }, low: true));
        buttons.AddChild(MenuKit.Button("Export CSV", Export, 120, low: true));
        buttons.AddChild(MenuKit.Button("Open folder", () => OS.ShellOpen(DataFolder), 120, low: true));
        left.AddChild(buttons);
        _status = MenuKit.Text("", MenuKit.Muted);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        left.AddChild(_status);

        var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 4);
        columns.AddChild(right);
        right.AddChild(MenuKit.Heading("Count"));
        right.AddChild(MenuKit.Check("Track supplies", t.Enabled, on => { t.Enabled = on; Changed(); }));
        right.AddChild(MenuKit.Check("Potions and elixirs", t.TrackPotions, on => { t.TrackPotions = on; Changed(); }));
        right.AddChild(MenuKit.Check("Arrows and other ammo", t.TrackAmmo, on => { t.TrackAmmo = on; Changed(); }));
        right.AddChild(MenuKit.Check("Keys", t.TrackKeys, on => { t.TrackKeys = on; Changed(); }));
        right.AddChild(MenuKit.Check("Keep an inventory log", t.LogInventory, on => { t.LogInventory = on; Changed(); }));
        var extra = MenuKit.Field("More items to count (comma separated)");
        extra.Text = string.Join(", ", t.ExtraItems);
        extra.TextSubmitted += _ => SaveExtra(extra.Text);
        extra.FocusExited += () => SaveExtra(extra.Text);
        right.AddChild(extra);

        right.AddChild(MenuKit.Heading("Item info"));
        right.AddChild(MenuKit.Check("Print items I identify", i.Enabled, on => { i.Enabled = on; Changed(); }));
        right.AddChild(MenuKit.Check("Show value and burden", i.ShowValueAndBurden, on => { i.ShowValueAndBurden = on; Changed(); }));
        right.AddChild(MenuKit.Check("Show every spell", i.ShowAllSpells, on => { i.ShowAllSpells = on; Changed(); }));
        right.AddChild(MenuKit.Check("Print kept items in corpses", i.ShowKeptCorpseItems, on => { i.ShowKeptCorpseItems = on; Changed(); }));
        var note = MenuKit.Text("With a VTank loot profile in use, lines start with +(rule) when a rule keeps the item.", MenuKit.Muted);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(note);
        Refresh();
    }

    private void SaveExtra(string text)
    {
        Tracker.Settings.ExtraItems = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        Changed();
    }

    private void Export()
    {
        string? path = InventoryExporter.Export(Driver.Host, DateTime.Now);
        if (_status is not null) _status.Text = path is null ? "Couldn't write the export." : "Exported to " + path;
    }

    private static string Rate(double? perHour, bool _) =>
        perHour is not double r || Math.Abs(r) < 0.05 ? "" : r.ToString(Math.Abs(r) >= 100 ? "N0" : "N1", Inv);

    public override void Refresh()
    {
        if (_supplies is null || _profit is null) return;
        var now = Engine.Context.Now == default ? DateTime.UtcNow : Engine.Context.Now;
        _supplies.Set(Tracker.Supplies.Select(s =>
        {
            var left = s.TimeLeft(now, InventoryTrackerModule.Long);
            string leftText = left is { } l ? (l == TimeSpan.Zero ? "out" : l > TimeSpan.FromDays(9) ? "" : TrackerTable.Span(l)) : "";
            Color? colour = s.Count == 0 ? MenuKit.Disabled : left is { } soon && soon < TimeSpan.FromMinutes(30) && soon > TimeSpan.Zero ? MenuKit.Warning : null;
            return (new[]
            {
                s.Name, s.Count.ToString("N0", Inv), Rate(s.UsePerHour(now, InventoryTrackerModule.Short), true),
                Rate(s.UsePerHour(now, InventoryTrackerModule.Long), true), leftText,
            }, colour);
        }), "Nothing counted yet: tapers, scarabs, mana stones, kits, notes and salvage show here.");
        _profit.Set(Tracker.Values.Select(v => (new[]
        {
            v.Name, InventoryTrackerModule.Mmd(v.Value),
            v.PerHour(now, InventoryTrackerModule.Short) is double a && Math.Abs(a) >= 12_500 ? InventoryTrackerModule.Mmd(a) : "",
            v.PerHour(now, InventoryTrackerModule.Long) is double b && Math.Abs(b) >= 12_500 ? InventoryTrackerModule.Mmd(b) : "",
        }, v.Name == "Net Profit" ? (Color?)MenuKit.Value : null)));
    }

    /// <summary>The preview's made-up supplies: a half hour of hunting.</summary>
    private void Sample()
    {
        var start = DateTime.UtcNow.AddMinutes(-30);
        WorldObject Item(uint g, string name, ItemType type, int stack, int value = 0, EquipMask ammo = 0) =>
            new(g) { Name = name, Type = type, Details = { StackSize = stack, Value = value, ValidLocations = ammo } };
        Tracker.Reset();
        Tracker.Scan(start, [Item(1, "Prismatic Taper", ItemType.SpellComponents, 600, 12_000), Item(2, "Major Mana Stone", ItemType.ManaStone, 8),
            Item(3, "Healing Elixir", ItemType.Food, 40), Item(4, "Deadly Arrow", ItemType.MissileWeapon, 1500, 0, EquipMask.MissileAmmo),
            Item(5, "Trade Note (250,000)", ItemType.PromissoryNote, 4, 1_000_000), Item(6, "Pyreals", ItemType.Money, 25000, 25000)]);
        Tracker.Scan(DateTime.UtcNow.AddSeconds(-1), [Item(1, "Prismatic Taper", ItemType.SpellComponents, 410, 8_200), Item(2, "Major Mana Stone", ItemType.ManaStone, 7),
            Item(3, "Healing Elixir", ItemType.Food, 22), Item(4, "Deadly Arrow", ItemType.MissileWeapon, 640, 0, EquipMask.MissileAmmo),
            Item(5, "Trade Note (250,000)", ItemType.PromissoryNote, 6, 1_500_000), Item(6, "Pyreals", ItemType.Money, 61000, 61000),
            Item(7, "Salvaged Gold", ItemType.TinkeringMaterial, 1, 9000)]);
    }
}
