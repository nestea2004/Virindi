using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Dat.Spells;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's Buffs tab: what to keep up on the character (with each buff's spell and time left),
/// how and when to rebuff. Buffs for others are on the Fellows tab.
/// </summary>
public partial class BuffsPage : LifeTankPage
{
    public override string Title => "Buffs";
    public override int Order => 30;

    private RebuffModule _rebuff = null!;
    private MenuTable _buffs = null!;
    private Label _state = null!;
    private readonly Dictionary<string, (Label Spell, Label Time)> _rows = new(StringComparer.OrdinalIgnoreCase);
    private int _spellCount = -1, _knownCount = -1;

    protected override void Build(Control content)
    {
        BuffsUi.EnsureSpellTable(Driver);
        _rebuff = Engine.Module<RebuffModule>();
        var r = _rebuff.Settings;
        var (left, right) = BuffsUi.Columns(content, 330);

        left.AddChild(MenuKit.Heading("Rebuffing"));
        left.AddChild(MenuKit.Check("Keep my buffs up", r.EnableBuffing, on => { r.EnableBuffing = on; Changed(); }));
        left.AddChild(MenuKit.Check("Renew short buffs when starting", r.RebuffOnStart, on => { r.RebuffOnStart = on; Changed(); }));
        left.AddChild(MenuKit.Check("Masteries, Focus and Willpower first", r.MasteriesFirst, on => { r.MasteriesFirst = on; Changed(); }));
        left.AddChild(MenuKit.Check("Continuous buffing (a few at a time)", r.ContinuousBuffing, on => { r.ContinuousBuffing = on; Changed(); }));
        left.AddChild(BuffsUi.Level("Highest spell level", r.BuffsSpellsLevel, v => r.BuffsSpellsLevel = v, Changed));
        left.AddChild(BuffsUi.Slider("Renew with time left", 30, 900, 30, r.RebuffSecondsLeft, v => BuffsUi.TimeLeft(v), v => r.RebuffSecondsLeft = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Item buffs last", 5, 120, 5, r.RebuffInterval, BuffsUi.Minutes, v => r.RebuffInterval = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Buffs per turn (continuous)", 1, 10, 1, r.NumContinuousBuffs, v => $"{v:0}", v => r.NumContinuousBuffs = (int)v, Changed));
        if (Engine.TryModule<AcClient.Core.Automation.VTank.MaintenanceModule>() is { } supplies)
            left.AddChild(Check("Use buff food and gems", supplies.Settings.UseBuffConsumables, on => supplies.Settings.UseBuffConsumables = on));
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 10);
        buttons.AddChild(MenuKit.Button("Rebuff now", () => { _rebuff.ForceRebuff(); if (!Engine.Running) Engine.Start(); }));
        buttons.AddChild(_state = MenuKit.Text("", MenuKit.Value, bold: true));
        left.AddChild(buttons);

        right.AddChild(MenuKit.Heading("My buffs"));
        _buffs = new MenuTable(("", 34), ("Buff", 190), ("Spell", 200), ("Left", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 500) };
        right.AddChild(_buffs);
        RebuildRows();
    }

    private IBotHost Host => Engine.Host;

    /// <summary>The rows: every buff family the character knows, and any listed one it does not.</summary>
    private void RebuildRows()
    {
        var r = _rebuff.Settings;
        _spellCount = Host.BuffsSpellTable.Count;
        _knownCount = Host.Spellbook.Count;
        _buffs.Clear();
        _rows.Clear();
        var names = RebuffModule.SelfBuffFamilies(Host).Select(f => f.Name).ToList();
        // Listed buffs first, in casting order, then the rest the character could add.
        var ordered = _rebuff.Ordered().Concat(names.Where(n => !r.Buffs.Contains(n, StringComparer.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ordered)
        {
            string family = name;
            var check = new CheckBox { ButtonPressed = r.Buffs.Contains(family, StringComparer.OrdinalIgnoreCase), FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(22, 22) };
            check.Toggled += on =>
            {
                r.Buffs.RemoveAll(x => x.Equals(family, StringComparison.OrdinalIgnoreCase));
                if (on) r.Buffs.Add(family);
                Changed();
            };
            var spell = MenuKit.Text("", MenuKit.Muted);
            var time = MenuKit.Text("", MenuKit.Value);
            _buffs.Add(family, (check, null), (family, MenuKit.Ink), (spell, null), (time, null));
            _rows[family] = (spell, time);
        }
        if (_rows.Count == 0) _buffs.Add(null, ("", null), (_spellCount == 0 ? "No spell data yet" : "None known", MenuKit.Muted));

    }

    public override void Refresh()
    {
        BuffsUi.EnsureSpellTable(Driver);
        if (Host.BuffsSpellTable.Count != _spellCount || Host.Spellbook.Count != _knownCount) RebuildRows();
        var ctx = Engine.Context;
        var listed = _rebuff.Settings.Buffs;
        foreach (var (family, row) in _rows)
        {
            if (!listed.Contains(family, StringComparer.OrdinalIgnoreCase))
            {
                var spell = SpellCatalog.For(Host).Best(family, Host.Spellbook, _rebuff.Settings.BuffsSpellsLevel, self: true)
                    ?? (SpellCatalog.For(Host).Family(family, Host.Spellbook, self: false) is { OnWornItems: true } items ? items.Best(Host.Spellbook, _rebuff.Settings.BuffsSpellsLevel) : null);
                row.Spell.Text = spell?.Name ?? "";
                row.Time.Text = "";
                continue;
            }
            var s = _rebuff.StatusOf(ctx, family);
            row.Spell.Text = s.Spell?.Name ?? s.Note;
            row.Time.Text = s.Spell is null ? "" : BuffsUi.TimeLeft(s.Remaining) + (s.Due ? " (due)" : "");
            row.Time.AddThemeColorOverride("font_color", s.Due ? MenuKit.Warning : MenuKit.Value);
        }
        _state.Text = Engine.State == MacroState.Rebuff ? $"Buffing {_rebuff.Progress}/{_rebuff.ToCast}" : _rebuff.Forcing ? "Rebuff queued" : "";
    }
}
