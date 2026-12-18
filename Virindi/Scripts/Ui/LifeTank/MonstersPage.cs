using AcClient.Core.Automation.Combat;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's Monsters tab (clsUIMonsters): the monster list the macro fights by — whether to
/// attack each monster, the element it is weak to, which debuffs it takes and its priority (1-4).
/// The name field adds a monster and filters the list.
/// </summary>
public partial class MonstersPage : LifeTankPage
{
    public override string Title => "Monsters";
    public override int Order => 25;

    private CombatModule _combat = null!;
    private MenuTable _table = null!;
    private LineEdit _name = null!;
    private OptionButton _element = null!;
    private Label _count = null!;
    private bool _dirty;

    private static readonly string[] Elements = DamageElements.Physical.Select(e => e.ToString()).ToArray();

    protected override void Build(Control content)
    {
        _combat = Engine.Module<CombatModule>();
        _combat.MonsterListChanged += () => _dirty = true;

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
        options.AddChild(_count = MenuKit.Text("", MenuKit.Muted));
        column.AddChild(options);

        _table = new MenuTable(("Attack", 70), ("Monster", 300), ("Element", 160), ("Vuln", 60), ("Yield", 60), ("Imperil", 70), ("Priority", 70))
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _table.Selected += tag => { if (tag is MonsterEntry m) _name.Text = m.Name; };
        column.AddChild(_table);
        Fill();
    }

    private void Fill()
    {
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
            element.Selected = Math.Max(0, Array.IndexOf(DamageElements.Physical, entry.Element));
            element.ItemSelected += i => { entry.Element = DamageElements.Physical[i]; Edited(); };
            var priority = MenuKit.Button(entry.Priority.ToString(), null, min: 44, low: true);
            priority.CustomMinimumSize = new Vector2(44, 26);
            priority.Pressed += () => { entry.Priority = entry.Priority % 4 + 1; priority.Text = entry.Priority.ToString(); Edited(); };
            _table.Add(entry,
                (Box(entry.Enabled, v => entry.Enabled = v), null),
                (entry.Name, entry.Enabled ? MenuKit.Ink : MenuKit.Disabled),
                (element, null),
                (Box(entry.Vuln, v => entry.Vuln = v), null),
                (Box(entry.Yield, v => entry.Yield = v), null),
                (Box(entry.Imperil, v => entry.Imperil = v), null),
                (priority, null));
        }
        int all = _combat.Settings.Monsters.Count;
        _count.Text = list.Count == all ? $"{all} monsters" : $"{list.Count} of {all} monsters";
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
        if (_combat.Targets.Entry(name) is null)
        {
            _combat.Settings.Monsters.Add(new MonsterEntry { Name = name, Element = DamageElements.Physical[Math.Max(0, _element.Selected)] });
            Edited();
        }
        Fill();
        _table.Select(_combat.Targets.Entry(name));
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
