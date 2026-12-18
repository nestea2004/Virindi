using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The round portrait of a <see cref="UnitFrame"/>, drawn with primitives: a dark disc with a
/// coloured ring and a short text inside, a small level disc on its lower-left edge, and in combat
/// a red ring with a crossed-swords mark on its upper-right. Main thread only.
/// </summary>
public partial class FramePortrait : Control
{
    private static readonly Color Fill = new(0.10f, 0.08f, 0.055f, 0.97f);
    private static readonly Color CombatRing = new(0.92f, 0.16f, 0.10f);
    private static readonly Color Steel = new(0.86f, 0.86f, 0.90f);

    private readonly Label _badge;
    private readonly Label _level;
    private Color _ring = Palette.PanelEdgeBright;
    private bool _inCombat;
    private int _levelValue;

    public FramePortrait()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _badge = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        _badge.AddThemeFontOverride("font", Palette.SerifBold); // the face of AC++'s vitals and target window
        _badge.AddThemeFontSizeOverride("font_size", 18);
        _badge.AddThemeColorOverride("font_color", HudArt.Gold);
        _badge.AddThemeColorOverride("font_outline_color", Colors.Black);
        _badge.AddThemeConstantOverride("outline_size", 4);
        _badge.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_badge);

        _level = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _level.AddThemeFontOverride("font", Palette.SerifBold);
        _level.AddThemeFontSizeOverride("font_size", 11);
        _level.AddThemeColorOverride("font_color", HudArt.Gold);
        _level.AddThemeConstantOverride("outline_size", 3);
        AddChild(_level);
    }

    /// <summary>Text in the middle; long tags ("NPC") get a smaller font.</summary>
    public string Badge
    {
        get => _badge.Text;
        set
        {
            _badge.Text = value;
            _badge.AddThemeFontSizeOverride("font_size", value.Length >= 3 ? 14 : 18);
        }
    }

    /// <summary>The level in the small disc; 0 hides the disc.</summary>
    public int Level
    {
        get => _levelValue;
        set
        {
            _levelValue = Math.Max(0, value);
            _level.Text = _levelValue > 0 ? _levelValue.ToString() : "";
            _level.Visible = _levelValue > 0;
            _level.AddThemeFontSizeOverride("font_size", _levelValue >= 100 ? 9 : 11);
            QueueRedraw();
        }
    }

    public Color Ring
    {
        get => _ring;
        set { _ring = value; QueueRedraw(); }
    }

    public bool InCombat
    {
        get => _inCombat;
        set { _inCombat = value; QueueRedraw(); }
    }

    private Vector2 LevelCentre => new(Size.X * 0.16f, Size.Y * 0.86f);
    private Vector2 SwordsCentre => new(Size.X * 0.86f, Size.Y * 0.14f);
    private const float SmallRadius = 10.5f;

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
        {
            var c = LevelCentre;
            _level.Position = c - new Vector2(SmallRadius, SmallRadius);
            _level.Size = new Vector2(SmallRadius * 2, SmallRadius * 2);
        }
    }

    public override void _Draw()
    {
        var centre = Size / 2;
        float radius = Mathf.Min(Size.X, Size.Y) / 2 - 1;
        var ring = _inCombat ? CombatRing : _ring;

        DrawCircle(centre, radius, Fill);
        DrawCircle(centre, radius * 0.72f, new Color(1f, 0.9f, 0.7f, 0.04f)); // a faint inner sheen
        // The plain ring is the ACUI meters' bevel (gold above, bronze below); a reaction or combat ring is its colour.
        if (!_inCombat && _ring.IsEqualApprox(Palette.PanelEdgeBright)) HudArt.DrawBevelRing(this, centre, radius - 1.5f, 3f);
        else
        {
            DrawArc(centre, radius - 1.5f, 0, Mathf.Tau, 48, ring, 3f, antialiased: true);
            DrawArc(centre, radius + 0.2f, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.8f), 1f, antialiased: true);
        }
        DrawArc(centre, radius - 3.8f, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.6f), 1f, antialiased: true);

        if (_levelValue > 0) Disc(LevelCentre, null);

        if (_inCombat)
        {
            var c = SwordsCentre;
            Disc(c, CombatRing);
            // Two crossed blades with short guards: simple strokes, not anyone's icon.
            for (int side = -1; side <= 1; side += 2)
            {
                var tip = c + new Vector2(side * 5.5f, -5.5f);
                var hilt = c + new Vector2(-side * 5f, 5f);
                DrawLine(hilt, tip, Steel, 2f, antialiased: true);
                var along = (tip - hilt).Normalized();
                var guard = hilt + along * 2.5f;
                var across = new Vector2(-along.Y, along.X) * 2.5f;
                DrawLine(guard - across, guard + across, Palette.Gold, 1.5f, antialiased: true);
            }
        }
    }

    /// <summary>A small dark disc with a ring: the bevel when <paramref name="edge"/> is null.</summary>
    private void Disc(Vector2 c, Color? edge)
    {
        DrawCircle(c, SmallRadius, new Color(0.07f, 0.06f, 0.05f, 0.98f));
        if (edge is { } e) DrawArc(c, SmallRadius - 0.5f, 0, Mathf.Tau, 32, e, 1.5f, antialiased: true);
        else HudArt.DrawBevelRing(this, c, SmallRadius - 0.75f, 1.5f);
    }
}
