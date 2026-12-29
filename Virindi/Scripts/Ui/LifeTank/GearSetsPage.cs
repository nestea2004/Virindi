using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Automation.VTank;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>Sets of worn gear: save what is worn, and put a set on again.</summary>
public partial class GearSetsPage : LifeTankPage
{
    public override string Title => "Gear sets";
    public override string Tab => "Combat";
    public override int Order => 23;

    protected override void Build(Control content) => BuildGear(SocialPageKit.Column(content));

    private Label? _gearStatus;

    public override void Refresh()
    {
        if (_gearStatus != null && Engine.TryModule<EquipmentModule>() is { } gear)
            _gearStatus.Text = gear.Status;
    }

    private void BuildGear(Control column)
    {
        if (Engine.TryModule<EquipmentModule>() is not { } gear) return;
        column.AddChild(MenuKit.Heading("Gear sets"));
        var help = MenuKit.Text("Save what you wear now as a set and put it on again later. UtilityBelt's equipment profiles (.utl) work too. " +
            "Equipping replaces only the slots that differ, and updates the Equipment view.", MenuKit.Muted);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(help);
        var name = MenuKit.Field("Name for what I wear now", maxLength: 128);
        var folder = MenuKit.Field("UtilityBelt equipment folder");
        name.SizeFlagsHorizontal = folder.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        folder.Text = gear.Settings.Folder;
        var pick = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _gearStatus = MenuKit.Text(gear.Status, MenuKit.Value);
        void ListGear()
        {
            pick.Clear();
            try
            {
                foreach (string n in gear.Profiles(Engine.Context)) pick.AddItem(n);
            }
            catch (Exception ex) { _gearStatus!.Text = $"Could not list gear sets. {ex.Message}"; }
        }
        void ApplyFolder()
        {
            gear.Settings.Folder = folder.Text.Trim();
            Changed();
            ListGear();
        }
        void Run(string action)
        {
            if (pick.Selected >= 0) gear.Command(Engine.Context, action + " " + pick.GetItemText(pick.Selected));
        }
        var choose = SocialPageKit.Row();
        choose.AddChild(MenuKit.Text("Set", MenuKit.Ink).Also(l => l.CustomMinimumSize = new Vector2(130, 0)));
        choose.AddChild(pick);
        choose.AddChild(MenuKit.Button("Test", () => Run("test"), 58, low: true));
        choose.AddChild(MenuKit.Button("Equip", () => Run("load"), 66));
        choose.AddChild(MenuKit.Button("Cancel", () => gear.Command(Engine.Context, "cancel"), 76, low: true));
        column.AddChild(choose);
        var capture = SocialPageKit.Row();
        capture.AddChild(MenuKit.Text("New set", MenuKit.Ink).Also(l => l.CustomMinimumSize = new Vector2(130, 0)));
        capture.AddChild(name);
        capture.AddChild(MenuKit.Button("Save worn", () =>
        {
            gear.Command(Engine.Context, "create " + name.Text.Trim());
            Changed();
            ListGear();
            for (int i = 0; i < pick.ItemCount; i++)
                if (pick.GetItemText(i).Equals(name.Text.Trim(), StringComparison.OrdinalIgnoreCase)) pick.Select(i);
        }));
        column.AddChild(capture);
        var paths = SocialPageKit.Row();
        paths.AddChild(MenuKit.Text("UtilityBelt folder", MenuKit.Ink).Also(l => l.CustomMinimumSize = new Vector2(130, 0)));
        paths.AddChild(folder);
        paths.AddChild(MenuKit.Button("Refresh", ApplyFolder, low: true));
        folder.TextSubmitted += _ => ApplyFolder();
        column.AddChild(paths);

        _gearStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_gearStatus);
        ListGear();
    }
}
