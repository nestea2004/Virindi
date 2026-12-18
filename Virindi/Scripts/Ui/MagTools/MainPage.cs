using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>The first page: what Mag-Tools does here, and its chat commands ("/mt help").</summary>
public partial class MagToolsMainPage : MagToolsPage
{
    public override string Title => "Main";
    public override int Order => 0;

    protected override void Build(Control content)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(column);
        column.AddChild(MenuKit.Text("Mag-Tools, built into Virindi", MenuKit.Value));
        column.AddChild(MenuKit.Text("Trackers and tools after Mag-nus's Mag-Tools plugin for Decal. Type /mt help in chat for its commands.", MenuKit.Muted));

        // The chat commands, as "/mt help" lists them.
        column.AddChild(MenuKit.Text("Commands", MenuKit.Value, bold: true));
        var (box, scroll) = MenuKit.ScrollBox(dark: true);
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(box);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);
        foreach (var (command, meaning) in AcClient.Core.Automation.MagTools.Commands.MagCommandsModule.Help)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            var name = MenuKit.Text("/mt " + command, MenuKit.Value);
            name.CustomMinimumSize = new Vector2(400, 0);
            name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(name);
            var what = MenuKit.Text(meaning, MenuKit.Muted);
            what.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            what.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(what);
            list.AddChild(row);
        }
    }
}
