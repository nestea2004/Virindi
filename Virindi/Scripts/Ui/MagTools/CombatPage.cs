using AcClient.Core.Automation.MagTools.Combat;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Mag-Tools' combat tracker (after Mag-Tools by Mag-nus): every opponent fought, with killing
/// blows and damage taken and given, and for the one picked (or "All") the damage by element
/// and attack kind, evades, resists, crits, averages and maximums, and gear surges. The session
/// and the character's lifetime are kept apart.
/// </summary>
public partial class CombatTrackerPage : MagToolsPage
{
    public override string Title => "Combat";
    public override int Order => 10;

    private const string All = "\u0001All";

    private CombatTrackerModule _tracker = null!;
    private MenuTable _list = null!;
    private GridContainer _grid = null!;
    private GridContainer _summary = null!;
    private Label _heading = null!, _dps = null!;
    private Button _sessionButton = null!, _lifetimeButton = null!;
    private bool _lifetime, _dirty = true;
    private string _selected = All;

    private CombatBook Book => _lifetime ? _tracker.Lifetime : _tracker.Session;

    protected override void Build(Control content)
    {
        _tracker = Engine.Module<CombatTrackerModule>();
        _tracker.Changed += () => _dirty = true;
        if (MagToolsPreview.Active && _tracker.Session.Records.Count == 0) Sample(_tracker);

        var column = new VBoxContainer();
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 10);
        content.AddChild(column);

        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 10);
        _sessionButton = MenuKit.Button("Session", () => Show(false), min: 90);
        _lifetimeButton = MenuKit.Button("Lifetime", () => Show(true), min: 90);
        bar.AddChild(_sessionButton);
        bar.AddChild(_lifetimeButton);
        bar.AddChild(MenuKit.Button("Reset", () => { _tracker.Reset(_lifetime); _selected = All; _dirty = true; }, min: 80));
        bar.AddChild(MenuKit.Check("Keep lifetime totals", _tracker.Settings.KeepLifetime, on => { _tracker.Settings.KeepLifetime = on; Changed(); }));
        bar.AddChild(_dps = MenuKit.Text("", MenuKit.Muted));
        column.AddChild(bar);

        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 18);
        column.AddChild(row);

        _list = new MenuTable(("Opponent", 170), ("KB", 44), ("Taken", 76), ("Given", 0))
        {
            CustomMinimumSize = new Vector2(380, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _list.Selected += tag => { if (tag is string name) { _selected = name; FillDetail(); } };
        row.AddChild(_list);

        var detail = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        detail.AddThemeConstantOverride("separation", 8);
        row.AddChild(detail);
        detail.AddChild(_heading = MenuKit.Text("", MenuKit.Gold, bold: true));
        _grid = new GridContainer { Columns = 5 };
        _grid.AddThemeConstantOverride("h_separation", 14);
        _grid.AddThemeConstantOverride("v_separation", 2);
        detail.AddChild(_grid);
        _summary = new GridContainer { Columns = 3 };
        _summary.AddThemeConstantOverride("h_separation", 14);
        _summary.AddThemeConstantOverride("v_separation", 2);
        detail.AddChild(_summary);
        Show(false);
    }

    private void Show(bool lifetime)
    {
        _lifetime = lifetime;
        _sessionButton.Disabled = !lifetime;
        _lifetimeButton.Disabled = lifetime;
        _dirty = true;
        Refresh();
    }

    public override void Refresh()
    {
        _dps.Text = $"Per second (last {_tracker.Settings.DpsSeconds} s): given {_tracker.DamagePerSecond(true, Engine.Context.Now):0}, taken {_tracker.DamagePerSecond(false, Engine.Context.Now):0}";
        if (!_dirty) return;
        _dirty = false;
        FillList();
        FillDetail();
    }

    private void FillList()
    {
        _list.Clear();
        var book = Book;
        var total = book.Total();
        _list.Add(All, ("All", MenuKit.Gold), (Num(total.Kills), MenuKit.Gold), (Num(total.Received.Total.Damage), MenuKit.Gold), (Num(total.Given.Total.Damage), MenuKit.Gold));
        foreach (var (name, r) in book.Records.OrderByDescending(p => p.Value.Given.Total.Damage + p.Value.Received.Total.Damage).ThenBy(p => p.Key))
            _list.Add(name, (name, MenuKit.Ink), (Num(r.Kills), MenuKit.Value), (Num(r.Received.Total.Damage), MenuKit.Value), (Num(r.Given.Total.Damage), MenuKit.Value));
        if (_selected != All && !book.Records.ContainsKey(_selected)) _selected = All;
        _list.Select(_selected);
    }

    private void FillDetail()
    {
        var book = Book;
        var r = _selected == All ? book.Total() : book.Records.GetValueOrDefault(_selected) ?? new CombatRecord();
        _heading.Text = (_selected == All ? "Everything" : _selected) + (_lifetime ? " — lifetime" : " — this session");

        Clear(_grid);
        foreach (var head in new[] { "Damage", "Given wpn", "Given mag", "Taken wpn", "Taken mag" }) Cell(_grid, head, MenuKit.TableHead, bold: true);
        foreach (var element in Enum.GetValues<CombatElement>())
        {
            Cell(_grid, element == CombatElement.Bludgeon ? "Bludge" : element.ToString(), MenuKit.Muted);
            Cell(_grid, Dmg(r.Given.Find(AttackKind.MeleeMissile, element)), MenuKit.Value);
            Cell(_grid, Dmg(r.Given.Find(AttackKind.Magic, element)), MenuKit.Value);
            Cell(_grid, Dmg(r.Received.Find(AttackKind.MeleeMissile, element)), MenuKit.Value);
            Cell(_grid, Dmg(r.Received.Find(AttackKind.Magic, element)), MenuKit.Value);
        }
        Cell(_grid, "Total", MenuKit.Gold, bold: true);
        Cell(_grid, Num(r.Given.Of(AttackKind.MeleeMissile).Damage), MenuKit.Gold);
        Cell(_grid, Num(r.Given.Of(AttackKind.Magic).Damage), MenuKit.Gold);
        Cell(_grid, Num(r.Received.Of(AttackKind.MeleeMissile).Damage), MenuKit.Gold);
        Cell(_grid, Num(r.Received.Of(AttackKind.Magic).Damage), MenuKit.Gold);

        Clear(_summary);
        var given = r.Given.Total;
        var taken = r.Received.Total;
        foreach (var head in new[] { "", "Given", "Taken" }) Cell(_summary, head, MenuKit.TableHead, bold: true);
        Line("Attacks", Num(given.Attacks), Num(taken.Attacks));
        Line("Evaded", Num(r.Given.Of(AttackKind.MeleeMissile).Failed), Num(r.Received.Of(AttackKind.MeleeMissile).Failed));
        Line("Resisted", Num(r.Given.Of(AttackKind.Magic).Failed), Num(r.Received.Of(AttackKind.Magic).Failed));
        Line("Crits", Pct(given.Crits, given.Attacks - given.Failed), Pct(taken.Crits, taken.Attacks - taken.Failed));
        Line("Avg / max", AvgMax(given.AverageNormal, given.MaxNormal), AvgMax(taken.AverageNormal, taken.MaxNormal));
        Line("Crit avg / max", AvgMax(given.AverageCrit, given.MaxCrit), AvgMax(taken.AverageCrit, taken.MaxCrit));
        Line("Killing blows", Num(r.Kills), "");
        Line("Surges", $"{r.AetheriaSurges} aetheria, {r.CloakSurges} cloak", "");
    }

    private void Line(string label, string given, string taken)
    {
        Cell(_summary, label, MenuKit.Muted);
        Cell(_summary, given, MenuKit.Value);
        Cell(_summary, taken, MenuKit.Value);
    }

    private static void Cell(GridContainer grid, string text, Color colour, bool bold = false)
    {
        var label = MenuKit.Text(text, colour, bold);
        label.CustomMinimumSize = new Vector2(grid.Columns == 5 ? 78 : 130, 0);
        grid.AddChild(label);
    }

    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); }
    }

    private static string Num(long v) => v == 0 ? "" : v.ToString("#,##0");
    private static string Dmg(StatLine? l) => l is null || l.Damage == 0 ? "" : l.Damage.ToString("#,##0");
    private static string Pct(int part, int of) => part == 0 || of <= 0 ? "" : $"{part} ({100.0 * part / of:0}%)";
    private static string AvgMax(double avg, int max) => max == 0 ? "" : $"{avg:0} / {max:#,##0}";

    /// <summary>A short fight for the offline preview.</summary>
    private static void Sample(CombatTrackerModule t)
    {
        var at = DateTime.UtcNow;
        void Hit(bool mine, string who, AttackKind k, CombatElement e, int d, bool crit = false, bool fail = false) =>
            t.Add(new CombatEvent(mine, who, k, e, d, fail, crit), at);
        for (int i = 0; i < 12; i++) Hit(true, "Drudge Skulker", AttackKind.MeleeMissile, CombatElement.Slash, 60 + i * 7, crit: i % 5 == 0);
        Hit(true, "Drudge Skulker", AttackKind.MeleeMissile, CombatElement.Typeless, 0, fail: true);
        for (int i = 0; i < 4; i++) Hit(false, "Drudge Skulker", AttackKind.MeleeMissile, CombatElement.Pierce, 22 + i);
        t.Add(new CombatEvent(true, "Drudge Skulker", AttackKind.MeleeMissile, CombatElement.Typeless, 0, KillingBlow: true), at);
        for (int i = 0; i < 6; i++) Hit(true, "Mosswart Mumbler", AttackKind.Magic, CombatElement.Fire, 310 + i * 20, crit: i == 3);
        Hit(true, "Mosswart Mumbler", AttackKind.Magic, CombatElement.Typeless, 0, fail: true);
        Hit(false, "Mosswart Mumbler", AttackKind.Magic, CombatElement.Cold, 74);
        t.Add(new CombatEvent(true, "Mosswart Mumbler", AttackKind.Magic, CombatElement.Typeless, 0, KillingBlow: true), at);
        t.AddSurge(SurgeKind.Aetheria, "Mosswart Mumbler");
        Hit(false, "Lugian Launcher", AttackKind.MeleeMissile, CombatElement.Bludgeon, 108, crit: true);
        Hit(false, "Lugian Launcher", AttackKind.MeleeMissile, CombatElement.Typeless, 0, fail: true);
    }
}
