using AcClient.Core.Automation;
using AcClient.Core.Automation.Combat;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>What the Combat tab's settings pages share.</summary>
public abstract partial class CombatSettingsPage : LifeTankPage
{
    public override string Tab => "Combat";

    protected CombatModule Module => Engine.Module<CombatModule>();
    protected CombatSettings S => Module.Settings;

    protected MenuSlider Slider(string label, double min, double max, double value, Action<double> set)
    {
        var slider = new MenuSlider(label, min, max, 1, value, v => $"{v:0} m");
        slider.Slider.ValueChanged += v => { set(v); Changed(); };
        return slider;
    }

    protected MenuSlider Percent(string label, float value, Action<float> set)
    {
        var slider = new MenuSlider(label, 0, 100, 1, value * 100, v => $"{v:0}%");
        slider.Slider.ValueChanged += v => { set((float)(v / 100)); Changed(); };
        return slider;
    }

    protected MenuChoice Choice(string label, string[] items, int selected, Action<int> set)
    {
        var choice = new MenuChoice(label, items, selected, 160);
        choice.Drop.ItemSelected += i => { set((int)i); Changed(); };
        return choice;
    }
}

/// <summary>Who to fight, from how far, and how melee and missile attacks are made.</summary>
public partial class CombatPage : CombatSettingsPage
{
    public override string Title => "Fighting";
    public override int Order => 20;

    private CheckBox _fight = null!;
    private Label _status = null!;

    protected override void Build(Control content)
    {
        var (left, right) = BuffsUi.Columns(content);
        left.AddChild(_fight = Check("Fight", S.Enabled, on => S.Enabled = on));
        left.AddChild(_status = MenuKit.Text("", MenuKit.Gold));
        _status.ClipText = true;

        left.AddChild(MenuKit.Heading("Targets"));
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

        right.AddChild(MenuKit.Heading("Ranges"));
        right.AddChild(Slider("Melee radius", 2, 60, S.MeleeRadius, v => S.MeleeRadius = v));
        right.AddChild(Slider("Archer radius", 2, 60, S.ArcherRadius, v => S.ArcherRadius = v));
        right.AddChild(Slider("Mage radius", 2, 60, S.MageRadius, v => S.MageRadius = v));
        right.AddChild(Slider("Vuln range", 2, 60, S.VulnRange, v => S.VulnRange = v));

        right.AddChild(MenuKit.Heading("Melee and missile"));
        right.AddChild(Choice("Attack height", ["High", "Medium", "Low"], (int)S.AttackHeight - 1, i => S.AttackHeight = (AttackHeight)(i + 1)));
        right.AddChild(Check("Choose power by weapon damage", S.AutoAttackPower, v => S.AutoAttackPower = v));
        right.AddChild(Percent("Melee power", S.AttackPower, v => S.AttackPower = v));
        right.AddChild(Percent("Missile accuracy", S.MissileAccuracy, v => S.MissileAccuracy = v));
        right.AddChild(Check("Blacklist targets my arrows never reach", S.EnableArcherBlacklist, v => S.EnableArcherBlacklist = v));
        right.AddChild(Choice("Special arrows", ["None", "Raider", "Currency", "Both"], S.UseSpecialAmmo, i => S.UseSpecialAmmo = i));
        Refresh();
    }

    public override void Refresh()
    {
        _fight.SetPressedNoSignal(S.Enabled);
        _status.Text = Module.Status;
    }
}

/// <summary>The caster's spells: debuffs (cast or thrown), and the attack spells' kind, shape and level.</summary>
public partial class CombatSpellsPage : CombatSettingsPage
{
    public override string Title => "Spells";
    public override int Order => 21;

    private static readonly string[] Levels = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII"];
    private static readonly string[] ElementNames = DamageElements.Physical.Select(e => e.ToString()).ToArray();

    protected override void Build(Control content)
    {
        var (left, right) = BuffsUi.Columns(content);
        left.AddChild(MenuKit.Heading("Debuffs"));
        var debuffs = new HBoxContainer();
        debuffs.AddThemeConstantOverride("separation", 18);
        debuffs.AddChild(Check("Vuln", S.Vuln, v => S.Vuln = v));
        debuffs.AddChild(Check("Imperil", S.Imperil, v => S.Imperil = v));
        debuffs.AddChild(Check("Yield", S.Yield, v => S.Yield = v));
        left.AddChild(debuffs);
        left.AddChild(Choice("Debuff first", ["Current", "Same priority", "All"], !S.DebuffFirst ? 0 : S.DebuffByPriority ? 1 : 2,
            i => { S.DebuffFirst = i != 0; S.DebuffByPriority = i == 1; }));
        left.AddChild(Choice("Debuff level", Levels, S.VulnLevel - 1, i => S.VulnLevel = i + 1));
        left.AddChild(Check("Switch wands before debuffing", S.SwitchWandToDebuff, v => S.SwitchWandToDebuff = v));
        left.AddChild(Check("Debuff behind walls when the spell can", S.AllowDebuffFallback, v => S.AllowDebuffFallback = v));
        left.AddChild(Check("No war: only debuff", S.NoWar, v => S.NoWar = v));
        left.AddChild(Check("Count debuffs my weapon lands by itself", S.TrackWeaponDebuffs, v => S.TrackWeaponDebuffs = v));
        left.AddChild(Check("Throw phials to debuff (any combat type)", S.UseGrenades, v => S.UseGrenades = v));
        left.AddChild(Slider("Throw phials within", 2, 40, S.GrenadeRange, v => S.GrenadeRange = v));
        left.AddChild(MenuKit.Text("Other debuffs and damage over time (spell families):", MenuKit.Muted));
        var extra = MenuKit.Field("e.g. Corrosion, Destructive Curse");
        extra.Text = string.Join(", ", S.ExtraDebuffs);
        extra.TextChanged += t => { S.ExtraDebuffs = t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); Changed(); };
        left.AddChild(extra);

        right.AddChild(MenuKit.Heading("War and void"));
        right.AddChild(Choice("Attack with", ["War magic", "Void magic"], (int)S.School, i => S.School = (AttackSchool)i));
        right.AddChild(Choice("War / void level", Levels, S.WarLevel - 1, i => S.WarLevel = i + 1));
        right.AddChild(Choice("Default damage", ElementNames, (int)S.DefaultDamage, i => S.DefaultDamage = (DamageElement)i));
        right.AddChild(Check("Always use the default damage", S.ForceDefaultDmg, v => S.ForceDefaultDmg = v));
        right.AddChild(Choice("Projectiles", ["Bolts", "Prefer arcs", "By range"], !S.UseArcs ? 0 : S.PreferArcs ? 1 : 2,
            i => { S.UseArcs = i != 0; S.PreferArcs = i == 1; }));
        var shapes = new HBoxContainer();
        shapes.AddThemeConstantOverride("separation", 18);
        shapes.AddChild(Check("Streaks", S.UseStreaks, v => S.UseStreaks = v));
        shapes.AddChild(Check("Rings", S.UseRings, v => S.UseRings = v));
        right.AddChild(shapes);
        right.AddChild(Slider("Arc from (metres)", 0, 40, S.ArcRange, v => S.ArcRange = v));
        right.AddChild(Slider("Ring range", 1, 15, S.RingRange, v => S.RingRange = v));
        right.AddChild(new MenuSlider("Ring when more monsters than", 1, 10, 1, S.RingNum, v => v.ToString("0")).Also(m => m.Slider.ValueChanged += v => { S.RingNum = (int)v; Changed(); }));
        right.AddChild(Check("Sidestep between casts", S.DoJiggle, v => S.DoJiggle = v));
        right.AddChild(Check("Blacklist targets my spells never reach", S.EnableBlacklist, v => S.EnableBlacklist = v));
    }

    public override void _Ready()
    {
        // The caster's spell choice needs the spell table from the dats.
        if (Driver.Host.CombatSpellTable is null && GetTree().Root.GetChildren().OfType<Main>().FirstOrDefault()?.Dats is { } dats)
            Driver.Host.CombatSpellTable = Combat.SpellData.For(dats).Table?.Spells;
    }
}

/// <summary>The weapons, shield, wands and arrows for each combat type and element.</summary>
public partial class CombatEquipmentPage : CombatSettingsPage
{
    public override string Title => "Equipment";
    public override int Order => 22;

    private readonly List<(Label Label, Func<string> Text)> _items = new();

    protected override void Build(Control content)
    {
        _items.Clear(); // a rebuild (profile loaded) makes new labels; the old ones are freed
        var page = SocialPageKit.Column(content);
        page.AddChild(MenuKit.Heading("By combat type"));
        var gear = new GridContainer { Columns = 4 };
        gear.AddThemeConstantOverride("h_separation", 12);
        gear.AddThemeConstantOverride("v_separation", 4);
        var arrowName = MenuKit.Field("arrows", 170);
        arrowName.TooltipText = "The name of the arrows to reload with";
        arrowName.Text = S.Arrows;
        arrowName.TextChanged += t => { S.Arrows = t.Trim(); Changed(); };
        GearRow(gear, "Weapon", () => S.WeaponGuid, g => S.WeaponGuid = g, EquipMask.MeleeWeapon | EquipMask.TwoHanded);
        GearRow(gear, "Shield", () => S.ShieldGuid, g => S.ShieldGuid = g, EquipMask.Shield);
        GearRow(gear, "Bow", () => S.BowGuid, g => S.BowGuid = g, EquipMask.MissileWeapon, arrowName);
        GearRow(gear, "Wand", () => S.WandGuid, g => S.WandGuid = g, EquipMask.Held);
        GearRow(gear, "Buffing wand", () => S.BuffWandGuid, g => S.BuffWandGuid = g, EquipMask.Held);
        page.AddChild(gear);
        page.AddChild(MenuKit.Heading("By element"));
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
        Refresh();
    }

    /// <summary>A row of the equipment grid: label, item name, "Use wielded" (takes what is in the slot) and "Clear".</summary>
    private void GearRow(GridContainer grid, string label, Func<uint> get, Action<uint> set, EquipMask? slot, Control? beside = null)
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
        if (slot is not null) grid.AddChild(beside ?? new Control()); // the element rows put an arrows field here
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
        foreach (var (label, text) in _items)
        {
            label.Text = text();
            label.AddThemeColorOverride("font_color", label.Text.StartsWith('(') ? MenuKit.Muted : MenuKit.Value);
        }
    }
}

internal static class CombatPageExtensions
{
    public static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
