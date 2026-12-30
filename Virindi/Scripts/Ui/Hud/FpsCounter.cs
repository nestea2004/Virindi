using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// Frames per second and the average time one takes, top-centre, and what takes it when that is slow
/// (<see cref="FrameWatch"/>); on or off with the "Show frame rate"
/// setting or its key. Never takes the mouse. Main thread only.
/// </summary>
public partial class FpsCounter : Label
{
    private const double Every = 0.5;
    private long _since = System.Diagnostics.Stopwatch.GetTimestamp();
    private int _frames;

    /// <summary>Where the player is, for the slow-frames log.</summary>
    public Func<string> Where { get; init; } = () => "";

    public FpsCounter()
    {
        Name = "FpsCounter";
        MouseFilter = MouseFilterEnum.Ignore;
        HorizontalAlignment = HorizontalAlignment.Center;
        AddThemeFontSizeOverride("font_size", 15);
        AddThemeColorOverride("font_outline_color", Colors.Black);
        AddThemeConstantOverride("outline_size", 5);
    }

    public override void _Ready()
    {
        FrameWatch.BeginSession();
        _since = System.Diagnostics.Stopwatch.GetTimestamp();
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
    }

    public override void _Process(double delta)
    {
        Visible = GameSettings.Current.ShowFps;
        _frames++;
        // By the clock: the engine never reports a frame longer than 133 ms, so 2 fps would read as 8.
        double time = System.Diagnostics.Stopwatch.GetElapsedTime(_since).TotalSeconds;
        if (time < Every) return;
        double fps = _frames / time;
        string worst = FrameWatch.Take(GetViewport(), _frames, time, Where);
        Text = $"{fps:0} fps  {1000 / fps:0.0} ms" + (fps < FrameWatch.SlowFps ? "  (" + worst + ")" : "");
        // Green when smooth, amber under 45, red under 25.
        AddThemeColorOverride("font_color", fps >= 45 ? new Color(0.55f, 0.95f, 0.55f) : fps >= 25 ? new Color(1f, 0.8f, 0.3f) : new Color(1f, 0.4f, 0.35f));
        _since = System.Diagnostics.Stopwatch.GetTimestamp();
        _frames = 0;
    }
}
