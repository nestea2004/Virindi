using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Combat;

/// <summary>
/// The WoW-style casting bar: the spell's icon, a fill in its school's colour with the spell's
/// name and an estimated time left, then a short flash when the server answers: bright and full
/// for a cast that went off, red with the reason ("Fizzled", "Out of range") for one that didn't,
/// before it fades away. Polls a <see cref="CastTracker"/> every frame. Dressed in ACUI: the thin-border
/// panel, the icon on a slot piece, and the gold-edged meter with its fill in the school's colour.
/// </summary>
public partial class CastBar : Control
{
    private const float BarWidth = 280, BarHeight = 20, IconSize = 30, Pad = 4;
    /// <summary>How long the result stays up, and the fade at its end.</summary>
    private const double SuccessHold = 0.35, FailHold = 1.1, Fade = 0.45;

    private CastTracker? _tracker;
    private Texture2D? _icon;
    private Color _tint = Palette.Gold;
    private float _alpha;

    public CastBar()
    {
        CustomMinimumSize = new Vector2(IconSize + Pad * 3 + BarWidth, IconSize + Pad * 2);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>The cast to show; the bar hides itself while it is idle.</summary>
    public CastTracker? Tracker { get => _tracker; set { _tracker = value; QueueRedraw(); } }

    /// <summary>The spell being cast's icon (a bar tile) and school colour, set when the cast starts.</summary>
    public void SetSpell(Texture2D? icon, Color tint)
    {
        _icon = icon;
        _tint = tint;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        float alpha = Opacity();
        if (alpha <= 0 && _alpha <= 0) return;
        _alpha = alpha;
        QueueRedraw();
    }

    /// <summary>1 while casting and through the result's hold, fading to 0 after it.</summary>
    private float Opacity()
    {
        if (_tracker is null) return 0;
        double hold = _tracker.Phase == CastPhase.Failed ? FailHold : SuccessHold;
        return _tracker.Phase switch
        {
            CastPhase.Casting => 1,
            CastPhase.Succeeded or CastPhase.Failed => (float)Math.Clamp(1 - (_tracker.SinceOutcome - hold) / Fade, 0, 1),
            _ => 0,
        };
    }

    public override void _Draw()
    {
        if (_tracker is null || _alpha <= 0) return;
        var t = _tracker;
        var font = GetThemeDefaultFont();
        Color A(Color c) => c with { A = c.A * _alpha };
        bool failed = t.Phase == CastPhase.Failed, done = t.Phase == CastPhase.Succeeded;
        double since = t.SinceOutcome;

        var frame = new Rect2(Vector2.Zero, CustomMinimumSize);
        var edge = failed ? new Color(0.9f, 0.25f, 0.2f) : done ? HudArt.BevelGold : (Color?)null;
        HudArt.DrawThinPanel(this, frame, 0.92f * _alpha, edge is { } e ? A(e) : A(HudArt.ThinLine));

        // Icon, on a slot piece.
        var iconRect = new Rect2(Pad, Pad, IconSize, IconSize);
        HudArt.DrawSlot(this, iconRect, HudArt.SlotKind.Filled, HudArt.SlotLook.Ready, A(Colors.White));
        if (_icon is not null) DrawTextureRect(_icon, HudArt.SlotInside(iconRect), false, A(failed ? new Color(1, 0.55f, 0.5f) : Colors.White));

        // The meter: the school's colour, red on a failure.
        var trough = new Rect2(Pad * 2 + IconSize, Pad + (IconSize - BarHeight) / 2, BarWidth, BarHeight);
        float fill = (float)t.Progress;
        var spec = failed ? HudArt.HealthMeter : HudArt.ColourMeter(_tint);
        var bright = done ? new Color(1.35f, 1.3f, 1.2f) : Colors.White;
        var filled = HudArt.DrawMeter(this, trough, spec, fill, A(bright));
        var inside = HudArt.MeterInside(trough, spec);
        // A glint at the leading edge while it fills.
        if (t.Phase == CastPhase.Casting && filled.Size.X > 2)
            DrawRect(new Rect2(filled.End.X - 2, inside.Position.Y, 2, inside.Size.Y), A(new Color(1, 1, 0.9f, 0.7f)));
        // The flash: a bright wash over the bar that fades fast.
        if ((done || failed) && since < 0.3)
        {
            var wash = failed ? new Color(1f, 0.3f, 0.2f) : new Color(1f, 0.95f, 0.7f);
            DrawRect(inside, A(wash with { A = (float)(0.55 * (1 - since / 0.3)) }));
        }

        // Caption: the spell's name (the reason, on a failure) in the middle, time left at the right.
        string caption = failed ? CastTracker.Caption(t.Failure) : t.SpellName;
        float baseline = trough.Position.Y + BarHeight / 2 + 5;
        var textColour = failed ? new Color(1f, 0.85f, 0.8f) : HudArt.Ink;
        DrawStringOutline(font, new Vector2(trough.Position.X, baseline), caption, HorizontalAlignment.Center, BarWidth, 14, 4, A(new Color(0, 0, 0, 0.95f)));
        DrawString(font, new Vector2(trough.Position.X, baseline), caption, HorizontalAlignment.Center, BarWidth, 14, A(textColour));
        if (t.Phase == CastPhase.Casting && t.Remaining > 0.05)
        {
            DrawStringOutline(font, new Vector2(trough.Position.X - 8, baseline), $"{t.Remaining:0.0}", HorizontalAlignment.Right, BarWidth, 12, 4, A(new Color(0, 0, 0, 0.95f)));
            DrawString(font, new Vector2(trough.Position.X - 8, baseline), $"{t.Remaining:0.0}", HorizontalAlignment.Right, BarWidth, 12, A(HudArt.Gold));
        }
    }
}
