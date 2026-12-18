using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The jump bar, built as AC++'s jump meter (ACUI layout <c>combat_bar/jump_meter</c>): 32 high on
/// black at 60% inside the thin border, the jump bar's whole picture 10 in from both ends and 7
/// down, cut at the window's length (its right end kept), <c>Height</c> at its right end. Shows
/// while Space is held, filling as the jump charges, and for a moment after letting go with the
/// power used. A precision jump (Shift+Space) fills slowly and shows tenths and tick marks, so a
/// jump can be stopped at an exact power; the charge is written at the bar's left end.
/// </summary>
public partial class JumpBar : Control
{
    /// <summary>The meter's outside: as wide as the combat bar, 32 inside plus the 2 px border.</summary>
    public static readonly Vector2 MeterSize = new(Virindi.Ui.Combat.PowerBar.FrameSize.X, 36);

    /// <summary>
    /// The control's size. The HUD stacks the jump bar above a combat bar it takes to be 52 high;
    /// AC++'s combat bar is 86, so the meter is drawn at the top of a box taller by the difference
    /// and so sits just above the combat bar.
    /// </summary>
    public static readonly Vector2 FrameSize = new(MeterSize.X, MeterSize.Y + Virindi.Ui.Combat.PowerBar.FrameSize.Y - 52);

    private const float BarX = 12, BarY = 9, BarPad = 4;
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
        WindowArt.DrawWindow(this, new Rect2(Vector2.Zero, MeterSize), WindowArt.CombatBarGround);
        float barWidth = MeterSize.X - 2 * BarX;
        var at = new Vector2(BarX - BarPad, BarY - BarPad);
        WindowArt.DrawLongBar(this, "jump_bar_empty", at, barWidth + 2 * BarPad, (int)BarPad, barWidth + 2 * BarPad);
        if (_fill > 0) WindowArt.DrawLongBar(this, "jump_bar_full", at, barWidth + 2 * BarPad, (int)BarPad, BarPad + barWidth * _fill);
        if (_precision)
            for (int i = 1; i < 10; i++)
            {
                float x = Mathf.Round(BarX + barWidth * i / 10f) + 0.5f;
                DrawLine(new Vector2(x, BarY + 3), new Vector2(x, BarY + 15), new Color(0, 0, 0, i == 5 ? 0.6f : 0.35f));
            }

        var bold = Palette.SerifBold;
        var words = new Rect2(BarX + 8, 12, barWidth - 16, 13);
        WindowArt.DrawText(this, bold, 12, "Height", words, HorizontalAlignment.Right, WindowArt.Ink);
        string charge = _precision ? $"Precision  {_fill * 100:0.0}%" : $"{_fill * 100:0}%";
        WindowArt.DrawText(this, bold, 12, charge, words, HorizontalAlignment.Left, WindowArt.Ink, edge: 1);
    }
}
