using AcClient.Core.Automation.Loot;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// After the loot: the auto-salvager (LifeTank's salvage options on its Loot tab), fletching,
/// the rare tracker and the supply counters.
/// </summary>
public partial class SalvagePage : LifeTankPage
{
    public override string Title => "Salvage";
    public override int Order => 45;

    private SalvageModule _salvage = null!;
    private LootModule _loot = null!;
    private FletcherModule? _fletcher;
    private RareTrackerModule? _rares;
    private SupplyCounterModule? _supplies;
    private Label _salvageStatus = null!, _fletchStatus = null!, _supplyStatus = null!;
    private VBoxContainer _pendingRows = null!, _rareRows = null!;
    private int _shownPending = -1, _shownRares = -1;

    protected override void Build(Control content)
    {
        _salvage = Engine.Module<SalvageModule>();
        _loot = Engine.Module<LootModule>();
        _fletcher = Engine.TryModule<FletcherModule>();
        _rares = Engine.TryModule<RareTrackerModule>();
        _supplies = Engine.TryModule<SupplyCounterModule>();

        var columns = LootKit.Row(24);
        columns.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(columns);

        // ---- left: salvage
        var left = LootKit.Column(5);
        left.CustomMinimumSize = new Vector2(400, 0);
        columns.AddChild(left);
        var s = _salvage.Settings;
        left.AddChild(MenuKit.Heading("Auto-salvage"));
        left.AddChild(MenuKit.Check("Enable salvaging", s.EnableSalvage, v => { s.EnableSalvage = v; Changed(); }));
        left.AddChild(MenuKit.Check("Salvage every few items looted", s.SalvageFrequency, v => { s.SalvageFrequency = v; Changed(); }));
        left.AddChild(LootKit.Indented(LootKit.Number("Items between runs", s.SalvagerFrequency, 1, 500, v => { s.SalvagerFrequency = v; Changed(); }, 150)));
        left.AddChild(MenuKit.Check("Salvage every material in one run", s.EnableMultipleSalvage, v => { s.EnableMultipleSalvage = v; Changed(); }));
        left.AddChild(LootKit.Number("Combine work up to", s.SalvageSortWork, 1, 10, v => { s.SalvageSortWork = v; Changed(); }, 174));
        left.AddChild(LootKit.Labelled("Salvage tool", LootKit.Name(s.UstName, "Ust", v => { s.UstName = v.Length == 0 ? "Ust" : v; Changed(); }, 150), 174));
        left.AddChild(MenuKit.Text("Items the loot filters kept only for their material (Loot page,\nsalvage filters) are salvaged; nothing else in your packs is.", MenuKit.Muted));
        var buttons = LootKit.Row(10);
        buttons.AddChild(MenuKit.Button("Salvage now", () => { _salvage.ForceSalvage = true; Refresh(); }));
        buttons.AddChild(MenuKit.Button("Clear list", () => { foreach (var i in _salvage.Pending.ToList()) _salvage.RemoveFromSalvage(i.Guid); Refresh(); }));
        left.AddChild(buttons);
        _salvageStatus = MenuKit.Text("", MenuKit.Muted);
        left.AddChild(_salvageStatus);
        left.AddChild(MenuKit.Text("Waiting to be salvaged", MenuKit.TableHead, bold: true));
        var (pendingBox, pendingRows) = LootKit.List(150);
        pendingBox.SizeFlagsVertical = SizeFlags.ExpandFill;
        _pendingRows = pendingRows;
        left.AddChild(pendingBox);

        // ---- right: fletching, rares, supplies
        var right = LootKit.Column(5);
        columns.AddChild(right);
        if (_fletcher is { } fletcher)
        {
            var f = fletcher.Settings;
            right.AddChild(MenuKit.Heading("Fletching"));
            right.AddChild(MenuKit.Check("Fletch arrows when I run out (archers)", f.EnableFletching, v => { f.EnableFletching = v; Changed(); }));
            right.AddChild(LootKit.Labelled("Arrows", LootKit.Name(f.ArrowName, "e.g. Deadly Arrow", v => { f.ArrowName = v; Changed(); }, 220), 110));
            right.AddChild(LootKit.Labelled("Arrowheads", LootKit.Name(f.ArrowHeadName, "e.g. Deadly Arrowhead", v => { f.ArrowHeadName = v; Changed(); }, 220), 110));
            right.AddChild(LootKit.Labelled("Shafts", LootKit.Name(f.ArrowShaftName, "Arrowshaft", v => { f.ArrowShaftName = v; Changed(); }, 220), 110));
            right.AddChild(LootKit.Number("Fletch below", f.MinArrows, 1, 10000, v => { f.MinArrows = v; Changed(); }, 110));
            _fletchStatus = MenuKit.Text("", MenuKit.Muted);
            right.AddChild(_fletchStatus);
        }
        if (_rares is { } rares)
        {
            right.AddChild(MenuKit.Heading("Rares"));
            var row = LootKit.Row(16);
            row.AddChild(MenuKit.Check("Track rares", rares.Settings.Enabled, v => { rares.Settings.Enabled = v; Changed(); }));
            row.AddChild(MenuKit.Check("Others' too", rares.Settings.TrackOthers, v => { rares.Settings.TrackOthers = v; Changed(); }));
            right.AddChild(row);
            var (rareBox, rareRows) = LootKit.List(110);
            _rareRows = rareRows;
            right.AddChild(rareBox);
        }
        if (_supplies is { } supplies)
        {
            right.AddChild(MenuKit.Heading("Supplies used"));
            var row = LootKit.Row(10);
            _supplyStatus = MenuKit.Text("", MenuKit.Ink);
            _supplyStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(_supplyStatus);
            row.AddChild(MenuKit.Button("Reset", () => { supplies.Reset(); Refresh(); }, min: 70, low: true));
            right.AddChild(row);
        }
        Refresh();
    }

    public override void Refresh()
    {
        string ust = Driver.Host.PlayerGuid is null ? "" : _salvage.FindUst(Engine.Context) is null ? "  No Ust carried." : "";
        string state = Engine.Current == _salvage ? _salvage.StepText : _salvage.ForceSalvage ? "starting" : "idle";
        _salvageStatus.Text = $"Salvager: {state}. Items since the last salvage: {_loot.ItemsSinceSalvage}/{_salvage.Settings.SalvagerFrequency}.{ust}";

        var pending = _salvage.Pending.ToList();
        if (pending.Count != _shownPending)
        {
            _shownPending = pending.Count;
            LootKit.Clear(_pendingRows);
            if (pending.Count == 0) _pendingRows.AddChild(MenuKit.Text("Nothing yet.", MenuKit.Muted));
            foreach (var item in pending)
            {
                var row = LootKit.Row(6);
                var label = MenuKit.Text($"{item.Name}  ({AcClient.Core.World.Appraisal.AppraisalText.MaterialName(item.Material)}, work {item.Workmanship})", MenuKit.Ink);
                label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                row.AddChild(label);
                row.AddChild(MenuKit.Button("Keep", () => { _salvage.RemoveFromSalvage(item.Guid); Refresh(); }, min: 60, low: true));
                _pendingRows.AddChild(row);
            }
        }

        if (_fletcher is { } f)
            _fletchStatus.Text = Engine.Current == f ? $"Fletcher: {f.StepText}." : $"Fletched this session: {f.Fletched}.";

        if (_rares is { } rares && rares.Settings.Found.Count != _shownRares)
        {
            _shownRares = rares.Settings.Found.Count;
            LootKit.Clear(_rareRows);
            if (_shownRares == 0) _rareRows.AddChild(MenuKit.Text("No rares seen yet.", MenuKit.Muted));
            foreach (var r in Enumerable.Reverse(rares.Settings.Found))
                _rareRows.AddChild(MenuKit.Text($"{r.Time.ToLocalTime():MMM d HH:mm}  {(r.Mine ? "You" : r.Finder)}: {r.Item}", r.Mine ? MenuKit.Gold : MenuKit.Ink));
        }

        if (_supplies is { } s)
            _supplyStatus.Text = $"Tapers {s.TapersCount} ({s.TapersHour:0}/h)   Plats {s.PlatsCount} ({s.PlatsHour:0}/h)   Arrows {s.ArrowsCount} ({s.ArrowsHour:0}/h)";
    }
}
