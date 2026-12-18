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
    }
}
