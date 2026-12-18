using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// <see cref="Palette.CreateTheme"/> for the options window and escape menu. The base theme now
/// styles every control they use (ACUI tabs, sliders, drop-downs, check boxes, scrollbars).
/// </summary>
public static class OptionsTheme
{
    public static readonly Color Conflict = new(1f, 0.45f, 0.35f);

    public static Theme Create()
    {
        var theme = Palette.CreateTheme();
        theme.SetColor("color", "HSeparator", Palette.ThinLine);
        return theme;
    }

    /// <summary>A section heading inside a tab: ACUI's marker, gold Quattrocento and the heading line.</summary>
    public static Control Heading(string text) => AcuiArt.Heading(text, out _, 16);
}
