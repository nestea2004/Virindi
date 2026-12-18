namespace AcClient.Core.Dat.Sound;

/// <summary>
/// Watches one object's animation position and reports the sound hooks it passes. Feed it the
/// playing animation, its frame position and direction after every animation step; it returns the
/// hooks on every keyframe entered since the last call (wrapping loops included).
/// </summary>
public sealed class SoundHookTracker
{
    private readonly Func<uint, IReadOnlyList<SoundHook>> _hooks;
    private readonly List<SoundHook> _fired = new();
    private uint _anim;
    private int _frame = -1;

    /// <param name="hooks">Sound hooks by animation id, usually <see cref="SoundLibrary.GetHooks"/>.</param>
    public SoundHookTracker(Func<uint, IReadOnlyList<SoundHook>> hooks) => _hooks = hooks;

    /// <summary>
    /// Reports where the animation is now. Returns the hooks crossed (valid until the next call);
    /// a new animation fires the hooks of the frame it starts on.
    /// </summary>
    public IReadOnlyList<SoundHook> Update(uint animationId, double frame, bool forward)
    {
        _fired.Clear();
        int now = (int)Math.Floor(frame);
        if (animationId == 0) { _anim = 0; _frame = -1; return _fired; }

        var hooks = _hooks(animationId);
        if (animationId != _anim)
        {
            Collect(hooks, now, now, forward);
        }
        else if (now != _frame)
        {
            if (forward)
            {
                if (now > _frame) Collect(hooks, _frame + 1, now, forward);
                else { Collect(hooks, _frame + 1, int.MaxValue, forward); Collect(hooks, int.MinValue, now, forward); } // wrapped
            }
            else
            {
                if (now < _frame) Collect(hooks, now, _frame - 1, forward);
                else { Collect(hooks, int.MinValue, _frame - 1, forward); Collect(hooks, now, int.MaxValue, forward); }
            }
        }
        _anim = animationId;
        _frame = now;
        return _fired;
    }

    /// <summary>Forgets the last position (after a teleport or when the object is rebuilt).</summary>
    public void Reset() { _anim = 0; _frame = -1; }

    private void Collect(IReadOnlyList<SoundHook> hooks, int from, int to, bool forward)
    {
        foreach (var h in hooks)
        {
            if (h.Frame < from || h.Frame > to) continue;
            if (h.Direction == HookDirection.Both || (h.Direction == HookDirection.Forward) == forward) _fired.Add(h);
        }
    }
}
