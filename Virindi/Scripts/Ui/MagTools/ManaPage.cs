using AcClient.Core.Automation.MagTools.Mana;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.LifeTank;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Mag-Tools' mana tracker (after Mag-Tools by Mag-nus): each worn item with spells, its mana
/// now and at most, how fast it burns and how long it lasts, soonest out first; what it would
/// take to fill everything; the chat warning's threshold and the on-screen panel's switch.
/// </summary>
public partial class ManaTrackerPage : MagToolsPage
{
    public override string Title => "Mana";
    public override int Order => 20;

    private ManaTrackerModule _mana = null!;
    private MenuTable _table = null!;
    private Label _total = null!;
    private bool _dirty = true;

    protected override void Build(Control content)
    {
        _mana = Engine.Module<ManaTrackerModule>();
        _mana.Changed += () => _dirty = true;

        var column = new VBoxContainer();
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 10);
        content.AddChild(column);

        column.AddChild(_total = MenuKit.Text("", MenuKit.Gold, bold: true));
        var options = new HBoxContainer { CustomMinimumSize = new Vector2(0, MenuKit.SliderRow) };
        options.AddThemeConstantOverride("separation", 24);
        var s = _mana.Settings;
        var warn = BuffsUi.Slider("Warn under", 0, 30, 1, s.WarnMinutes, v => v == 0 ? "never" : BuffsUi.Minutes(v), v => s.WarnMinutes = (int)v, Changed);
        warn.CustomMinimumSize = new Vector2(360, 0);
        options.AddChild(warn);
        options.AddChild(MenuKit.Check("Show the Mag-Tools panel on screen", s.ShowHud, on => { s.ShowHud = on; Changed(); }));
        column.AddChild(options);

        _table = new MenuTable(("Item", 250), ("Slot", 110), ("Mana", 110), ("Burns", 120), ("Left", 90), ("To fill", 0))
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        column.AddChild(_table);
        column.AddChild(MenuKit.Text("Worn items are appraised when put on and every ten minutes; between appraisals the mana is worked out from the burn rate.", MenuKit.Muted));
        Refresh();
    }

    public override void Refresh()
    {
        if (!_dirty) return;
        _dirty = false;
        var items = _mana.Items.Count == 0 && MagToolsPreview.Active ? Sample() : _mana.Items;
        _table.Clear();
        foreach (var i in items)
        {
            var colour = i.State switch
            {
                ManaItemState.Empty => MenuKit.Warning,
                ManaItemState.Unknown => MenuKit.Disabled,
                _ when i.TimeLeft is { } t && t < TimeSpan.FromMinutes(Math.Max(1, _mana.Settings.WarnMinutes)) => MenuKit.Warning,
                _ => MenuKit.Value,
            };
            _table.Add(i.Guid,
                (i.Name, MenuKit.Ink),
                (Slot(i.Location), MenuKit.Muted),
                (i.State == ManaItemState.Unknown ? "appraising…" : $"{i.Mana:#,##0} / {i.MaxMana:#,##0}", colour),
                (i.SecondsPerPoint > 0 ? $"1 per {i.SecondsPerPoint:0} s" : "", MenuKit.Muted),
                (i.State == ManaItemState.Empty ? "empty" : ManaTrackerModule.Format(i.TimeLeft), colour),
                (i.Missing > 0 ? i.Missing.ToString("#,##0") : "", MenuKit.Muted));
        }
        var left = items.Where(i => i.State == ManaItemState.Active && i.TimeLeft is not null).Select(i => i.TimeLeft!.Value).ToList();
        int missing = items.Where(i => i.State is ManaItemState.Active or ManaItemState.Empty).Sum(i => i.Missing);
        _total.Text = items.Count == 0
            ? "Nothing worn uses mana."
            : $"Mana left: {(left.Count == 0 ? "—" : ManaTrackerModule.Format(left.Min()))}   ·   {missing:#,##0} mana to fill everything";
    }

    /// <summary>A slot's short name ("FingerWearLeft" → "Left finger").</summary>
    private static string Slot(EquipMask m) => m switch
    {
        _ when (m & EquipMask.FingerWearLeft) != 0 => "Left finger",
        _ when (m & EquipMask.FingerWearRight) != 0 => "Right finger",
        _ when (m & EquipMask.WristWearLeft) != 0 => "Left wrist",
        _ when (m & EquipMask.WristWearRight) != 0 => "Right wrist",
        _ when (m & EquipMask.NeckWear) != 0 => "Neck",
        _ when (m & EquipMask.TrinketOne) != 0 => "Trinket",
        _ when (m & EquipMask.Cloak) != 0 => "Cloak",
        _ when (m & (EquipMask.SigilOne | EquipMask.SigilTwo | EquipMask.SigilThree)) != 0 => "Aetheria",
        _ when (m & EquipMask.Shield) != 0 => "Shield",
        _ when (m & (EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.Held | EquipMask.TwoHanded)) != 0 => "Weapon",
        _ when (m & (EquipMask.HeadWear)) != 0 => "Head",
        _ when (m & (EquipMask.HandWear)) != 0 => "Hands",
        _ when (m & (EquipMask.FootWear)) != 0 => "Feet",
        _ when (m & (EquipMask.ChestArmor | EquipMask.ChestWear | EquipMask.AbdomenArmor | EquipMask.AbdomenWear)) != 0 => "Body",
        _ when (m & (EquipMask.UpperArmArmor | EquipMask.LowerArmArmor | EquipMask.UpperArmWear | EquipMask.LowerArmWear)) != 0 => "Arms",
        _ when (m & (EquipMask.UpperLegArmor | EquipMask.LowerLegArmor | EquipMask.UpperLegWear | EquipMask.LowerLegWear)) != 0 => "Legs",
        _ => "",
    };

    private static List<ManaItem> Sample() =>
    [
        new(1, "Ring of the Ancients", EquipMask.FingerWearLeft, ManaItemState.Active, 140, 2400, 30, TimeSpan.FromSeconds(140 * 30), [2000]),
        new(2, "Gold Necklace", EquipMask.NeckWear, ManaItemState.Active, 1880, 3000, 20, TimeSpan.FromSeconds(1880 * 20), [2000]),
        new(3, "Olthoi Amuli Helm", EquipMask.HeadWear, ManaItemState.Active, 6400, 8000, 15, TimeSpan.FromSeconds(6400 * 15), [2000]),
        new(4, "Mana Forge Key", EquipMask.TrinketOne, ManaItemState.Empty, 0, 1200, 10, TimeSpan.Zero, [2000]),
        new(5, "Bracelet", EquipMask.WristWearLeft, ManaItemState.Unknown, 0, 0, 0, null, []),
    ];
}
