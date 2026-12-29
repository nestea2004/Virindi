using Godot;

namespace Virindi.Ui.LifeTank;

/// <summary>VTank's loot profiles: whether one decides, which, and its rules.</summary>
public partial class LootProfilePage : LootSettingsPage
{
    public override string Title => "VTank profile";
    public override int Order => 41;

    private VTankLootSection _section = null!;

    protected override void Build(Control content)
    {
        _section = new VTankLootSection(Loot, Changed);
        var row = LootKit.Row(24);
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.AddChild(row);
        var options = _section.BuildOptions();
        options.SizeFlagsHorizontal = SizeFlags.Fill;
        options.CustomMinimumSize = new Vector2(320, 0);
        row.AddChild(options);
        row.AddChild(_section.BuildRules());
    }

    public override void Refresh() => _section.Refresh();
}
