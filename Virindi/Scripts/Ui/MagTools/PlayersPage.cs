using AcClient.Core.Automation.MagTools.Players;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>Every player seen on this server, when and where last (after Mag-Tools' player tracker by Mag-nus).</summary>
public partial class MagToolsPlayersPage : MagToolsPage
{
    public override string Title => "Players";
    public override int Order => 50;

    private TrackerTable? _table;
    private Label? _count;
    private string _filter = "";
    private PlayerTrackerModule Tracker => Engine.Module<PlayerTrackerModule>();

    protected override void Build(Control content)
    {
        Driver.Host.MagToolsDataFolder ??= MagToolsInventoryPage.DataFolder;
        if (MagToolsPreview.Active && Tracker.Players.Count == 0) Sample();
        var s = Tracker.Settings;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(column);

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 14);
        top.AddChild(MenuKit.Check("Track players", s.Enabled, on => { s.Enabled = on; Changed(); }));
        var filter = MenuKit.Field("Find a player", 240);
        filter.TextChanged += text => { _filter = text.Trim(); Refresh(); };
        top.AddChild(filter);
        _count = MenuKit.Text("", MenuKit.Muted);
        top.AddChild(_count);
        column.AddChild(top);

        _table = new TrackerTable(0, ("Player", 230, false), ("Last seen", 90, true), ("Where", 200, false), ("Block", 56, false));
        _table.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(_table);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        buttons.AddChild(MenuKit.Button("Clear", () => { Tracker.Clear(); Refresh(); }, low: true));
        buttons.AddChild(MenuKit.Text("Kept per server, for all your characters there.", MenuKit.Muted));
        column.AddChild(buttons);
        Refresh();
    }

    public override void Refresh()
    {
        if (_table is null) return;
        var now = Engine.Context.Now == default ? DateTime.UtcNow : Engine.Context.Now;
        var all = Tracker.Players;
        var shown = all.Where(p => _filter.Length == 0 || p.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (_count is not null) _count.Text = shown.Count == all.Count ? $"{all.Count} seen" : $"{shown.Count} of {all.Count}";
        _table.Set(shown.Select(p => (new[] { p.Name, TrackerTable.Span(now - p.LastSeen), p.Coords, p.Landblock },
            now - p.LastSeen < TimeSpan.FromMinutes(2) ? (Color?)MenuKit.Value : null)), "No one seen yet.");
    }

    private void Sample()
    {
        var now = DateTime.UtcNow;
        string[] names = ["Ardent Shield", "Mira of Yaraq", "Old Torvald", "Sela Brightwood", "Quiet Ketil"];
        for (int i = 0; i < names.Length; i++)
            Tracker.Add(new TrackedPlayer { Name = names[i], Guid = 0x50000010u + (uint)i, FirstSeen = now.AddDays(-i), LastSeen = now.AddMinutes(-i * 37),
                Cell = 0xA9B40011u + (uint)(i << 16), X = 40 + i * 20, Y = 60 });
    }
}
