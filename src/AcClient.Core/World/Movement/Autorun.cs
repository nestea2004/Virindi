namespace AcClient.Core.World.Movement;

/// <summary>
/// Autorun: a key press starts running forward, another stops it. Pressing forward or back takes
/// over again; a key already down when it starts can be let go without stopping it.
/// </summary>
public sealed class Autorun
{
    private int _held;

    public bool On { get; private set; }

    /// <summary>Which way to go this frame: 1 forward, -1 back, 0 neither.</summary>
    /// <param name="pressed">The autorun key went down this frame.</param>
    /// <param name="forward">What the forward and back keys say.</param>
    public int Step(bool pressed, int forward)
    {
        if (forward != 0 && forward != _held) On = false;
        _held = forward;
        if (pressed) On = !On;
        return On ? 1 : forward;
    }

    public void Stop() => On = false;
}
