using AcClient.Core.Automation.MagTools.Corpses;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// The corpses remembered (after Mag-Tools' corpse tracker by Mag-nus): your own deaths for a
/// week, and what you killed (or every corpse) for two hours, with where to find them.
/// </summary>
public partial class MagToolsCorpsesPage : MagToolsPage
{
    public override string Title => "Corpses";
    public override int Order => 40;

    private TrackerTable? _table;
    private CorpseTrackerModule Tracker => Engine.Module<CorpseTrackerModule>();

    protected override void Build(Control content)
    {
        Driver.Host.MagToolsDataFolder ??= MagToolsInventoryPage.DataFolder;
        if (MagToolsPreview.Active && Tracker.Corpses.Count == 0) Sample();
        var s = Tracker.Settings;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(column);

        var options = new HBoxContainer();
        options.AddThemeConstantOverride("separation", 18);
        options.AddChild(MenuKit.Check("Track corpses", s.Enabled, on => { s.Enabled = on; Changed(); }));
        options.AddChild(MenuKit.Check("What I killed", s.TrackMyKills, on => { s.TrackMyKills = on; Changed(); }));
        options.AddChild(MenuKit.Check("Every corpse", s.TrackAllCorpses, on => { s.TrackAllCorpses = on; Changed(); }));
        column.AddChild(options);

        _table = new TrackerTable(0, ("Corpse", 220, false), ("Seen", 70, true), ("Where", 190, false), ("Block", 56, false), ("Opened", 64, false));
        _table.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(_table);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        buttons.AddChild(MenuKit.Button("Clear", () => { Tracker.Clear(); Refresh(); }, low: true));
        buttons.AddChild(MenuKit.Text("Your corpses are kept a week, others two hours. Kept per character in the data folder.", MenuKit.Muted));
        column.AddChild(buttons);
        Refresh();
    }

    public override void Refresh()
    {
        if (_table is null) return;
        var now = Engine.Context.Now == default ? DateTime.UtcNow : Engine.Context.Now;
        _table.Set(Tracker.Corpses.Select(c => (new[]
        {
            c.Name, TrackerTable.Span(now - c.Seen), c.Coords, c.Landblock, c.Opened ? "Yes" : "",
        }, c.Mine ? (Color?)MenuKit.Gold : c.Opened ? MenuKit.Muted : null)), "No corpses tracked. Yours are noted where they fall.");
    }

    private void Sample()
    {
        var now = DateTime.UtcNow;
        Tracker.Add(new TrackedCorpse { Guid = 1, Name = "Corpse of Aerin", Seen = now.AddHours(-3), Cell = 0xA9B4001F, X = 120, Y = 80, Mine = true });
        Tracker.Add(new TrackedCorpse { Guid = 2, Name = "Corpse of Drudge Skulker", Seen = now.AddMinutes(-4), Cell = 0xA9B40011, X = 14, Y = 30, Opened = true });
        Tracker.Add(new TrackedCorpse { Guid = 3, Name = "Corpse of Banderling Raider", Seen = now.AddMinutes(-1), Cell = 0xA9B5000A, X = 60, Y = 20 });
    }
}
