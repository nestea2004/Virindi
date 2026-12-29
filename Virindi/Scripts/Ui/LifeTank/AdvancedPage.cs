using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using System.Globalization;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// Every setting by its Virindi Tank name, as metas and "/vt opt" know them, with its value: the ones
/// without a place of their own on the other tabs are changed here. Also the pets and components to keep.
/// </summary>
public partial class AdvancedPage : LifeTankPage
{
    public override string Title => "Advanced";
    public override int Order => 88;

    private MenuTable _table = null!;
    private readonly List<(string Key, Label Value)> _rows = new();
    private LineEdit _input = null!;
    private OptionButton _flag = null!;
    private Label _name = null!, _info = null!;
    private Button _apply = null!;
    private string _filter = "", _key = "";

    protected override void Build(Control content)
    {
        _filter = _key = "";
        var column = new VBoxContainer();
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 8);
        content.AddChild(column);

        column.AddChild(MenuKit.Heading("Virindi Tank settings"));
        var search = MenuKit.Field("Find a setting");
        search.TextChanged += t => { _filter = t.Trim(); Fill(); };
        column.AddChild(search);
        _table = new MenuTable(("Setting", 420), ("Value", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill };
        _table.Selected += tag => Show(tag as string ?? "");
        column.AddChild(_table);

        var edit = SocialPageKit.Row();
        edit.AddChild(_name = MenuKit.Text("", MenuKit.Gold, bold: true));
        _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _name.ClipText = true;
        edit.AddChild(_input = MenuKit.Field("Value", 220));
        _input.TextSubmitted += _ => Apply();
        _flag = new OptionButton { CustomMinimumSize = new Vector2(90, MenuKit.DropRow), FocusMode = FocusModeEnum.None };
        _flag.AddItem("Off");
        _flag.AddItem("On");
        edit.AddChild(_flag);
        edit.AddChild(_apply = MenuKit.Button("Apply", Apply));
        column.AddChild(edit);
        column.AddChild(_info = MenuKit.Text("", MenuKit.Muted));
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _info.CustomMinimumSize = new Vector2(0, 40); // two lines, so the table keeps its height

        column.AddChild(MenuKit.Heading("Pets and components"));
        if (Engine.TryModule<MaintenanceModule>() is { } module)
        {
            var pets = SocialPageKit.Field("Pet devices", string.Join(" | ", module.Settings.PetDevices), t =>
            {
                module.Settings.PetDevices = t.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                Changed();
            }, 640, "exact names, separated by |");
            pets.GetChild<Label>(0).CustomMinimumSize = new Vector2(110, 0);
            pets.TooltipText = "Only these carried devices are used, when SummonPets is on";
            column.AddChild(pets);
        }
        if (Engine.TryModule<ComponentModule>() is { } supplies)
        {
            var components = SocialPageKit.Field("Components", string.Join(", ", supplies.Settings.Components), t =>
            {
                supplies.Settings.Components = t.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                Changed();
            }, 640, "to replenish, e.g. Prismatic Taper, Diamond Scarab");
            components.GetChild<Label>(0).CustomMinimumSize = new Vector2(110, 0);
            column.AddChild(components);
        }
        Fill();
    }

    private void Fill()
    {
        _table.Clear();
        _rows.Clear();
        foreach (string key in MetaOptions.Supported.Where(k => k.Contains(_filter, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var value = MenuKit.Text("", MenuKit.Value);
            _table.Add(key, (key, MenuKit.Ink), (value, null));
            _rows.Add((key, value));
        }
        Refresh();
        if (_rows.Any(r => r.Key == _key)) _table.Select(_key);
        else Show("");
    }

    private void Show(string key)
    {
        _key = key;
        string value = key.Length == 0 ? "" : MetaOptions.Get(Engine.Context, key) ?? "";
        _name.Text = key;
        _flag.Visible = key.Length > 0 && MetaOptions.IsBoolean(key);
        _input.Visible = key.Length > 0 && !_flag.Visible;
        _apply.Visible = key.Length > 0;
        _flag.Select(value == "True" ? 1 : 0);
        _input.Text = value;
        _info.Text = About(key, value);
    }

    private static string About(string key, string value) => key switch
    {
            "" => "Pick a setting to change it.",
            "ManaChargesWhenOff" => "Uses charges and stones even after you stop LifeTank.",
            "AutoCram" => "Moves loose items into side packs when idle.",
            "AutoCraftItems" => "Uses carried ingredients to make configured supplies when idle.",
            "AutoStack" => "Combines matching stacks in your packs.",
            "UseDispelItems" => "Consumes a Gem of Stillness or Condensed Dispel Potion when vulnerable.",
            "DebuffSelectionMethod" => "1 prefers higher spell level. 2 prefers higher casting skill or wand spellcraft.",
            "PetRefillCount-Idle" or "PetRefillCount-Normal" => "Use an Encapsulated Spirit at or below this many charges. −1 disables refills, 0 means empty.",
            "RandomHelperBuffs" => "Casts helpful spells on nearby players while idle.",
            "CastDispelSelf" => "Cast Dispel Life Magic Self when vulnerable.",
            "SplitPeas" => "Use a splitting tool on peas for the listed spell components. Set SpellCompMin thresholds.",
            "RechargeBoostAmount" => "Extra vital points to recover after switching to magic for recharge.",
            "BuffWithUntrained-Creature" or "BuffWithUntrained-Item" or "BuffWithUntrained-Life" =>
                "Above this character level, buffs of this school aren't cast unless it is trained. 1000 means always cast.",
            "ArrowheadFletchDiffExcessThreshold" => "Fletch only when your skill is this far above the recipe's difficulty. Any arrowhead is tried until you apply a value.",
            "DoorIDRange" => "Identifies doors within this range when OpenDoors is on. VTank map units, 240 metres each. 0 turns it off.",
            "DoorLockpickDiffExcessThreshold" => "With OpenDoors on, uses lockpicks on doors when your skill is this far above their difficulty. Locked doors are left alone until you apply a value.",
            "UseHealersHeart" => "Heals fellows with a carried Healer's Heart before Heal Other. Healing fellows (DoHelp) must be on.",
            "JumpOutWandCasting" => "Jumps right after using the Healer's Heart, so the heal goes out at once.",
            "SummonPets" => "List your summoning devices below. Separate exact names with |.",
            "BuffProfile-Prots" or "BuffProfile-Banes" => "Choose elements using B P S A L F C, for example BPS.",
            "BuffProfile_Prots" => "0 unchanged, 1 custom, 2 all, 3 none, 4 B, 5 BPS, 6 BPSA, 7 ALFC, 8 BPSAC",
            "BuffProfile_Banes" => "0 unchanged, 1 custom, 2 all, 3 none, 4 B, 5 BPS, 6 BPSA, 7 BPSAC, 8 ALFC",
            "UseArcs" => "1 never, 2 at range (ArcRange), 3 always",
            "UseSpecialAmmo" => "Prefers carried ammunition of the target's element. 0 none, 1 Raider, 2 bought with a special currency, 3 both.",
            "AllowDebuffFallback" => "When a wall hides the target, still casts a debuff that isn't a projectile.",
            "UseProjectileAwareness" => "Only shoots or casts at what no wall hides.",
            "SpellRangeFudge" => "Works out how far your spells reach and stays this many metres inside it. Applying any value turns it on.",
            _ when MetaOptions.IsDistance(key) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                => $"VTank map units. Current distance is {d * 240:0.##} metres.",
            _ => ""
            
    };

    private void Apply()
    {
        if (_key.Length == 0) return;
        string value = MetaOptions.IsBoolean(_key) ? (_flag.Selected == 1).ToString() : _input.Text.Trim();
        if (!MetaOptions.Set(Engine.Context, _key, value)) { _info.Text = "That value is out of range."; return; }
        Changed();
        Show(_key);
        Refresh();
    }

    /// <summary>The values: a meta, "/vt opt" or another tab may have changed them.</summary>
    public override void Refresh()
    {
        foreach (var (key, label) in _rows)
        {
            string value = MetaOptions.Get(Engine.Context, key) ?? "";
            if (label.Text == value) continue;
            label.Text = value;
        }
    }
}
