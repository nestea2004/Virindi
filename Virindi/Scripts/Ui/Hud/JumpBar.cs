using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The jump bar (ACUI's jump meter): shows while Space is held, filling as the jump charges, and
/// for a moment after letting go with the power used. A precision jump (Shift+Space) fills slowly
/// and shows tenths, so a jump can be stopped at an exact power.
/// </summary>
public partial class JumpBar : Control
{
    private const float BarWidth = 260, BarHeight = 18;
    public static readonly Vector2 FrameSize = new(BarWidth + 20, 46);
    private const double Linger = 0.8;

    private double _shown;
    private float _fill;
    private bool _charging, _precision;

    /// <summary>The player's charge each frame: (holding, fill 0..1, precision, power of the last jump).</summary>
    public Func<(bool Charging, float Charge, bool Precision, float Last)>? Source { get; set; }

    public JumpBar()
    {
        CustomMinimumSize = FrameSize;
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public override void _Process(double delta)
    {
        if (Source?.Invoke() is not { } s) return;
        if (s.Charging)
        {
            _charging = true;
            _precision = s.Precision;
            _fill = s.Charge;
            _shown = Linger;
        }
        else if (_charging)
        {
            _charging = false;
            _fill = s.Last; // the power actually used
        }
        else _shown -= delta;
        bool visible = _shown > 0;
        if (Visible != visible) Visible = visible;
        Modulate = new Color(1, 1, 1, _charging ? 1f : (float)Math.Clamp(_shown / Linger * 1.5, 0, 1));
        if (visible) QueueRedraw();
    }

    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        HudArt.DrawThinPanel(this, new Rect2(Vector2.Zero, FrameSize), line: _charging ? HudArt.BevelGold : null);
        var trough = new Rect2(10, 20, BarWidth, BarHeight);
        HudArt.DrawMeter(this, trough, HudArt.JumpMeter, _fill);
        var inside = HudArt.MeterInside(trough, HudArt.JumpMeter);
        int ticks = _precision ? 10 : 4;
        for (int i = 1; i < ticks; i++)
        {
            float x = Mathf.Round(inside.Position.X + inside.Size.X * i / ticks);
            DrawLine(new Vector2(x, inside.Position.Y), new Vector2(x, inside.End.Y), HudArt.BevelGold with { A = i * 2 == ticks ? 0.7f : 0.4f });
        }
        string caption = _precision ? "Precision jump" : "Jump";
        HudArt.DrawOutlined(this, font, new Vector2(12, 15), caption, 13, HudArt.Ink);
        string percent = _precision ? $"{_fill * 100:0.0}%" : $"{_fill * 100:0}%";
        float pw = font.GetStringSize(percent, HorizontalAlignment.Left, -1, 13).X;
        HudArt.DrawOutlined(this, font, new Vector2(10 + BarWidth - pw, 15), percent, 13, HudArt.Gold);
    }
}
