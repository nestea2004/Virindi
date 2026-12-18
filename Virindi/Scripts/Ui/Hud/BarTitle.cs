using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// A bar's small title ("Bags", "Quick bar") drawn at a fixed height, so the bars that use it
/// have exact heights (<see cref="Virindi.Ui.Inventory.QuickBar.Height"/>, <see cref="BagBar.Height"/>)
/// whatever font the theme gives labels.
/// </summary>
public partial class BarTitle : Control
{
    public const int Height = 14;
    private readonly string _text;
    private readonly Color _colour;

    public BarTitle(string text, Color colour)
    {
        _text = text;
        _colour = colour;
        CustomMinimumSize = new Vector2(0, Height);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw() => HudArt.DrawTitle(this, _text, new Vector2(1, 0), _colour, 11);
}
