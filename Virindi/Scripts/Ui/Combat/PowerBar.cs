using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Combat;

/// <summary>
/// The melee power / missile accuracy bar, built as AC++'s combat bar (ACUI layouts
/// <c>combat_bar/melee</c> and <c>missile</c>): 82 high on black at 60% inside the thin border, the
/// power bar's whole picture 10 in and 13 down cut at the window's length (its right end kept),
/// <c>Speed</c> and <c>Power</c> or <c>Accuracy</c> 22 in from its ends, the 14-wide marker on the
/// fill's edge, and the 98-wide height column at the right: <c>High</c>, <c>Medium</c>, <c>Low</c>
/// on the height buttons, the chosen one in its "current" look with the gold arrows. AC++'s three
/// switches (Auto Repeat and so on) have no counterpart here; their row shows the power and the
/// attack keys instead. The bar fills while an attack key is held.
/// </summary>
public partial class PowerBar : Control
{
    /// <summary>The window's outside: 560 inside (AC++'s narrowest combat bar) plus the 2 px border each side.</summary>
    public static readonly Vector2 FrameSize = new(564, 86);

    // Places from the layout files (from the window's outer top left).
    private const float BarX = 12, BarY = 15, BarHeight = 18, BarPad = 4, MarkWidth = 14, WordInset = 22;
    /// <summary>The bar ends this far from the window's right edge (the height column, and 12 before it).</summary>
    private const float BarEndFromRight = 112;
    private const float ButtonWidth = 96, ButtonHeight = 26, ButtonPad = 6;

    private float _power;
    private AttackHeight _height = AttackHeight.Medium;
    private bool _charging, _attacking, _missile;
    private double _pulse;

    public PowerBar()
    {
        CustomMinimumSize = FrameSize;
        MouseFilter = MouseFilterEnum.Stop;
    }

    /// <summary>The player clicked or dragged on the bar: its new setting (0..1).</summary>
    public event Action<float>? SettingChosen;
    /// <summary>The player clicked a height button.</summary>
    public event Action<AttackHeight>? HeightChosen;

    private bool _dragging;

    private float BarWidth => Math.Min(1044, FrameSize.X - BarEndFromRight - BarX);

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            _dragging = false;
            if (!click.Pressed) return;
            var p = click.Position;
            if (p.X >= FrameSize.X - 99)
            {
                int row = (int)((p.Y - 3) / (ButtonHeight + 1));
                if (row is >= 0 and < 3)
                {
                    Height = row switch { 0 => AttackHeight.High, 1 => AttackHeight.Medium, _ => AttackHeight.Low };
                    HeightChosen?.Invoke(Height);
                }
            }
            else if (p.Y < BarY + BarHeight + 8)
            {
                _dragging = true;
                Choose(p.X);
            }
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion motion && _dragging)
        {
            Choose(motion.Position.X);
            AcceptEvent();
        }
    }

    private void Choose(float x)
    {
        if (_charging || _attacking) return;
        Power = (x - BarX) / BarWidth;
        SettingChosen?.Invoke(Power);
    }

    /// <summary>Fill 0..1.</summary>
    public float Power { get => _power; set { _power = Math.Clamp(value, 0, 1); QueueRedraw(); } }

    public AttackHeight Height { get => _height; set { _height = value; QueueRedraw(); } }

    /// <summary>A key is held and the bar is filling.</summary>
    public bool Charging { get => _charging; set { _charging = value; QueueRedraw(); } }

    /// <summary>An attack is under way (the server has not said it is done).</summary>
    public bool Attacking { get => _attacking; set { _attacking = value; QueueRedraw(); } }

    /// <summary>Missile stance: the bar is accuracy, not power.</summary>
    public bool Missile { get => _missile; set { _missile = value; QueueRedraw(); } }

    public override void _Process(double delta)
    {
        if (!_attacking) return;
        _pulse += delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var frame = new Rect2(Vector2.Zero, FrameSize);
        WindowArt.DrawWindow(this, frame, WindowArt.CombatBarGround);

        // The power bar: its empty picture, the height buttons, then the full picture cut at the power.
        float barWidth = Math.Min(1044, FrameSize.X - BarEndFromRight - BarX), barRight = BarX + barWidth;
        var at = new Vector2(BarX - BarPad, BarY - BarPad);
        WindowArt.DrawLongBar(this, "power_bar_empty", at, barWidth + 2 * BarPad, (int)BarPad, barWidth + 2 * BarPad);

        var regular = Palette.Serif;
        (AttackHeight Height, string Name)[] heights = { (AttackHeight.High, "High"), (AttackHeight.Medium, "Medium"), (AttackHeight.Low, "Low") };
        for (int i = 0; i < heights.Length; i++)
        {
            var button = new Rect2(FrameSize.X - 99, 3 + i * (ButtonHeight + 1), ButtonWidth, ButtonHeight);
            WindowArt.DrawPiece(this, heights[i].Height == _height ? "height_btn_current" : "height_btn_ready", button.Position - new Vector2(ButtonPad, ButtonPad));
            WindowArt.DrawText(this, regular, 15, heights[i].Name, new Rect2(button.Position.X, button.Position.Y + 5, ButtonWidth, 17), HorizontalAlignment.Center, WindowArt.Ink);
        }

        float edge = BarX + barWidth * _power;
        if (_power > 0) WindowArt.DrawLongBar(this, "power_bar_full", at, barWidth + 2 * BarPad, (int)BarPad, edge - at.X);
        if (_attacking) // the attack under way: the bar glows softly
            DrawRect(new Rect2(BarX, BarY, barWidth, BarHeight), new Color(1, 0.9f, 0.6f, 0.12f + 0.10f * (float)Math.Sin(_pulse * 8)));
        // The marker rides the fill's edge, kept inside the bar.
        float mark = Math.Clamp(edge, BarX + MarkWidth / 2, barRight - MarkWidth / 2);
        WindowArt.DrawPiece(this, "power_marker", new Vector2(Mathf.Round(mark - MarkWidth / 2) - BarPad, BarY - BarPad));

        var bold = Palette.SerifBold;
        var words = new Rect2(BarX + WordInset, 18, barWidth - 2 * WordInset, 13);
        WindowArt.DrawText(this, bold, 12, "Speed", words, HorizontalAlignment.Left, WindowArt.Ink);
        WindowArt.DrawText(this, bold, 12, _missile ? "Accuracy" : "Power", words, HorizontalAlignment.Right, WindowArt.Ink);

        // The switches' row: the power, then what to do or what is happening.
        var row = new Rect2(BarX, 46, barWidth, 28);
        string percent = $"{_power * 100:0}%";
        WindowArt.DrawText(this, bold, 15, percent, row, HorizontalAlignment.Left, WindowArt.Ink);
        string hint = _attacking ? "Attacking"
            : _charging ? $"Release to attack {HeightWord(_height)}"
            : $"Hold {CombatController.AttackKeyLabel(AttackHeight.High)}, {CombatController.AttackKeyLabel(AttackHeight.Medium)} or {CombatController.AttackKeyLabel(AttackHeight.Low)} to attack high, medium or low";
        WindowArt.DrawText(this, regular, 13, hint, new Rect2(row.Position.X + 52, row.Position.Y, row.Size.X - 52, row.Size.Y), HorizontalAlignment.Left, WindowArt.Muted);
    }

    private static string HeightWord(AttackHeight height) => height switch
    {
        AttackHeight.High => "high",
        AttackHeight.Low => "low",
        _ => "medium",
    };
}
