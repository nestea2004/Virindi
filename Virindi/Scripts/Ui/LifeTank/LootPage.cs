using AcClient.Core.Automation.Loot;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>LifeTank's Loot tab: what to loot and how, the loot filters, and the pickup / ignore / corpse name lists.</summary>
public partial class LootPage : LifeTankPage
{
    public override string Title => "Loot";
    public override int Order => 40;

    private LootModule _loot = null!;
    private LootSettings S => _loot.Settings;
    private VBoxContainer _filterRows = null!, _editor = null!, _nameRows = null!;
    private Label _status = null!;
    private LootFilter? _selected;
    private int _list; // 0 pickup, 1 ignore, 2 corpses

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
        _loot = Engine.Module<LootModule>();
        HookSpellNames();
        HookSkills();

        var columns = LootKit.Row(14);
        columns.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(columns);

        // ---- left: options
        var leftScroll = new ScrollContainer { CustomMinimumSize = new Vector2(294, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddChild(leftScroll);
        var left = LootKit.Column(4);
        leftScroll.AddChild(left);

        var vtank = new VTankLootSection(_loot, Changed);
        left.AddChild(vtank.BuildOptions());

        left.AddChild(MenuKit.Heading("Looting"));
        left.AddChild(Check("Enable looting", S.EnableLooting, v => S.EnableLooting = v));
        left.AddChild(Check("Boost loot priority (before fights)", S.BoostLootPriority, v => S.BoostLootPriority = v));
        left.AddChild(Check("Pick up items on the ground", S.LootGround, v => S.LootGround = v));
        left.AddChild(Check("Loot fellowship kills", S.LootFellowshipKills, v => S.LootFellowshipKills = v));
        left.AddChild(Check("Always loot rares", S.LootRares, v => S.LootRares = v));
        left.AddChild(Check("Only open corpses with rares", S.LootOnlyRareCorpses, v => S.LootOnlyRareCorpses = v));
        left.AddChild(Check("Only corpses in the corpse list", S.FilterCorpses, v => S.FilterCorpses = v));
        left.AddChild(Check("Close corpses when done", S.CloseCorpses, v => S.CloseCorpses = v));
        left.AddChild(LootKit.Number("Loot range (m)", S.PickupRange, 5, 100, v => { S.PickupRange = v; Changed(); }));
        left.AddChild(LootKit.Number("Keep slots free", S.MinFreeSlots, 0, 50, v => { S.MinFreeSlots = v; Changed(); }));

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
            var learn = Check("Read them to learn the spells (between fights)", scrolls.Settings.LearnScrolls, v => scrolls.Settings.LearnScrolls = v);
            learn.TooltipText = "Reads carried scrolls of spells you don't know yet. One that can't teach you (too little skill) is left alone.";
            left.AddChild(LootKit.Indented(learn));
        }
        left.AddChild(Check("Armor filters", S.LootArmors, v => S.LootArmors = v));
        left.AddChild(Check("Weapon filters", S.LootWeapons, v => S.LootWeapons = v));
        left.AddChild(Check("Wand filters", S.LootWands, v => S.LootWands = v));
        left.AddChild(Check("Salvage filters", S.LootSalvages, v => S.LootSalvages = v));

        // ---- right: filters and name lists
        // ShowNever, not Disabled: a Disabled scroll box takes its contents' full width as its own
        // minimum, which pushed the page past the window's right edge. This one fits the room given.
        var rightScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        rightScroll.Resized += () => { if (rightScroll.GetChildCount() > 0 && rightScroll.GetChild(0) is Control inside) inside.CustomMinimumSize = new Vector2(rightScroll.Size.X - 16, 0); };
        columns.AddChild(rightScroll);
        var right = LootKit.Column(5);
        right.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightScroll.AddChild(right);

        right.AddChild(vtank.BuildRules());

        right.AddChild(MenuKit.Heading("Filters"));
        var (filterBox, filterRows) = LootKit.List(96);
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

        right.AddChild(MenuKit.Heading("Names"));
        var listBar = new HFlowContainer(); // wraps in a narrow window instead of running off its edge
        listBar.AddThemeConstantOverride("h_separation", 6);
        listBar.AddThemeConstantOverride("v_separation", 6);
        listBar.AddChild(LootKit.Choice(new[] { "Pickup", "Ignore", "Corpses" }, 0, i => { _list = i; ShowNames(); }, 86));
        var nameField = MenuKit.Field("Name", 40);
        nameField.CustomMinimumSize = new Vector2(150, 0);
        var exact = MenuKit.Check("Exact", true);
        var count = LootKit.Spin(0, 0, 9999, _ => { }, 46);
        count.TooltipText = "Pickup list: keep picking up until this many are carried (0: no limit)";
        listBar.AddChild(nameField);
        listBar.AddChild(exact);
        listBar.AddChild(count);
        listBar.AddChild(MenuKit.Button("Add", () =>
        {
            string name = nameField.Text.Trim();
            if (name.Length == 0) return;
            Names().Add(new LootNameEntry { Name = name, ExactMatch = exact.ButtonPressed, Count = (int)count.Value });
            nameField.Text = "";
            Changed();
            ShowNames();
        }, min: 50, low: true));
        right.AddChild(listBar);
        var (nameBox, nameRows) = LootKit.List(80);
        nameBox.SizeFlagsVertical = SizeFlags.ExpandFill;
        _nameRows = nameRows;
        right.AddChild(nameBox);

        _status = MenuKit.Text("", MenuKit.Muted);
        right.AddChild(_status);

        ShowFilters();
        ShowEditor();
        ShowNames();
        Refresh();
    }

    /// <summary>The core has no spell table: give the host the dat's, so filters can read spell names.</summary>
    private void HookSpellNames()
    {
        if (Driver.Host.LootSpellNames is not null) return;
        Driver.Host.LootSpellNames = id =>
        {
            var root = (Godot.Engine.GetMainLoop() as SceneTree)?.Root;
            var main = root?.GetChildren().OfType<Main>().FirstOrDefault();
            return main?.Dats is { } dats ? Combat.SpellData.For(dats).Spell(id)?.Name : null;
        };
    }

    /// <summary>The core has no skill table either: VTank profile rules on skills need it to work out skill levels.</summary>
    private void HookSkills()
    {
        if (Driver.Host.LootSkillInfo is not null) return;
        AcClient.Core.World.Character.CharacterRules? rules = null;
        bool tried = false;
        Driver.Host.LootSkillInfo = id =>
        {
            if (!tried)
            {
                tried = true;
                var root = (Godot.Engine.GetMainLoop() as SceneTree)?.Root;
                var dats = root?.GetChildren().OfType<Main>().FirstOrDefault()?.Dats;
                try { rules = dats is null ? null : AcClient.Core.World.Character.CharacterRules.Load(dats.Portal); }
                catch (Exception e) { GD.PushWarning($"Skill table not loaded, so VTank skill rules won't match: {e.Message}"); }
            }
            return rules?.Skill(id);
        };
    }

    private CheckBox Check(string text, bool on, Action<bool> set) => MenuKit.Check(text, on, v => { set(v); Changed(); });

    private List<LootNameEntry> Names() => _list switch { 1 => S.Ignore, 2 => S.Corpses, _ => S.Pickup };

    // ------------------------------------------------------------------ filters

    private void AddFilter(LootFilterKind kind)
    {
        var f = new LootFilter { Kind = kind };
        if (kind == LootFilterKind.Salvage) { f.SalvageMaterial = 64; f.MinWork = 6; }
        S.Filters.Add(f);
        // Adding a filter of a kind turns that kind of filter on (as LifeTank's lists did by being filled).
        switch (kind)
        {
            case LootFilterKind.Armor: S.LootArmors = true; break;
            case LootFilterKind.Weapon: S.LootWeapons = true; break;
            case LootFilterKind.Wand: S.LootWands = true; break;
            case LootFilterKind.Salvage: S.LootSalvages = true; break;
        }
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
            var on = MenuKit.Check("", f.Enabled, v => { f.Enabled = v; Changed(); });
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

    // ------------------------------------------------------------------ name lists

    private void ShowNames()
    {
        LootKit.Clear(_nameRows);
        var list = Names();
        if (list.Count == 0) _nameRows.AddChild(MenuKit.Text("Empty.", MenuKit.Muted));
        foreach (var e in list)
        {
            var row = LootKit.Row(6);
            row.AddChild(MenuKit.Check("", e.Enabled, v => { e.Enabled = v; Changed(); }));
            string text = e.Name + (e.ExactMatch ? "" : "  (part of name)") + (_list == 0 && e.Count > 0 ? $"  up to {e.Count}" : "");
            var label = MenuKit.Text(text, MenuKit.Ink);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
            row.AddChild(MenuKit.Button("Remove", () => { list.Remove(e); Changed(); ShowNames(); }, min: 60, low: true));
            _nameRows.AddChild(row);
        }
    }

    public override void Refresh()
    {
        string state = Engine.Current == _loot ? _loot.StepText : "idle";
        _status.Text = $"Looting: {state}.  Corpses looted {_loot.CorpsesLooted}, items {_loot.ItemsLooted}, corpses near {_loot.CorpsesKnown}."
            + (_loot.Recent.Count > 0 ? $"  Last: {_loot.Recent[^1]}" : "");
    }
}
