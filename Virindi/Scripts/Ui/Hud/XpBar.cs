using AcClient.Core.World.Character;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The experience bar along the bottom of the screen, on ACUI's level meter: a bronze fill toward the next level, split
/// into 20 segments, the level's numbers shown while the mouse is over it (and in a tooltip).
/// Reads the character sheet a few times a second. Hidden at the maximum level.
/// </summary>
public partial class XpBar : Control
{
    public const int BarHeight = 12;
    private const int Segments = 20;


    private readonly CharacterStats _stats;
    private readonly Label _text;
    private double _poll;
    private float _fraction;

    public XpBar(CharacterStats stats)
    {
        _stats = stats;
        CustomMinimumSize = new Vector2(0, BarHeight);
        MouseFilter = MouseFilterEnum.Stop;
        _text = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _text.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _text.AddThemeFontSizeOverride("font_size", 11);
        _text.AddThemeColorOverride("font_color", Colors.White);
        _text.AddThemeColorOverride("font_outline_color", Colors.Black);
        _text.AddThemeConstantOverride("outline_size", 4);
        AddChild(_text);
        MouseEntered += () => _text.Visible = true;
        MouseExited += () => _text.Visible = false;
    }

    /// <summary>The experience table; without it the bar stays empty.</summary>
    public CharacterRules? Rules { get; set; }

    public override void _Process(double delta)
    {
        if ((_poll -= delta) > 0) return;
        _poll = 0.25;
        string text, tip;
        float fraction;
        lock (_stats.SyncRoot)
        {
            long level = _stats.Level;
            if (Rules?.LevelProgress(_stats) is var (into, span) && span > 0)
            {
                fraction = into / (float)span;
                text = $"Level {level}   {into:N0} / {span:N0} XP   ({fraction * 100:0.0}%)";
                tip = $"{span - into:N0} experience to level {level + 1}.\nUnassigned: {_stats.UnassignedXp:N0}";
            }
            else if (Rules?.XpPastTable(_stats) is long past and > 0)
            {
                // Past 275 on a server whose level costs aren't known.
                fraction = 1;
                text = $"Level {level}   {past:N0} XP past level {Rules.Xp.MaxLevel}";
                tip = $"This server's level costs aren't known.\nUnassigned: {_stats.UnassignedXp:N0}";
            }
            else
            {
                // No table, no character yet, or the maximum level: no bar at all.
                fraction = 0;
                text = tip = "";
            }
        }
        _text.Text = text;
        TooltipText = tip;
        if (Math.Abs(fraction - _fraction) > 0.0005f) { _fraction = fraction; QueueRedraw(); }
        Visible = text != "";
    }

    public override void _Draw()
    {
        // ACUI's level meter (meter_xp) at half size: its gold-over-bronze edge, the bronze fill
        // clipped to the share earned, then 20 segment marks across the inside.
        var box = new Rect2(Vector2.Zero, Size);
        HudArt.DrawMeter(this, box, HudArt.XpMeter, _fraction);
        var inside = HudArt.MeterInside(box, HudArt.XpMeter);
        for (int i = 1; i < Segments; i++)
        {
            float x = Mathf.Round(inside.Position.X + inside.Size.X * i / Segments);
            DrawLine(new Vector2(x, inside.Position.Y), new Vector2(x, inside.End.Y), new Color(0, 0, 0, 0.75f), 1);
            DrawLine(new Vector2(x + 1, inside.Position.Y), new Vector2(x + 1, inside.End.Y), HudArt.BevelGold with { A = 0.22f }, 1);
        }
    }
}
