using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// A red glow that pulses in from the screen edges while your health is low (under 30%),
/// stronger and faster the lower it gets. Drawn behind every frame; never takes the mouse.
/// Main thread only.
/// </summary>
public partial class LowHealthWarning : Control
{
    public const float Threshold = 0.30f;
    private const float Depth = 110f;

    private float _fraction = 1f;
    private double _clock;

    public LowHealthWarning()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    /// <summary>Your health as a fraction; 0 (dead) and unknown health show nothing.</summary>
    public void SetHealth(float fraction)
    {
        _fraction = fraction;
        Visible = fraction > 0 && fraction < Threshold;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _clock += delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float severity = 1f - _fraction / Threshold;                // 0 at the threshold, 1 near death
        float rate = 1.0f + 1.2f * severity;                        // pulses per second
        float pulse = 0.5f + 0.5f * Mathf.Sin((float)_clock * rate * Mathf.Tau);
        float alpha = (0.22f + 0.30f * severity) * (0.55f + 0.45f * pulse);
        var outer = new Color(0.85f, 0.04f, 0.02f, alpha);
        var inner = new Color(0.85f, 0.04f, 0.02f, 0f);
        var s = Size;
        float d = Depth * (0.8f + 0.4f * severity);
        // Top, bottom, left, right: each a band fading inwards (the corners overlap and glow a little brighter).
        Band(new Vector2(0, 0), new Vector2(s.X, 0), new Vector2(s.X - d, d), new Vector2(d, d), outer, inner);
        Band(new Vector2(s.X, s.Y), new Vector2(0, s.Y), new Vector2(d, s.Y - d), new Vector2(s.X - d, s.Y - d), outer, inner);
        Band(new Vector2(0, s.Y), new Vector2(0, 0), new Vector2(d, d), new Vector2(d, s.Y - d), outer, inner);
        Band(new Vector2(s.X, 0), new Vector2(s.X, s.Y), new Vector2(s.X - d, s.Y - d), new Vector2(s.X - d, d), outer, inner);
    }

    private void Band(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color outer, Color inner) =>
        DrawPolygon(new[] { a, b, c, d }, new[] { outer, outer, inner, inner });
}
