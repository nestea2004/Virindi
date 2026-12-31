using Godot;
using Virindi.Ui;

namespace Virindi.World;

/// <summary>
/// The portal-space screen: a full-screen swirling tunnel shown while the world loads (logging in,
/// taking a portal). <see cref="Enter"/> shows it; <see cref="Arrive"/> marks the player placed,
/// and once the world around them is ready (and the tunnel has shown for a moment) it flashes white
/// and fades out to the world.
/// </summary>
public partial class PortalSpace : Control
{
    private const double MinimumSeconds = 1.6;  // always show the tunnel this long
    private const double MaximumWait = 8;       // never hold the player in it longer than this
    private const double FlashSeconds = 0.18, FadeSeconds = 0.9;

    private readonly ShaderMaterial _material;
    private readonly Label _caption;
    private Func<bool> _ready = () => true;
    private double _shown, _leaving = -1;
    private bool _arrived;

    public PortalSpace()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/portal_space.gdshader") };
        var tunnel = new ColorRect { Material = _material, MouseFilter = MouseFilterEnum.Ignore };
        tunnel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(tunnel);

        _caption = Screen.Title("Entering portal space...", 22);
        _caption.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom);
        _caption.GrowHorizontal = GrowDirection.Both;
        _caption.GrowVertical = GrowDirection.Begin;
        _caption.OffsetTop = -90;
        _caption.OffsetBottom = -60;
        _caption.Modulate = new Color(1, 1, 1, 0.85f);
        AddChild(_caption);

        Resized += () => _material.SetShaderParameter("aspect", new Vector2(Mathf.Max(Size.X, 1) / Mathf.Max(Size.Y, 1), 1));
    }

    /// <summary>True while the tunnel covers the world (input to the world should wait).</summary>
    public bool IsActive => Visible && _leaving < 0;

    /// <summary>Shows the tunnel. <paramref name="ready"/> says when the destination has loaded enough to show.</summary>
    public void Enter(Func<bool>? ready = null)
    {
        _ready = ready ?? (() => true);
        Virindi.Audio.UiSounds.Play(AcClient.Core.Dat.Sound.SoundType.UiEnterPortal);
        _shown = 0;
        _leaving = -1;
        _arrived = false;
        Visible = true;
        Modulate = Colors.White;
        _material.SetShaderParameter("fade", 1f);
        _material.SetShaderParameter("flash", 0f);
        _caption.Visible = true;
    }

    /// <summary>The player has been placed at the destination: leave once it is ready.</summary>
    public void Arrive() => _arrived = true;

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _shown += delta;

        if (_leaving < 0)
        {
            bool timeUp = _shown >= MaximumWait;
            if (timeUp || (_arrived && _shown >= MinimumSeconds && _ready()))
            {
                _leaving = 0;
                Virindi.Audio.UiSounds.Play(AcClient.Core.Dat.Sound.SoundType.UiExitPortal);
                GD.Print($"Portal space: {_shown:F1} s{(timeUp ? _arrived ? " (destination not ready, gave up waiting)" : " (no arrival, gave up waiting)" : "")}");
            }
            // Speed up as the destination comes in, like being pulled out of the tunnel.
            _material.SetShaderParameter("speed", _arrived ? 1.8f : 1f);
            return;
        }

        _leaving += delta;
        _caption.Visible = false;
        if (_leaving < FlashSeconds)
        {
            _material.SetShaderParameter("flash", (float)(_leaving / FlashSeconds));
            return;
        }
        double fade = (_leaving - FlashSeconds) / FadeSeconds;
        _material.SetShaderParameter("flash", (float)Math.Max(0, 1 - fade * 1.5));
        _material.SetShaderParameter("fade", (float)Math.Max(0, 1 - fade));
        if (fade >= 1) Visible = false;
    }
}
