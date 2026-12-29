using AcClient.Core.Automation.Loot;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>LifeTank's own loot rules: the simple things to keep, and the armor, weapon, wand and salvage filters.</summary>
public partial class LootRulesPage : LootSettingsPage
{
    public override string Title => "My rules";
    public override int Order => 42;

    private VBoxContainer _filterRows = null!, _editor = null!;
    private Label _unused = null!;
    private LootFilter? _selected;

    private static readonly (string Name, EquipMask Mask)[] Coverages =
    {
        ("Any", EquipMask.None), ("Head", EquipMask.HeadWear), ("Chest", EquipMask.ChestArmor), ("Abdomen", EquipMask.AbdomenArmor),
        ("Upper arms", EquipMask.UpperArmArmor), ("Lower arms", EquipMask.LowerArmArmor), ("Hands", EquipMask.HandWear),
        ("Upper legs", EquipMask.UpperLegArmor), ("Lower legs", EquipMask.LowerLegArmor), ("Feet", EquipMask.FootWear),
        ("Shield", EquipMask.Shield),
    };

    private static readonly LootWeaponType[] WeaponTypes =
    {
        LootWeaponType.Any, LootWeaponType.AnyMelee, LootWeaponType.AnyMissile, LootWeaponType.Sword, LootWeaponType.Axe, LootWeaponType.Mace,
        LootWeaponType.Spear, LootWeaponType.Dagger, LootWeaponType.Staff, LootWeaponType.Unarmed, LootWeaponType.TwoHanded,
        LootWeaponType.Bow, LootWeaponType.Crossbow, LootWeaponType.Thrown,
    };

    private static readonly LootDamageType[] Elements =
    {
        LootDamageType.Any, LootDamageType.Slash, LootDamageType.Pierce, LootDamageType.Slash | LootDamageType.Pierce, LootDamageType.Bludgeon,
        LootDamageType.Cold, LootDamageType.Fire, LootDamageType.Acid, LootDamageType.Lightning, LootDamageType.Nether,
    };

    protected override void Build(Control content)
    {
        _selected = null;
        var (left, right) = BuffsUi.Columns(content, 330);
        left.AddChild(_unused = MenuKit.Text("A VTank profile is in use, so these rules aren't.", MenuKit.Warning));
        _unused.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        left.AddChild(MenuKit.Heading("Keep"));
        left.AddChild(Check("Items with major / minor spells", S.LootAny, v => S.LootAny = v));
        left.AddChild(LootKit.Indented(Check("Majors and epics", S.PickupMajors, v => S.PickupMajors = v)));
        left.AddChild(LootKit.Indented(Check("Ignore Bane majors", S.MajorIgnoreBane, v => S.MajorIgnoreBane = v), 48));
        left.AddChild(LootKit.Indented(Check("Minors", S.PickupMinors, v => S.PickupMinors = v)));
        left.AddChild(LootKit.Indented(Check("Wards", S.MinorWard, v => S.MinorWard = v), 48));
        left.AddChild(LootKit.Indented(Check("Attributes", S.MinorAttribute, v => S.MinorAttribute = v), 48));
        left.AddChild(LootKit.Indented(Check("Masteries", S.MinorMastery, v => S.MinorMastery = v), 48));
        left.AddChild(Check("Valuable items", S.PickupValuable, v => S.PickupValuable = v));
        left.AddChild(LootKit.Indented(LootKit.Number("Worth at least", S.PickupMinValue, 0, 1_000_000, v => { S.PickupMinValue = v; Changed(); }, 126)));
        left.AddChild(LootKit.Indented(Check("Value / burden ratio", S.BurdenRatio, v => S.BurdenRatio = v)));
        left.AddChild(LootKit.Indented(LootKit.Number("At least", S.MinBurdenRatio, 0, 10000, v => { S.MinBurdenRatio = v; Changed(); }, 126)));
        left.AddChild(Check("Scrolls of spells I don't know", S.UnknownScrolls, v => S.UnknownScrolls = v));
        if (Engine.TryModule<AcClient.Core.Automation.Buffs.ScrollModule>() is { } scrolls)
        {
            var learn = Check("Read them between fights", scrolls.Settings.LearnScrolls, v => scrolls.Settings.LearnScrolls = v);
            learn.TooltipText = "Reads carried scrolls of spells you don't know yet. One that can't teach you (too little skill) is left alone.";
            left.AddChild(LootKit.Indented(learn));
        }

        right.AddChild(MenuKit.Heading("Filters"));
        var (filterBox, filterRows) = LootKit.List(150);
        _filterRows = filterRows;
        right.AddChild(filterBox);
        // The buttons wrap onto a second line in a narrow window instead of widening the page past it.
        var add = new HFlowContainer();
        add.AddThemeConstantOverride("h_separation", 8);
        add.AddThemeConstantOverride("v_separation", 6);
        foreach (var kind in Enum.GetValues<LootFilterKind>())
            add.AddChild(MenuKit.Button("+ " + kind, () => AddFilter(kind), min: 70, low: true));
        right.AddChild(add);
        _editor = LootKit.Column(4);
        right.AddChild(_editor);
        ShowFilters();
        ShowEditor();
        Refresh();
    }

    public override void Refresh() => _unused.Visible = S.UseVTankProfile;

    /// <summary>LifeTank had a switch for each kind of filter besides each filter's own: here a filter's box stands for both.</summary>
    private bool KindOn(LootFilterKind kind) => kind switch
    {
        LootFilterKind.Armor => S.LootArmors,
        LootFilterKind.Weapon => S.LootWeapons,
        LootFilterKind.Wand => S.LootWands,
        LootFilterKind.Salvage => S.LootSalvages,
        _ => true,
    };

    /// <summary>Turns a filter on, and its kind; others of a kind that was off stay off, as they were shown.</summary>
    private void TurnOn(LootFilter filter)
    {
        if (!KindOn(filter.Kind))
        {
            foreach (var other in S.Filters) if (other.Kind == filter.Kind) other.Enabled = false;
            switch (filter.Kind)
            {
                case LootFilterKind.Armor: S.LootArmors = true; break;
                case LootFilterKind.Weapon: S.LootWeapons = true; break;
                case LootFilterKind.Wand: S.LootWands = true; break;
                case LootFilterKind.Salvage: S.LootSalvages = true; break;
            }
        }
        filter.Enabled = true;
    }

    private void AddFilter(LootFilterKind kind)
    {
        var f = new LootFilter { Kind = kind };
        if (kind == LootFilterKind.Salvage) { f.SalvageMaterial = 64; f.MinWork = 6; }
        S.Filters.Add(f);
        TurnOn(f);
        _selected = f;
        Changed();
        ShowFilters();
        ShowEditor();
    }

    private void ShowFilters()
    {
        LootKit.Clear(_filterRows);
        if (S.Filters.Count == 0) _filterRows.AddChild(MenuKit.Text("No filters: add one below.", MenuKit.Muted));
        foreach (var f in S.Filters)
        {
            var row = LootKit.Row(6);
            var on = MenuKit.Check("", f.Enabled && KindOn(f.Kind), v => { if (v) TurnOn(f); else f.Enabled = false; Changed(); });
            row.AddChild(on);
            var pick = new Button
            {
                Text = f.Describe(), Flat = true, Alignment = HorizontalAlignment.Left, FocusMode = FocusModeEnum.None,
                SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true,
            };
            pick.AddThemeColorOverride("font_color", f == _selected ? MenuKit.Gold : MenuKit.Ink);
            pick.Pressed += () => { _selected = f; ShowFilters(); ShowEditor(); };
            row.AddChild(pick);
            row.AddChild(MenuKit.Button("Delete", () =>
            {
                S.Filters.Remove(f);
                if (_selected == f) _selected = null;
                Changed();
                ShowFilters();
                ShowEditor();
            }, min: 60, low: true));
            _filterRows.AddChild(row);
        }
    }

    private void ShowEditor()
    {
        LootKit.Clear(_editor);
        if (_selected is not { } f)
        {
            _editor.AddChild(MenuKit.Text("Pick a filter to edit it.", MenuKit.Muted));
            return;
        }
        void Edited() { Changed(); RefreshDescriptions(); }
        Control Num(string label, int value, int min, int max, Action<int> set) =>
            LootKit.Labelled(label, LootKit.Spin(value, min, max, v => { set(v); Edited(); }, 76), 100);

        var top = LootKit.Row(10);
        top.AddChild(MenuKit.Text(f.Kind + " filter", MenuKit.Gold, bold: true));
        top.AddChild(LootKit.Name(f.NameContains, "Name contains (a|b)", v => { f.NameContains = v; Edited(); }, 150));
        top.AddChild(LootKit.Name(f.SpellContains, "Spell contains", v => { f.SpellContains = v; Edited(); }, 130));
        _editor.AddChild(top);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 4);
        _editor.AddChild(grid);
        switch (f.Kind)
        {
            case LootFilterKind.Armor:
                grid.AddChild(LootKit.Labelled("Coverage", LootKit.Choice(Coverages.Select(c => c.Name), Array.FindIndex(Coverages, c => c.Mask == f.ArmorCoverage), i => { f.ArmorCoverage = Coverages[i].Mask; Edited(); }, 100), 100));
                grid.AddChild(Num("Min AL", f.ArmorMinAL, 0, 2000, v => f.ArmorMinAL = v));
                break;
            case LootFilterKind.Weapon:
                grid.AddChild(LootKit.Labelled("Weapon", LootKit.Choice(WeaponTypes.Select(w => w.ToString()), Array.IndexOf(WeaponTypes, f.WeaponType), i => { f.WeaponType = WeaponTypes[i]; Edited(); }, 100), 100));
                grid.AddChild(LootKit.Labelled("Element", LootKit.Choice(Elements.Select(e => e.ToString()), Array.IndexOf(Elements, f.WeaponElement), i => { f.WeaponElement = Elements[i]; Edited(); }, 100), 100));
                grid.AddChild(Num("Min low dmg", f.WeaponMinLowDmg, 0, 500, v => f.WeaponMinLowDmg = v));
                grid.AddChild(Num("Min high dmg", f.WeaponMinHighDmg, 0, 500, v => f.WeaponMinHighDmg = v));
                grid.AddChild(Num("Min attack %", f.WeaponMinAttackBonus, 0, 100, v => f.WeaponMinAttackBonus = v));
                grid.AddChild(Num("Min defense %", f.WeaponMinDefenseBonus, 0, 100, v => f.WeaponMinDefenseBonus = v));
                grid.AddChild(Num("Missile mod %", f.WeaponMinMod, 0, 500, v => f.WeaponMinMod = v));
                grid.AddChild(Num("Missile +elem", f.WeaponMinBonusDmg, 0, 100, v => f.WeaponMinBonusDmg = v));
                grid.AddChild(Num("Max wield req", f.WeaponMaxWieldReq, 0, 999, v => f.WeaponMaxWieldReq = v));
                break;
            case LootFilterKind.Wand:
                grid.AddChild(Num("Mana conv %", f.WandManaC, 0, 100, v => f.WandManaC = v));
                grid.AddChild(Num("Magic def %", f.WandMagicD, 0, 100, v => f.WandMagicD = v));
                grid.AddChild(Num("Melee def %", f.WandMeleeD, 0, 100, v => f.WandMeleeD = v));
                grid.AddChild(Num("Vs monsters %", f.WandPVM, 0, 100, v => f.WandPVM = v));
                grid.AddChild(Num("Max wield req", f.WandMaxWieldReq, 0, 999, v => f.WandMaxWieldReq = v));
                break;
            case LootFilterKind.Salvage:
                var materials = Enumerable.Range(1, 77).ToArray();
                grid.AddChild(LootKit.Labelled("Material", LootKit.Choice(materials.Select(AppraisalText.MaterialName), Array.IndexOf(materials, f.SalvageMaterial), i => { f.SalvageMaterial = materials[i]; Edited(); }, 140), 100));
                grid.AddChild(MenuKit.Check("Combine workmanships", f.SalvageCombine, v => { f.SalvageCombine = v; Edited(); }));
                break;
        }
        if (f.Kind == LootFilterKind.Salvage)
            grid.AddChild(Num("Min work", f.MinWork, 1, 10, v => f.MinWork = v));
        else
        {
            grid.AddChild(Num("Max work", f.MaxWork, 1, 10, v => f.MaxWork = v));
            grid.AddChild(Num("Min value", f.MinValue, 0, 1_000_000, v => f.MinValue = v));
            grid.AddChild(Num("Max value", f.MaxValue, 0, 1_000_000, v => f.MaxValue = v));
            grid.AddChild(Num("Max burden", f.MaxBurden, 0, 10000, v => f.MaxBurden = v));
        }
    }

    private void RefreshDescriptions()
    {
        int i = 0;
        foreach (var row in _filterRows.GetChildren().OfType<HBoxContainer>())
        {
            if (i >= S.Filters.Count) break;
            if (row.GetChildren().OfType<Button>().FirstOrDefault(b => b is not CheckBox) is { } label) label.Text = S.Filters[i].Describe();
            i++;
        }
    }
}
