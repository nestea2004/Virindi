using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Effects;

/// <summary>An effect hook on one keyframe of an Animation (0x03): spell-casting sparks, weapon trails, a body fading out.</summary>
public readonly record struct FrameEffectHook(int Frame, EffectHook Hook);

/// <summary>Reads the effect hooks out of an Animation file: particles, called scripts, fades, scaling and spin.</summary>
public static class AnimationEffectHooks
{
    private const uint HasPosFrames = 0x1;

    public static bool IsEffectHook(EffectHook h) => h.Type is HookType.CreateParticle or HookType.CreateBlockingParticle
        or HookType.DestroyParticle or HookType.StopParticle or HookType.CallPES
        or HookType.Transparent or HookType.TransparentPart or HookType.Scale or HookType.SetOmega;

    /// <summary>The animation's effect hooks in frame order. Throws <see cref="InvalidDataException"/> on bad data.</summary>
    public static FrameEffectHook[] Read(byte[] animation)
    {
        var r = new PacketReader(animation);
        r.ReadUInt32(); // id
        uint flags = r.ReadUInt32();
        int parts = r.CheckedCount(r.ReadUInt32(), 0);
        int frames = r.CheckedCount(r.ReadUInt32(), 4);
        if ((flags & HasPosFrames) != 0) r.Skip(frames * 28);

        var hooks = new List<FrameEffectHook>();
        for (int f = 0; f < frames; f++)
        {
            r.Skip(parts * 28);
            uint count = r.ReadUInt32();
            if (count > 4096) throw new InvalidDataException($"Implausible hook count {count} at offset {r.Position - 4}.");
            for (uint h = 0; h < count; h++)
            {
                var hook = EffectHooks.Read(ref r);
                if (IsEffectHook(hook)) hooks.Add(new FrameEffectHook(f, hook));
            }
        }
        return hooks.ToArray();
    }
}

/// <summary>
/// Watches one object's animation position and reports the particle hooks it passes: every
/// keyframe entered since the last call, filtered by the direction the animation plays. A new
/// segment (<see cref="Animation.AnimationSequencer.SegmentSerial"/>) fires everything from its
/// start frame, so hooks on the first frames of a short gesture are not skipped.
/// </summary>
public sealed class EffectHookTracker
{
    private readonly Func<uint, IReadOnlyList<FrameEffectHook>> _hooks;
    private readonly List<EffectHook> _fired = new();
    private int _serial = int.MinValue;
    private int _frame, _end;
    private uint _anim;
    private bool _forward;

    public EffectHookTracker(Func<uint, IReadOnlyList<FrameEffectHook>> hooks) => _hooks = hooks;

    /// <summary>Reports where the animation is now; returns the hooks crossed (valid until the next call).</summary>
    /// <param name="serial">The sequencer's segment serial: a change means a new segment started at <paramref name="startFrame"/>.</param>
    /// <param name="endFrame">Where the current segment ends; when it gives way to the next, its remaining frames still fire.</param>
    public IReadOnlyList<EffectHook> Update(int serial, uint animationId, double frame, bool forward, int startFrame, int endFrame)
    {
        _fired.Clear();
        int now = (int)Math.Floor(frame);
        if (animationId == 0) { _serial = int.MinValue; return _fired; }

        var hooks = _hooks(animationId);
        if (serial != _serial)
        {
            // Finish the segment that just ended: the frames between our last look and its end.
            if (_serial != int.MinValue && _anim != 0)
            {
                var old = _hooks(_anim);
                if (_forward && _end > _frame) Collect(old, _frame + 1, _end, true);
                else if (!_forward && _end < _frame) Collect(old, _end, _frame - 1, false);
            }
            if (forward) Collect(hooks, startFrame, now, forward);
            else Collect(hooks, now, startFrame, forward);
        }
        else if (forward && now > _frame) Collect(hooks, _frame + 1, now, forward);
        else if (!forward && now < _frame) Collect(hooks, now, _frame - 1, forward);
        _serial = serial;
        _frame = now;
        _anim = animationId;
        _forward = forward;
        _end = endFrame;
        return _fired;
    }

    public void Reset() => _serial = int.MinValue;

    private void Collect(IReadOnlyList<FrameEffectHook> hooks, int from, int to, bool forward)
    {
        foreach (var (f, h) in hooks)
        {
            if (f < from || f > to) continue;
            if (h.Direction == 0 || (h.Direction > 0) == forward) _fired.Add(h);
        }
    }
}
