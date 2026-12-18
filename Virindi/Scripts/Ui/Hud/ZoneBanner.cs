using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The place name that fades in across the upper screen when you arrive somewhere named
/// (a town), WoW-style: a large gold title with a smaller line under it, held for a few seconds
/// and faded out. Never takes the mouse. Main thread only.
/// </summary>
public partial class ZoneBanner : VBoxContainer
{
    private const double FadeIn = 0.6, Hold = 2.8, FadeOut = 1.2;

    private readonly Label _title;
    private readonly Label _subtitle;
    private double _age = double.MaxValue;

    public ZoneBanner()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(760, 0);
        AddThemeConstantOverride("separation", 0);
        _title = Make(44, Palette.Gold, 9);
        _subtitle = Make(18, Palette.Text, 5);
        Modulate = new Color(1, 1, 1, 0);
        Visible = false;
    }

    private Label Make(int size, Color colour, int outline)
    {
        var label = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.05f, 0.02f));
        label.AddThemeConstantOverride("outline_size", outline);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.7f));
        label.AddThemeConstantOverride("shadow_offset_x", 2);
        label.AddThemeConstantOverride("shadow_offset_y", 3);
        AddChild(label);
        return label;
    }

    /// <summary>Shows <paramref name="name"/>, with <paramref name="subtitle"/> under it, from the start.</summary>
    public void Announce(string name, string subtitle)
    {
        _title.Text = name;
        _subtitle.Text = subtitle;
        _subtitle.Visible = subtitle != "";
        _age = 0;
        Visible = true;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _age += delta;
        float alpha = _age < FadeIn ? (float)(_age / FadeIn)
            : _age < FadeIn + Hold ? 1f
            : 1f - (float)((_age - FadeIn - Hold) / FadeOut);
        if (alpha <= 0) { Visible = false; return; }
        Modulate = new Color(1, 1, 1, alpha);
    }
}
