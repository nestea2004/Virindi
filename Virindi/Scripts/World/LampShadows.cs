using Godot;

namespace Virindi.World;

/// <summary>
/// Figures' shadows where the sun casts none: from the light that goes with the player below ground, and
/// from the torches and lamps nearest to them. Only creatures, players and items cast them: a lamp's own
/// model stands round its light and would put it out, and a low ceiling would do the same to the player's.
/// </summary>
public partial class LampShadows : Node
{
    private const string Lamps = "shading_lamps";
    /// <summary>Seconds between looking for nearer lamps, and what a lamp takes to gain or lose its shadows.</summary>
    private const double LookInterval = 0.25, FadeSeconds = 0.4;
    /// <summary>A lamp casting shadows keeps them until another is this much nearer (m): no flicker half way between two.</summary>
    private const float Keep = 1.5f;

    private readonly OmniLight3D _carried;
    private readonly Func<Vector3?> _middle;
    private readonly HashSet<OmniLight3D> _casting = new();
    private readonly List<OmniLight3D> _shown = new(); // those casting and those still fading out
    private double _sinceLook = double.MaxValue;

    /// <param name="carried">The light that goes with the player.</param>
    /// <param name="middle">Where the player is, or the camera; null when neither is there yet.</param>
    public LampShadows(OmniLight3D carried, Func<Vector3?> middle)
    {
        Name = "LampShadows";
        _carried = carried;
        _middle = middle;
        Prepare(carried);
    }

    /// <summary>Marks a lamp that stays where it is as one that may cast shadows.</summary>
    public static OmniLight3D Mark(OmniLight3D lamp)
    {
        Prepare(lamp);
        lamp.AddToGroup(Lamps);
        return lamp;
    }

    private static void Prepare(OmniLight3D lamp)
    {
        lamp.ShadowCasterMask = DungeonLight.FigureLayer;
        lamp.ShadowBias = 0.05f;
        lamp.ShadowNormalBias = 1f;
        lamp.ShadowBlur = 1.5f;
        lamp.OmniShadowMode = OmniLight3D.ShadowMode.DualParaboloid; // two drawings of the crowd, not six
    }

    /// <summary>How many lamps cast shadows, besides the player's own light.</summary>
    private static int Most => GameSettings.Current.Shadows switch { ShadowSetting.High => 4, ShadowSetting.Medium => 2, _ => 0 };

    private static readonly bool Without = OS.GetCmdlineUserArgs().Contains("--no-lamp-shadows"); // dev: to compare

    public override void _Process(double delta)
    {
        if (Without) return;
        bool on = GameSettings.Current.Shadows != ShadowSetting.Off;
        if (_carried.ShadowEnabled != on) _carried.ShadowEnabled = on;
        _sinceLook += delta;
        if (_sinceLook >= LookInterval) { _sinceLook = 0; Look(); }

        for (int i = _shown.Count - 1; i >= 0; i--)
        {
            var lamp = _shown[i];
            if (!IsInstanceValid(lamp)) { _shown.RemoveAt(i); _casting.Remove(lamp); continue; }
            float goal = _casting.Contains(lamp) ? 1 : 0;
            if (lamp.ShadowOpacity != goal) lamp.ShadowOpacity = Mathf.MoveToward(lamp.ShadowOpacity, goal, (float)(delta / FadeSeconds));
            if (goal > 0 || lamp.ShadowOpacity > 0) continue;
            lamp.ShadowEnabled = false;
            _shown.RemoveAt(i);
        }
    }

    private void Look()
    {
        var before = new HashSet<OmniLight3D>(_casting);
        _casting.Clear();
        if (Most == 0 || _middle() is not { } here) return;
        var near = new List<(float Far, OmniLight3D Lamp)>();
        foreach (var node in GetTree().GetNodesInGroup(Lamps))
        {
            if (node is not OmniLight3D lamp || !lamp.IsVisibleInTree()) continue;
            float far = lamp.GlobalPosition.DistanceTo(here);
            // Beyond this its light falls on nobody near the player.
            if (far < lamp.OmniRange + 6) near.Add((before.Contains(lamp) ? far - Keep : far, lamp));
        }
        foreach (var (_, lamp) in near.OrderBy(n => n.Far).Take(Most))
        {
            _casting.Add(lamp);
            if (_shown.Contains(lamp)) continue;
            lamp.ShadowOpacity = 0;
            lamp.ShadowEnabled = true;
            _shown.Add(lamp);
        }
    }
}
