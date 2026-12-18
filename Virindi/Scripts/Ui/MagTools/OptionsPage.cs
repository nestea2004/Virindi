using AcClient.Core.Automation.MagTools;
using Godot;
using Virindi.Ui.LifeTank;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// The Options page: every Mag-Tools feature that can be switched on and off as a whole
/// (modules implementing <see cref="IMagToolsSwitch"/>), grouped, with a line on each.
/// </summary>
public partial class MagToolsOptionsPage : MagToolsPage
{
    public override string Title => "Options";
    public override int Order => 90;

    private readonly List<(IMagToolsSwitch Switch, CheckBox Box)> _boxes = new();

    protected override void Build(Control content)
    {
        _boxes.Clear();
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(scroll);
        var column = LootKit.Column(4);
        scroll.AddChild(column);

        var switches = Engine.Modules.OfType<IMagToolsSwitch>().ToList();
        if (switches.Count == 0) column.AddChild(MenuKit.Text("No Mag-Tools features yet.", MenuKit.Muted));
        foreach (var group in switches.GroupBy(s => s.SwitchGroup).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            column.AddChild(MenuKit.Heading(group.Key));
            foreach (var s in group.OrderBy(s => s.SwitchLabel, StringComparer.OrdinalIgnoreCase))
            {
                var row = LootKit.Row(12);
                var box = MenuKit.Check(s.SwitchLabel, s.SwitchOn, v => { s.SwitchOn = v; Changed(); });
                box.CustomMinimumSize = new Vector2(240, box.CustomMinimumSize.Y);
                row.AddChild(box);
                row.AddChild(MenuKit.Text(s.SwitchHelp, MenuKit.Muted));
                column.AddChild(row);
                _boxes.Add((s, box));
            }
            column.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        }
        column.AddChild(MenuKit.Text("Settings are kept per character, with LifeTank's.", MenuKit.Muted));
    }

    /// <summary>Picks up changes made elsewhere (another page, a "/mt opt" command).</summary>
    public override void Refresh()
    {
        foreach (var (s, box) in _boxes)
            if (box.ButtonPressed != s.SwitchOn) box.SetPressedNoSignal(s.SwitchOn);
    }
}
