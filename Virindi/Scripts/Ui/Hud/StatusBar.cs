using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// A horizontal fill bar with centred text (vitals, target health), drawn on the ACUI meters:
/// health, stamina and mana get their own <c>meter_vital_sm</c> fills, any other colour the same
/// gold-edged meter with its fill recoloured (<see cref="HudArt.MeterFor"/>). <see cref="Meter"/>
/// picks another piece.
/// </summary>
public partial class StatusBar : Control
{
    private readonly Label _text;
    private float _fraction;
    private float _flash;
    private HudArt.MeterSpec _meter;

    public StatusBar(Color fill, int height = 16)
    {
        _meter = HudArt.MeterFor(fill);
        CustomMinimumSize = new Vector2(0, height);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;

        _text = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _text.AddThemeFontSizeOverride("font_size", height >= 18 ? 13 : 12);
        _text.AddThemeColorOverride("font_color", HudArt.Ink);
        _text.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
        _text.AddThemeConstantOverride("outline_size", 4);
        _text.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_text);
    }

    /// <summary>The ACUI meter drawn (by default the one for the fill colour).</summary>
    public HudArt.MeterSpec Meter
    {
        get => _meter;
        set { _meter = value; QueueRedraw(); }
    }

    /// <summary>Sets the filled fraction (clamped to 0..1) and the overlaid text.</summary>
    public void SetValue(float fraction, string text)
    {
        _fraction = Mathf.Clamp(fraction, 0f, 1f);
        _text.Text = text;
        QueueRedraw();
    }

    /// <summary>0..1: brightens the fill (the low-health pulse). Cheap to set every frame.</summary>
    public float Flash
    {
        get => _flash;
        set
        {
            value = Mathf.Clamp(value, 0f, 1f);
            if (Mathf.IsEqualApprox(value, _flash)) return;
            _flash = value;
            QueueRedraw();
        }
    }

    /// <summary>The text currently shown on the bar.</summary>
    public string Text => _text.Text;

    public override void _Draw()
    {
        // The pulse lifts the fill toward a hot pink-white (modulate above 1 brightens).
        var modulate = _flash > 0 ? Colors.White.Lerp(new Color(1.7f, 1.15f, 1.05f), _flash) : Colors.White;
        var filled = HudArt.DrawMeter(this, new Rect2(Vector2.Zero, Size), _meter, _fraction, modulate);
        if (_flash > 0 && filled.Size.X > 0) DrawRect(filled, new Color(1f, 0.6f, 0.5f, 0.22f * _flash));
    }
}
