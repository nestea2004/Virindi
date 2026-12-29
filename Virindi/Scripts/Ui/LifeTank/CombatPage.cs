using AcClient.Core.Automation;
using AcClient.Core.Automation.Combat;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's combat settings (the combat half of its Macro tab): targeting, ranges, melee and
/// missile attacks, the caster's spells, the equipment for each combat type, and what combat is
/// doing now.
/// </summary>
public partial class CombatPage : LifeTankPage
{
    public override string Title => "Combat";
    public override int Order => 20;

    private CombatModule _combat = null!;
    private CombatSettings S => _combat.Settings;
    private Label _status = null!, _stats = null!;
    private readonly List<(Label Label, Func<string> Text)> _items = new();

    protected override void Build(Control content)
    {
        _items.Clear(); // a rebuild (profile loaded) makes new labels; the old ones are freed
        _combat = Engine.Module<CombatModule>();

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(scroll);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_right", 18); // clear of the scroll bar
        scroll.AddChild(margin);
        var page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 10);
        margin.AddChild(page);

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 16);
        top.AddChild(MenuKit.Check("Fight", S.Enabled, on => { S.Enabled = on; Changed(); }));
        top.AddChild(_status = MenuKit.Text("", MenuKit.Gold, bold: true));
        page.AddChild(top);

        var columns = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 24);
        page.AddChild(columns);
        var left = Column(columns);
        var right = Column(columns);

        // ---- left: targeting, ranges, attacks
        left.AddChild(MenuKit.Heading("Targets"));
        left.AddChild(Check("Attack any monster (not only the list)", S.AttackAny, v => S.AttackAny = v));
        left.AddChild(Check("Attack vulned monsters first", S.AttackVulnedFirst, v => S.AttackVulnedFirst = v));
        left.AddChild(Choice("Target order", ["Nearest", "Least turn", "Both"], S.TargetSelectMethod - 1, i => S.TargetSelectMethod = i + 1));
        left.AddChild(Slider("Use angle within", 1, 60, S.TargetSelectAngleRange, v => S.TargetSelectAngleRange = v));
        left.AddChild(Slider("Minimum distance", 0, 60, S.AttackMinimumDistance, v => S.AttackMinimumDistance = v));
        left.AddChild(Slider("Close to (0 = off)", 0, 60, S.ApproachDistance, v => S.ApproachDistance = v));
        left.AddChild(Check("Switch to a better target", S.SwitchIfBetterTarget, v => S.SwitchIfBetterTarget = v));
        left.AddChild(Check("Only targets on my level", S.AttackGroundOnly, v => S.AttackGroundOnly = v));
        left.AddChild(Check("Go after monsters that attack me", S.FindLostCritters, v => S.FindLostCritters = v));
        left.AddChild(Check("Don't shoot at walls", S.UseProjectileAwareness, v => S.UseProjectileAwareness = v));
        left.AddChild(Check("Danger zone: fight what hits me first", S.DangerZone, v => S.DangerZone = v));
        left.AddChild(Slider("Danger zone radius", 1, 20, S.DangerZoneRadius, v => S.DangerZoneRadius = v));

        left.AddChild(MenuKit.Heading("Ranges"));
        left.AddChild(Slider("Melee radius", 2, 60, S.MeleeRadius, v => S.MeleeRadius = v));
        left.AddChild(Slider("Archer radius", 2, 60, S.ArcherRadius, v => S.ArcherRadius = v));
        left.AddChild(Slider("Mage radius", 2, 60, S.MageRadius, v => S.MageRadius = v));
        left.AddChild(Slider("Vuln range", 2, 60, S.VulnRange, v => S.VulnRange = v));

        left.AddChild(MenuKit.Heading("Melee and missile"));
        left.AddChild(Choice("Attack height", ["High", "Medium", "Low"], (int)S.AttackHeight - 1, i => S.AttackHeight = (AttackHeight)(i + 1)));
        left.AddChild(Check("Choose power by weapon damage", S.AutoAttackPower, v => S.AutoAttackPower = v));
        left.AddChild(Percent("Melee power", S.AttackPower, v => S.AttackPower = v));
        left.AddChild(Percent("Missile accuracy", S.MissileAccuracy, v => S.MissileAccuracy = v));
        left.AddChild(Check("Blacklist targets my arrows never reach", S.EnableArcherBlacklist, v => S.EnableArcherBlacklist = v));
        left.AddChild(Choice("Special arrows", ["None", "Raider", "Currency", "Both"], S.UseSpecialAmmo, i => S.UseSpecialAmmo = i));
        left.AddChild(Check("Stop the macro when out of arrows", S.StopOnNoArrows, v => S.StopOnNoArrows = v));

        // ---- right: caster
        right.AddChild(MenuKit.Heading("Caster"));
        right.AddChild(Choice("Attack with", ["War magic", "Void magic"], (int)S.School, i => S.School = (AttackSchool)i));
        var debuffs = new HBoxContainer();
        debuffs.AddThemeConstantOverride("separation", 18);
        debuffs.AddChild(Check("Vuln", S.Vuln, v => S.Vuln = v));
        debuffs.AddChild(Check("Imperil", S.Imperil, v => S.Imperil = v));
        debuffs.AddChild(Check("Yield", S.Yield, v => S.Yield = v));
        right.AddChild(debuffs);
        right.AddChild(Choice("Debuff first", ["Current", "Same priority", "All"], !S.DebuffFirst ? 0 : S.DebuffByPriority ? 1 : 2,
            i => { S.DebuffFirst = i != 0; S.DebuffByPriority = i == 1; }));
        right.AddChild(Check("Switch wands before debuffing", S.SwitchWandToDebuff, v => S.SwitchWandToDebuff = v));
        right.AddChild(Check("Debuff behind walls when the spell can", S.AllowDebuffFallback, v => S.AllowDebuffFallback = v));
        right.AddChild(Check("Use grenades (phials) to debuff, also as melee or archer", S.UseGrenades, v => S.UseGrenades = v));
        right.AddChild(Slider("Throw phials within", 2, 40, S.GrenadeRange, v => S.GrenadeRange = v));
        right.AddChild(Check("Count debuffs my weapon lands by itself", S.TrackWeaponDebuffs, v => S.TrackWeaponDebuffs = v));
        right.AddChild(Check("Sidestep between casts", S.DoJiggle, v => S.DoJiggle = v));
        right.AddChild(Check("No war: only debuff", S.NoWar, v => S.NoWar = v));
        var shapes = new HBoxContainer();
        shapes.AddThemeConstantOverride("separation", 18);
        right.AddChild(Choice("Projectiles", ["Bolts", "Prefer arcs", "By range"], !S.UseArcs ? 0 : S.PreferArcs ? 1 : 2,
            i => { S.UseArcs = i != 0; S.PreferArcs = i == 1; }));
        shapes.AddChild(Check("Streaks", S.UseStreaks, v => S.UseStreaks = v));
        shapes.AddChild(Check("Rings", S.UseRings, v => S.UseRings = v));
        right.AddChild(shapes);
        right.AddChild(Slider("Arc from (metres)", 0, 40, S.ArcRange, v => S.ArcRange = v));
        right.AddChild(Slider("Ring range", 1, 15, S.RingRange, v => S.RingRange = v));
        right.AddChild(new MenuSlider("Ring when more monsters than", 1, 10, 1, S.RingNum, v => v.ToString("0")).Also(m => m.Slider.ValueChanged += v => { S.RingNum = (int)v; Changed(); }));
        right.AddChild(Choice("War / void level", Levels, S.WarLevel - 1, i => S.WarLevel = i + 1));
        right.AddChild(Choice("Debuff level", Levels, S.VulnLevel - 1, i => S.VulnLevel = i + 1));
        right.AddChild(Choice("Default damage", ElementNames, (int)S.DefaultDamage, i => S.DefaultDamage = (DamageElement)i));
        right.AddChild(Check("Always use the default damage", S.ForceDefaultDmg, v => S.ForceDefaultDmg = v));
        right.AddChild(Check("Blacklist targets my spells never reach", S.EnableBlacklist, v => S.EnableBlacklist = v));
        right.AddChild(MenuKit.Text("Other debuffs and damage over time (spell families):", MenuKit.Muted));
        var extra = MenuKit.Field("e.g. Corrosion, Destructive Curse");
        extra.Text = string.Join(", ", S.ExtraDebuffs);
        extra.TextChanged += t => { S.ExtraDebuffs = t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); Changed(); };
        right.AddChild(extra);

        // ---- equipment
        page.AddChild(MenuKit.Heading("Equipment"));
        var gear = new GridContainer { Columns = 4 };
        gear.AddThemeConstantOverride("h_separation", 12);
        gear.AddThemeConstantOverride("v_separation", 4);
        GearRow(gear, "Weapon", () => S.WeaponGuid, g => S.WeaponGuid = g, EquipMask.MeleeWeapon | EquipMask.TwoHanded);
        GearRow(gear, "Shield", () => S.ShieldGuid, g => S.ShieldGuid = g, EquipMask.Shield);
        GearRow(gear, "Bow", () => S.BowGuid, g => S.BowGuid = g, EquipMask.MissileWeapon);
        GearRow(gear, "Wand", () => S.WandGuid, g => S.WandGuid = g, EquipMask.Held);
        GearRow(gear, "Buffing wand", () => S.BuffWandGuid, g => S.BuffWandGuid = g, EquipMask.Held);
        page.AddChild(gear);
        var arrows = new HBoxContainer();
        arrows.AddThemeConstantOverride("separation", 12);
        arrows.AddChild(MenuKit.Text("Arrows", MenuKit.Ink).Also(l => l.CustomMinimumSize = new Vector2(100, 0)));
        var arrowName = MenuKit.Field("name of the arrows to reload with", 300);
        arrowName.Text = S.Arrows;
        arrowName.TextChanged += t => { S.Arrows = t.Trim(); Changed(); };
        arrows.AddChild(arrowName);
        page.AddChild(arrows);

        page.AddChild(Check("Switch by the monster's element (weapon, bow or wand, and arrows)", S.AutoSwitch, v => S.AutoSwitch = v));
        var elements = new GridContainer { Columns = 4 };
        elements.AddThemeConstantOverride("h_separation", 12);
        elements.AddThemeConstantOverride("v_separation", 4);
        foreach (var e in DamageElements.Physical)
        {
            var element = e;
            GearRow(elements, element.ToString(),
                () => S.ElementWeapons.GetValueOrDefault(element), g => { if (g == 0) S.ElementWeapons.Remove(element); else S.ElementWeapons[element] = g; },
                null);
            var field = MenuKit.Field("arrows for it", 170);
            field.Text = S.ElementArrows.GetValueOrDefault(element, "");
            field.TextChanged += t => { if (t.Trim().Length == 0) S.ElementArrows.Remove(element); else S.ElementArrows[element] = t.Trim(); Changed(); };
            elements.AddChild(field);
        }
        page.AddChild(elements);

        // ---- damage
        page.AddChild(MenuKit.Heading("Damage"));
        var dot = new HBoxContainer();
        dot.AddThemeConstantOverride("separation", 16);
        dot.AddChild(Check("Track damage", S.TrackDamage, v => S.TrackDamage = v));
        dot.AddChild(MenuKit.Button("Reset", () => { _combat.Stats.Reset(); Refresh(); }, low: true));
        page.AddChild(dot);
        page.AddChild(_stats = MenuKit.Text("", MenuKit.Muted));
        _stats.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _stats.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        Refresh();
    }

    public override void _Ready()
    {
        // The caster's spell choice needs the spell table from the dats.
        if (Driver.Host.CombatSpellTable is null && GetTree().Root.GetChildren().OfType<Main>().FirstOrDefault()?.Dats is { } dats)
            Driver.Host.CombatSpellTable = Combat.SpellData.For(dats).Table?.Spells;
    }

    private static readonly string[] Levels = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII"];
    private static readonly string[] ElementNames = DamageElements.Physical.Select(e => e.ToString()).ToArray();

    private static VBoxContainer Column(Control parent)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1 };
        column.AddThemeConstantOverride("separation", 6);
        parent.AddChild(column);
        return column;
    }

    private CheckBox Check(string text, bool on, Action<bool> set) => MenuKit.Check(text, on, v => { set(v); Changed(); });

    private MenuSlider Slider(string label, double min, double max, double value, Action<double> set)
    {
        var slider = new MenuSlider(label, min, max, 1, value, v => $"{v:0} m");
        slider.Slider.ValueChanged += v => { set(v); Changed(); };
        return slider;
    }

    private MenuSlider Percent(string label, float value, Action<float> set)
    {
        var slider = new MenuSlider(label, 0, 100, 1, value * 100, v => $"{v:0}%");
        slider.Slider.ValueChanged += v => { set((float)(v / 100)); Changed(); };
        return slider;
    }

    private MenuChoice Choice(string label, string[] items, int selected, Action<int> set)
    {
        var choice = new MenuChoice(label, items, selected, 160);
        choice.Drop.ItemSelected += i => { set((int)i); Changed(); };
        return choice;
    }

    /// <summary>A row of the equipment grid: label, item name, "Use wielded" (takes what is in the slot) and "Clear".</summary>
    private void GearRow(GridContainer grid, string label, Func<uint> get, Action<uint> set, EquipMask? slot)
    {
        grid.AddChild(MenuKit.Text(label, MenuKit.Ink).Also(l => l.CustomMinimumSize = new Vector2(100, 0)));
        var name = MenuKit.Text("", MenuKit.Value);
        name.CustomMinimumSize = new Vector2(220, 0);
        name.ClipText = true;
        grid.AddChild(name);
        _items.Add((name, () => ItemName(get())));
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        buttons.AddChild(MenuKit.Button("Use wielded", () =>
        {
            if (Wielded(slot ?? SlotForType()) is { } item) { set(item.Guid); Changed(); Refresh(); }
        }, low: true));
        buttons.AddChild(MenuKit.Button("Clear", () => { set(0); Changed(); Refresh(); }, min: 70, low: true));
        grid.AddChild(buttons);
        if (slot is not null) grid.AddChild(new Control()); // the element rows put an arrows field here
    }

    private EquipMask SlotForType() => Engine.Macro.CombatType switch
    {
        CombatType.Archer => EquipMask.MissileWeapon,
        CombatType.Caster => EquipMask.Held,
        _ => EquipMask.MeleeWeapon | EquipMask.TwoHanded,
    };

    private WorldObject? Wielded(EquipMask slot) => Driver.Host.CombatEquippedAt(slot);

    private string ItemName(uint guid)
    {
        if (guid == 0) return "(not set)";
        var item = Driver.Host.Find(guid);
        return item is null ? $"(not carried: 0x{guid:X8})" : item.Name;
    }

    public override void Refresh()
    {
        _status.Text = (Engine.Running ? "" : "Macro stopped. ") + _combat.Status;
        foreach (var (label, text) in _items)
        {
            label.Text = text();
            label.AddThemeColorOverride("font_color", label.Text.StartsWith('(') ? MenuKit.Muted : MenuKit.Value);
        }

        var stats = _combat.Stats;
        var lines = new List<string> { $"Kills {stats.Kills}   Arrows {stats.ArrowsUsed}" };
        foreach (var l in stats.Given.OrderByDescending(l => l.Hits).Take(4))
            lines.Add($"To {l.Name}: {l.Hits} hits, {l.Min}/{l.Average}/{l.Max}, {l.Crits} crits, {l.MissPercent}% missed");
        foreach (var l in stats.Taken.OrderByDescending(l => l.Hits).Take(3))
            lines.Add($"From {l.Name}: {l.Hits} hits, {l.Min}/{l.Average}/{l.Max}, {l.MissPercent}% evaded");
        _stats.Text = string.Join("\n", lines);
    }
}

internal static class CombatPageExtensions
{
    public static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
