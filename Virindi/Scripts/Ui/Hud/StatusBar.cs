using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// A horizontal fill bar with centred text (vitals, target health), drawn on the ACUI meters:
/// health, stamina and mana get their own <c>meter_vital_sm</c> fills, any other colour the same
/// gold-edged meter with its fill recoloured (<see cref="HudArt.MeterFor"/>). <see cref="Meter"/>
/// picks another piece. The <see cref="BarLook.Vital"/> and <see cref="BarLook.Toolbar"/> looks draw
/// instead as AC++'s vitals and target window do (ACUI layouts <c>vitals</c>, <c>target_window</c>):
/// the vital picture for the bar's height (<c>vital_health_full_17</c>) whole, cut at the share,
/// on the black ground, or the target window's 157 by 11 <c>toolbar_meter</c>; numbers in bold
/// #F9F9F3 with a 1 px black edge, 10 at bar height 13 and one more per step of 2.
/// </summary>
public partial class StatusBar : Control
{
    /// <summary>How the bar is drawn.</summary>
    public enum BarLook
    {
        /// <summary>A gold-edged ACUI meter cut in three to any size (the default).</summary>
        Meter,
        /// <summary>The vitals' bar: its whole picture on black, the right end kept (heights 13 to 25).</summary>
        Vital,
        /// <summary>The target window's slim meter (<c>toolbar_meter_health</c>, 157 by 11).</summary>
        Toolbar,
    }

    /// <summary>The seven vital bar heights the pictures come in.</summary>
    public static readonly int[] VitalHeights = { 13, 15, 17, 19, 21, 23, 25 };

    /// <summary>The vital picture's right end, kept whole at every length (layouts/windows/vitals).</summary>
    private const int VitalEnd = 12;

    private readonly BarLook _look;
    private readonly string _vitalPiece = "";

    private readonly Label _text;
    private float _fraction;
    private float _flash;
    private HudArt.MeterSpec _meter;

    public StatusBar(Color fill, int height = 16) : this(fill, height, BarLook.Meter) { }

    public StatusBar(Color fill, int height, BarLook look)
    {
        _look = look;
        _meter = HudArt.MeterFor(fill);
        if (look == BarLook.Vital)
        {
            height = VitalHeights.MinBy(h => Math.Abs(h - height));
            string kind = fill.IsEqualApprox(Palette.Mana) ? "mana" : fill.IsEqualApprox(Palette.Stamina) ? "stamina" : "health";
            _vitalPiece = $"vital_{kind}_full_{height}";
        }
        else if (look == BarLook.Toolbar)
        {
            height = 11;
            _meter = fill.IsEqualApprox(Palette.Mana) ? ToolbarMana : HudArt.ToolbarHealth;
        }
        CustomMinimumSize = new Vector2(0, height);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;

        _text = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _text.AddThemeFontSizeOverride("font_size", height >= 18 ? 13 : 12);
        _text.AddThemeColorOverride("font_color", HudArt.Ink);
        _text.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.95f));
        _text.AddThemeConstantOverride("outline_size", 4);
        _text.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (look != BarLook.Meter)
        {
            // Bold, #F9F9F3, a 1 px black edge: 10 at height 13, one more per step (the target's 11 gets 10).
            _text.AddThemeFontOverride("font", Palette.SerifBold);
            _text.AddThemeFontSizeOverride("font_size", look == BarLook.Vital ? 10 + (height - 13) / 2 : 10);
            _text.AddThemeColorOverride("font_color", WindowArt.Ink);
            _text.AddThemeColorOverride("font_outline_color", Colors.Black);
            _text.AddThemeConstantOverride("outline_size", 2);
        }
        AddChild(_text);
    }

    /// <summary>The target window's mana meter, for an owned item with mana.</summary>
    private static readonly HudArt.MeterSpec ToolbarMana = new("toolbar_meter_mana_empty", "toolbar_meter_mana_full", 0, 8);

    /// <summary>How this bar is drawn.</summary>
    public BarLook Look => _look;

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
        if (_look != BarLook.Meter)
        {
            DrawPieces(modulate);
            return;
        }
        var filled = HudArt.DrawMeter(this, new Rect2(Vector2.Zero, Size), _meter, _fraction, modulate);
        if (_flash > 0 && filled.Size.X > 0) DrawRect(filled, new Color(1f, 0.6f, 0.5f, 0.22f * _flash));
    }

    /// <summary>The vitals' and target window's bars: whole pictures at their own size, cut at the share.</summary>
    private void DrawPieces(Color modulate)
    {
        float width = Mathf.Round(Size.X);
        float shown = Mathf.Floor(width * _fraction + 0.001f);
        Rect2 filled;
        if (_look == BarLook.Vital)
        {
            // The empty part is the black ground (a vital bar has no empty picture).
            DrawRect(new Rect2(Vector2.Zero, Size), WindowArt.VitalsGround);
            WindowArt.DrawLongBar(this, _vitalPiece, Vector2.Zero, width, VitalEnd, shown, modulate);
            filled = new Rect2(0, 0, shown, Size.Y);
        }
        else
        {
            // The target's meter: empty under, full over it cut at the share; resampled only if the bar is not 157 by 11.
            int w = (int)width, h = (int)Mathf.Round(Size.Y);
            if (HudArt.Resampled(_meter.Empty, w, h) is { } empty) DrawTexture(empty, Vector2.Zero);
            if (shown > 0 && HudArt.Resampled(_meter.Full, w, h) is { } full)
                DrawTextureRectRegion(full, new Rect2(0, 0, shown, h), new Rect2(0, 0, shown, h), modulate);
            filled = new Rect2(0, 0, shown, h);
        }
        if (_flash > 0 && filled.Size.X > 0) DrawRect(filled, new Color(1f, 0.6f, 0.5f, 0.22f * _flash));
    }
}
