using AcClient.Core.World.Combat;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Combat;

/// <summary>
/// The melee power / missile accuracy bar, on ACUI's combat bar pieces: the power bar fills while
/// an attack key is held, the power marker rides its leading edge, and the three attack heights
/// sit beside it on the height buttons (the chosen one in its "current" look) with their keys.
/// </summary>
public partial class PowerBar : Control
{
    private const float BarWidth = 300, BarHeight = 18, HeightButton = 76, HeightGap = 4, HeightsWidth = 3 * HeightButton + 2 * HeightGap;
    private static readonly Vector2 FrameSize = new(BarWidth + HeightsWidth + 34, 52);

    private float _power;
    private AttackHeight _height = AttackHeight.Medium;
    private bool _charging, _attacking, _missile;
    private double _pulse;

    public PowerBar()
    {
        CustomMinimumSize = FrameSize;
        MouseFilter = MouseFilterEnum.Ignore;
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
        var font = GetThemeDefaultFont();
        var frame = new Rect2(Vector2.Zero, FrameSize);
        HudArt.DrawThinPanel(this, frame, line: _charging ? HudArt.BevelGold : null);

        // The power bar: empty under, full clipped to the power, a glow while the attack runs.
        var trough = new Rect2(10, 24, BarWidth, BarHeight);
        var filled = HudArt.DrawMeter(this, trough, HudArt.PowerMeter, _power, new Color(1.45f, 1.2f, 1.1f)); // lifted: the full bar is close to the empty one
        var inside = HudArt.MeterInside(trough, HudArt.PowerMeter);
        if (_attacking)
        {
            float a = 0.18f + 0.14f * (float)Math.Sin(_pulse * 8);
            DrawRect(inside, new Color(1, 0.9f, 0.6f, a));
        }
        for (int i = 1; i < 4; i++)
        {
            float x = Mathf.Round(inside.Position.X + inside.Size.X * i / 4f);
            DrawLine(new Vector2(x, inside.Position.Y), new Vector2(x, inside.End.Y), HudArt.BevelGold with { A = 0.45f });
        }
        // The marker at the power's leading edge (14 x 18 inside its padding).
        if (_power > 0 || _charging)
        {
            float edge = filled.Size.X > 0 ? filled.End.X : inside.Position.X;
            HudArt.DrawWhole(this, "power_marker", new Rect2(Mathf.Round(edge - 7), trough.Position.Y, 14, 18), 4);
        }

        string caption = (_missile ? "Accuracy" : "Power") + (_attacking ? "  -  attacking" : _charging ? "" : "  -  hold a height key");
        HudArt.DrawOutlined(this, font, new Vector2(12, 17), caption, 13, HudArt.Ink);
        var percent = $"{_power * 100:0}%";
        float pw = font.GetStringSize(percent, HorizontalAlignment.Left, -1, 13).X;
        HudArt.DrawOutlined(this, font, new Vector2(10 + BarWidth - pw, 17), percent, 13, HudArt.Gold);

        // Heights: three height buttons, the chosen one "current", its key and name on each.
        float x0 = 10 + BarWidth + 14;
        (AttackHeight Height, string Name)[] heights = { (AttackHeight.High, "High"), (AttackHeight.Medium, "Mid"), (AttackHeight.Low, "Low") };
        for (int i = 0; i < heights.Length; i++)
        {
            var (height, name) = heights[i];
            bool lit = height == _height;
            var button = new Rect2(x0 + i * (HeightButton + HeightGap), 13, HeightButton, 26);
            HudArt.DrawMeter(this, button, lit ? CurrentHeight : ReadyHeight, 0);
            string text = $"{CombatController.AttackKeyLabel(height)} {name}";
            var size = font.GetStringSize(text, HorizontalAlignment.Left, -1, 13);
            var at = new Vector2(Mathf.Round(button.Position.X + (button.Size.X - size.X) / 2), button.Position.Y + 18);
            HudArt.DrawOutlined(this, font, at, text, 13, lit ? HudArt.Gold : HudArt.InkMuted);
        }
    }

    // The height buttons are whole pieces of 96 x 26; cut in three they fit a narrower box.
    private static readonly HudArt.MeterSpec ReadyHeight = new("height_btn_ready", "height_btn_ready", 6, 14);
    private static readonly HudArt.MeterSpec CurrentHeight = new("height_btn_current", "height_btn_current", 6, 16);
}
