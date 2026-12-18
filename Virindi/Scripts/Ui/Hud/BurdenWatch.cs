using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The burden readout under the player's bars: shown for a few seconds whenever the burden
/// changes ("Burden 87% (+4%)"), then fades; always shown, coloured, while over 100% (slowed,
/// too heavy to move, can't pick up more).
/// </summary>
public partial class BurdenWatch : Label
{
    private const double ShowFor = 5.0, FadeFor = 1.0;
    private double? _last;
    private double _shownFor = double.MaxValue;
    private BurdenLevel _level;

    public BurdenWatch()
    {
        Name = "BurdenWatch";
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeFontOverride("font", Palette.SerifBold);
        AddThemeFontSizeOverride("font_size", 14);
        AddThemeColorOverride("font_outline_color", Colors.Black);
        AddThemeConstantOverride("outline_size", 4);
        Modulate = Colors.Transparent;
    }

    /// <summary>A new reading; a capacity of 0 (strength not known yet) shows nothing.</summary>
    public void Set(int burden, int capacity)
    {
        if (capacity <= 0) return;
        double now = Burden.Fraction(burden, capacity);
        if (_last is { } before && BurdenReading.Percent(before) == BurdenReading.Percent(now)) return;
        Text = BurdenReading.Text(now, _last);
        _level = BurdenReading.Level(now);
        AddThemeColorOverride("font_color", _level switch
        {
            BurdenLevel.Slowed => new Color(1.0f, 0.72f, 0.25f),
            BurdenLevel.Immobile or BurdenLevel.Full => new Color(1.0f, 0.35f, 0.3f),
            _ => HudArt.Gold,
        });
        // The first reading at login shows only when it matters (over 100%).
        if (_last is not null || _level != BurdenLevel.Fine) _shownFor = 0;
        _last = now;
    }

    public override void _Process(double delta)
    {
        _shownFor += delta;
        float alpha = _level != BurdenLevel.Fine ? 1f
            : _shownFor < ShowFor ? 1f
            : _shownFor < ShowFor + FadeFor ? (float)(1 - (_shownFor - ShowFor) / FadeFor)
            : 0f;
        Modulate = new Color(1, 1, 1, alpha);
    }
}
