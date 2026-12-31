using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The alert lines at the top-centre of the screen, WoW-style: errors ("You're too busy!",
/// "Your target is out of range!") in red, important notices in yellow. Newest on top, each
/// fading after a few seconds; repeats count up rather than stacking (see <see cref="AlertLog"/>).
/// The lines also stay in chat. Never takes the mouse. Main thread only.
/// </summary>
public partial class AlertFrame : VBoxContainer
{
    private static readonly Color ErrorColour = new(1f, 0.20f, 0.16f);

    private readonly AlertLog _log = new();
    private readonly Label[] _lines = new Label[AlertLog.MaxLines];
    private double _clock;

    public AlertFrame()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(760, 0);
        AddThemeConstantOverride("separation", 0);
        for (int i = 0; i < _lines.Length; i++)
        {
            var label = new Label
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Visible = false,
            };
            label.AddThemeFontSizeOverride("font_size", 20);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 6);
            AddChild(label);
            _lines[i] = label;
        }
    }

    /// <summary>Shows <paramref name="text"/> (or bumps its count if it is already showing).</summary>
    public void Push(string text, AlertSeverity severity)
    {
        _log.Push(text, severity, _clock);
        if (severity == AlertSeverity.Error) Virindi.Audio.UiSounds.Play(AcClient.Core.Dat.Sound.SoundType.UiTransientMessage);
        Refresh();
    }

    public override void _Process(double delta)
    {
        _clock += delta;
        _log.Expire(_clock);
        Refresh();
    }

    private void Refresh()
    {
        var entries = _log.Entries;
        for (int i = 0; i < _lines.Length; i++)
        {
            var label = _lines[i];
            if (i >= entries.Count) { label.Visible = false; continue; }
            var e = entries[i];
            label.Visible = true;
            label.Text = e.Display;
            label.AddThemeColorOverride("font_color", e.Severity == AlertSeverity.Error ? ErrorColour : Palette.ChatSystem);
            label.Modulate = new Color(1, 1, 1, e.Opacity(_clock));
        }
    }
}
