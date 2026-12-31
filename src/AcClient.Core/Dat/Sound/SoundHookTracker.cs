namespace AcClient.Core.Dat.Sound;

/// <summary>Where an animation is: the segment playing, the frames it runs between, and the frame it is on.</summary>
/// <param name="Motion">Changes when a new motion cuts the old one short (<see cref="Animation.AnimationSequencer.MotionSerial"/>).</param>
/// <param name="Segment">Changes with every segment that starts, a loop coming round included (<see cref="Animation.AnimationSequencer.SegmentSerial"/>).</param>
/// <param name="Held">The segment is one frame held still (a door at rest): it makes no sound.</param>
public readonly record struct AnimationPlace(int Motion, int Segment, uint Animation, double Frame, bool Forward, int StartFrame, int EndFrame, bool Held)
{
    public static AnimationPlace Of(Animation.AnimationSequencer s) =>
        new(s.MotionSerial, s.SegmentSerial, s.CurrentAnimation, s.CurrentFrame, s.PlayingForward, s.SegmentStartFrame, s.SegmentEndFrame, s.SegmentHeld);
}

/// <summary>
/// Watches one object's animation position and reports the sound hooks it passes. Feed it the
/// place after every animation step; it returns the hooks on every keyframe entered since the last
/// call. A new segment fires from its first frame even when the last one stood on that very frame:
/// a closed door rests on frame 0 of the swing that opens it, which is where the creak is.
/// </summary>
public sealed class SoundHookTracker
{
    private readonly Func<uint, IReadOnlyList<SoundHook>> _hooks;
    private readonly List<SoundHook> _fired = new();
    private AnimationPlace? _last;

    /// <param name="hooks">Sound hooks by animation id, usually <see cref="SoundLibrary.GetHooks"/>.</param>
    public SoundHookTracker(Func<uint, IReadOnlyList<SoundHook>> hooks) => _hooks = hooks;

    /// <summary>Reports where the animation is now. Returns the hooks crossed (valid until the next call).</summary>
    public IReadOnlyList<SoundHook> Update(AnimationPlace place)
    {
        _fired.Clear();
        if (place.Animation == 0) { _last = null; return _fired; }

        int now = (int)Math.Floor(place.Frame);
        if (_last is { } last && last.Segment == place.Segment)
        {
            if (!place.Held) Between((int)Math.Floor(last.Frame), now, place);
        }
        else
        {
            // One that ran out by itself has played its last frames too; one cut short has not.
            bool ranOut = _last is { } old && old.Motion == place.Motion;
            if (ranOut && !_last!.Value.Held) Between((int)Math.Floor(_last.Value.Frame), _last.Value.EndFrame, _last.Value);
            // A loop of a single frame sounds once, not every time round.
            bool sameFrame = ranOut && place.StartFrame == place.EndFrame && _last!.Value.Animation == place.Animation && _last.Value.StartFrame == place.StartFrame && _last.Value.EndFrame == place.EndFrame;
            if (!place.Held && !sameFrame) Collect(_hooks(place.Animation), Math.Min(place.StartFrame, now), Math.Max(place.StartFrame, now), place.Forward);
        }
        _last = place;
        return _fired;
    }

    /// <summary>Forgets the last position (after a teleport or when the object is rebuilt).</summary>
    public void Reset() => _last = null;

    /// <summary>The frames after <paramref name="from"/> up to <paramref name="to"/>, in the direction it plays.</summary>
    private void Between(int from, int to, AnimationPlace place)
    {
        if (place.Forward && to > from) Collect(_hooks(place.Animation), from + 1, to, true);
        else if (!place.Forward && to < from) Collect(_hooks(place.Animation), to, from - 1, false);
    }

    private void Collect(IReadOnlyList<SoundHook> hooks, int from, int to, bool forward)
    {
        foreach (var h in hooks)
        {
            if (h.Frame < from || h.Frame > to) continue;
            if (h.Direction == HookDirection.Both || (h.Direction == HookDirection.Forward) == forward) _fired.Add(h);
        }
    }
}
