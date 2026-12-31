using AcClient.Core.Automation.Combat;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's Monsters tab (clsUIMonsters): the monster list the macro fights by — whether to
/// attack each monster, the element it is weak to, which debuffs it takes and its priority.
/// The name field adds a monster and filters the list.
/// </summary>
public partial class MonstersPage : LifeTankPage
{
    public override string Title => "Monsters";
    public override string Tab => "Combat";
    public override int Order => 24;

    private CombatModule _combat = null!;
    private MenuTable _table = null!;
    private LineEdit _name = null!;
    private OptionButton _element = null!;
    private Label _count = null!;
    private VBoxContainer _details = null!;
    private bool _dirty;

    private static readonly string[] Elements = [.. Enum.GetNames<DamageElement>(), "Default"];

    private void MarkDirty() => _dirty = true;

    protected override void Build(Control content)
    {
        if (_combat is not null) _combat.MonsterListChanged -= MarkDirty;
        _combat = Engine.Module<CombatModule>();
        _combat.MonsterListChanged += MarkDirty;

        var column = new VBoxContainer();
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 10);
        content.AddChild(column);

        var add = new HBoxContainer();
        add.AddThemeConstantOverride("separation", 10);
        _name = MenuKit.Field("Monster name (also filters the list)", 300);
        _name.TextChanged += _ => Fill();
        _name.TextSubmitted += _ => Add();
        add.AddChild(_name);
        _element = new OptionButton { CustomMinimumSize = new Vector2(130, MenuKit.DropRow), FocusMode = FocusModeEnum.None };
        foreach (var e in Elements) _element.AddItem(e);
        add.AddChild(_element);
        add.AddChild(MenuKit.Button("Add", Add, min: 80));
        add.AddChild(MenuKit.Button("Delete", Delete, min: 80));
        column.AddChild(add);

        var options = new HBoxContainer();
        options.AddThemeConstantOverride("separation", 20);
        options.AddChild(MenuKit.Check("Add new monsters automatically", _combat.Settings.AutoAddMonster, on => { _combat.Settings.AutoAddMonster = on; Changed(); }));
        options.AddChild(MenuKit.Check("Attack monsters not on the list", _combat.Settings.AttackAny, on => { _combat.Settings.AttackAny = on; Changed(); }));
        options.AddChild(MenuKit.Check("Tougher monsters first", _combat.Settings.PriorityByLevel, on => { _combat.Settings.PriorityByLevel = on; _combat.RankByLevel(); Changed(); }));
        options.AddChild(_count = MenuKit.Text("", MenuKit.Muted));
        column.AddChild(options);

        _table = new MenuTable(("Attack", 120), ("Monster", 228), ("Element", 156), ("Vuln", 60), ("Yield", 60), ("Imperil", 74), ("Priority", 100))
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            RowHeight = 36,
        };
        _table.Selected += tag => { if (tag is MonsterEntry m) { _name.Text = m.Name; ShowRule(m); } };
        column.AddChild(_table);
        column.AddChild(_details = new VBoxContainer());
        Fill();
    }

    private void Fill()
    {
        var selected = _table.SelectedTag as MonsterEntry;
        _table.Clear();
        string filter = _name.Text.Trim();
        var list = _combat.Settings.Monsters
            .Where(m => filter.Length == 0 || m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var m in list)
        {
            var entry = m;
            var element = new OptionButton { CustomMinimumSize = new Vector2(130, 26), FocusMode = FocusModeEnum.None };
            foreach (var e in Elements) element.AddItem(e);
            element.Selected = entry.UseDefaultDamage ? Elements.Length - 1 : (int)entry.Element;
            element.ItemSelected += i => { SetElement(entry, (int)i); Edited(); };
            var attack = Choice(["Allow", "Skip", "Never"], entry.NeverAttack ? 2 : entry.Enabled ? 0 : 1, i =>
            {
                entry.NeverAttack = i == 2;
                entry.Enabled = i == 0;
                Edited();
            });
            attack.TooltipText = "Skip allows retaliation and Attack any. Never blocks both.";
            var priority = new SpinBox { MinValue = 0, MaxValue = 100, Step = 1, Value = entry.Priority, CustomMinimumSize = new Vector2(82, 30) };
            priority.TooltipText = "Higher goes first." + (entry.Level is int level ? $" Level {level}." : "") + " A number you set is kept, and beats the ones LifeTank sets.";
            priority.ValueChanged += v => { entry.Priority = (int)v; entry.PriorityByHand = true; Edited(); };
            _table.Add(entry,
                (attack, null),
                (entry.Name + (entry.Prefix ? "*" : ""), MenuKit.Ink),
                (element, null),
                (Box(entry.Vuln, v => entry.Vuln = v), null),
                (Box(entry.Yield, v => entry.Yield = v), null),
                (Box(entry.Imperil, v => entry.Imperil = v), null),
                (priority, null));
        }
        int all = _combat.Settings.Monsters.Count;
        _count.Text = list.Count == all ? $"{all} monsters" : $"{list.Count} of {all} monsters";
        if (selected is not null) _table.Select(selected);
        ShowRule(_table.SelectedTag as MonsterEntry);
    }

    private static void SetElement(MonsterEntry entry, int index)
    {
        entry.UseDefaultDamage = index == Elements.Length - 1;
        if (!entry.UseDefaultDamage) entry.Element = (DamageElement)index;
    }

    private static OptionButton Choice(string[] options, int selected, Action<int> changed)
    {
        var pick = new OptionButton { CustomMinimumSize = new Vector2(104, 30), FocusMode = FocusModeEnum.None };
        foreach (var text in options) pick.AddItem(text);
        pick.Selected = selected;
        pick.ItemSelected += i => changed((int)i);
        return pick;
    }

    private void ShowRule(MonsterEntry? entry)
    {
        foreach (var child in _details.GetChildren()) { _details.RemoveChild(child); child.QueueFree(); }
        if (entry is null)
        {
            _details.AddChild(MenuKit.Text("Select a monster name to edit matching, range and spell shapes.", MenuKit.Muted));
            return;
        }
        var line = SocialPageKit.Row(10);
        _details.AddChild(line);
        if (!entry.Name.Equals(Targeting.DefaultName, StringComparison.OrdinalIgnoreCase))
            line.AddChild(MenuKit.Check("Prefix", entry.Prefix, v => { entry.Prefix = v; Edited(); _dirty = true; }));
        line.AddChild(SocialPageKit.Number("Range", entry.Range, 0, 240, 0.5, v => { entry.Range = v; Edited(); }, "m"));
        void Shape(string title, bool? current, Action<bool?> set)
        {
            line.AddChild(SocialPageKit.Label(title));
            line.AddChild(Choice(["Inherit", "On", "Off"], current is null ? 0 : current.Value ? 1 : 2,
                i => { set(i == 0 ? null : i == 1); Edited(); }));
        }
        Shape("Ring", entry.Ring, v => entry.Ring = v);
        Shape("Streak", entry.Streak, v => entry.Streak = v);
        _details.AddChild(MenuKit.Text("Range caps attacks and debuffs. Set 0 to inherit. Exact names beat prefixes, then <DEFAULT>.", MenuKit.Muted));
    }

    private CheckBox Box(bool on, Action<bool> set)
    {
        var box = MenuKit.Check("", on, v => { set(v); Edited(); });
        box.CustomMinimumSize = new Vector2(24, 22);
        return box;
    }

    /// <summary>A cell changed: the macro sees it at once (UpdateMonstersInWorld) and the profile is saved.</summary>
    private void Edited()
    {
        _combat.Targets.MonstersChanged();
        Changed();
    }

    private void Add()
    {
        string name = _name.Text.Trim();
        if (name.Length == 0) return;
        if (_combat.Targets.ExactEntry(name) is null)
        {
            var entry = new MonsterEntry { Name = name };
            SetElement(entry, Math.Max(0, _element.Selected));
            _combat.Settings.Monsters.Add(entry);
            Edited();
        }
        Fill();
        _table.Select(_combat.Targets.ExactEntry(name));
        ShowRule(_table.SelectedTag as MonsterEntry);
    }

    private void Delete()
    {
        if (_table.SelectedTag is not MonsterEntry m) return;
        _combat.Settings.Monsters.Remove(m);
        Edited();
        _name.Text = "";
        Fill();
    }

    public override void Refresh()
    {
        if (!_dirty) return;
        _dirty = false;
        Fill();
    }
}
