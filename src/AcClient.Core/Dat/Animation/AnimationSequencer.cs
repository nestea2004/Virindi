using System.Numerics;
using AcClient.Core.Dat.Models;
using AcClient.Core.World;

namespace AcClient.Core.Dat.Animation;

/// <summary>
/// Plays an object's motion table: given what the object is doing (a <see cref="MotionState"/>
/// or a style and motion) and the time passed, produces the frame of every part. Transitions
/// play the table's link animation when it has one, and every change is cross-faded briefly so
/// nothing snaps. Engine-free; one per animated object. Not thread-safe.
/// </summary>
public sealed class AnimationSequencer
{
    public const uint NonCombat = 0x8000003D;
    public const uint Dead = 0x40000011;
    public const uint Ready = 0x41000003;
    public const uint WalkForward = 0x45000005;
    public const uint WalkBackwards = 0x45000006;
    public const uint RunForward = 0x44000007;
    public const uint TurnRight = 0x6500000D;
    public const uint TurnLeft = 0x6500000E;
    public const uint SideStepRight = 0x6500000F;
    public const uint SideStepLeft = 0x65000010;

    private const float FadeSeconds = 0.18f;

    private readonly MotionTable? _table;
    private readonly Func<uint, PartAnimation?> _animations;
    private readonly PartFrame[] _rest;
    private readonly PartFrame[] _pose;
    private readonly PartFrame[] _fadeFrom;
    private readonly List<Playing> _queue = new();
    private int _index, _cycleStart;
    private double _frame;
    private float _fadeLeft;
    private int _serial;

    /// <param name="table">The object's motion table; null leaves it in its rest pose.</param>
    /// <param name="animations">Looks up an Animation (0x03…), returning null if it can't be read.</param>
    /// <param name="restPose">Per-part frames used when nothing is playing (the Setup's default placement).</param>
    public AnimationSequencer(MotionTable? table, Func<uint, PartAnimation?> animations, IReadOnlyList<PartFrame> restPose)
    {
        _table = table;
        _animations = animations;
        _rest = restPose.ToArray();
        _pose = restPose.ToArray();
        _fadeFrom = restPose.ToArray();
        Style = table is null ? NonCombat : table.StyleDefaults.ContainsKey(NonCombat) ? NonCombat : table.DefaultStyle;
    }

    /// <summary>The current frame of every part (object-relative, AC axes).</summary>
    public IReadOnlyList<PartFrame> Pose => _pose;

    public uint Style { get; private set; }
    /// <summary>The motion being cycled, or 0 before the first <see cref="Play"/>.</summary>
    public uint Motion { get; private set; }
    public float Speed { get; private set; } = 1f;

    /// <summary>Whether anything is playing (a motion table was given and resolved to an animation).</summary>
    public bool IsPlaying => _queue.Count > 0;

    /// <summary>The animation now playing (0 when none), its frame position, and whether it runs forward (for sound hooks).</summary>
    public uint CurrentAnimation => _queue.Count > 0 ? _queue[_index].Anim.Id : 0;
    public double CurrentFrame => _frame;
    public bool PlayingForward => _queue.Count == 0 || _queue[_index].Rate >= 0;

    /// <summary>Changes whenever a new segment starts playing (a link, a cycle, a loop coming round), for hook trackers.</summary>
    public int SegmentSerial => _serial;

    /// <summary>Changes whenever a new motion takes over, cutting short what was playing (not when a segment runs out by itself).</summary>
    public int MotionSerial { get; private set; }

    /// <summary>Whether the current segment is one held frame (a door at rest), not a moving animation.</summary>
    public bool SegmentHeld => _queue.Count > 0 && _queue[_index].Framerate == 0;

    /// <summary>The frame the current segment started from: its first frame, or its last when it plays backwards.</summary>
    public int SegmentStartFrame => _queue.Count == 0 ? 0 : _queue[_index].Rate >= 0 ? _queue[_index].Low : _queue[_index].High;

    /// <summary>The frame the current segment ends on: its last, or its first when it plays backwards.</summary>
    public int SegmentEndFrame => _queue.Count == 0 ? 0 : _queue[_index].Rate >= 0 ? _queue[_index].High : _queue[_index].Low;

    /// <summary>
    /// True once nothing changes any more: no cross-fade, no link left to play, and the cycle is
    /// a held frame (a door standing open or closed). The pose stays put until the next motion.
    /// </summary>
    public bool IsStill => _queue.Count > 0 && _fadeLeft <= 0 && _index >= _cycleStart
        && _queue.Skip(_cycleStart).All(p => p.Framerate == 0);

    /// <summary>
    /// Plays what <paramref name="state"/> describes: forward motion first, else sidestep, else
    /// turning, else standing. Doors hold their On (open) or Off (closed) motion this way.
    /// With <paramref name="immediate"/> the new cycle starts at once, without its link or a
    /// cross-fade: for the state an object is in when it first appears.
    /// </summary>
    public void SetMotion(MotionState state, bool immediate = false)
    {
        if (_table is null) return;
        uint style = _table.StyleDefaults.ContainsKey(state.Stance) || HasAnyCycle(state.Stance) ? state.Stance : Style;
        var (motion, speed) = ChooseMotion(state, _table, style);
        Play(style, motion, speed, immediate);
    }

    /// <summary>Play the fall from the current pose, then hold the corpse pose. Most tables
    /// define the fall only from Ready, even for a creature dying mid-stride or mid-swing.</summary>
    public bool PlayDeath(uint stance)
    {
        if (_table is null) return false;
        if (Motion == Dead) return true;
        foreach (uint style in new[] { stance, Style, _table.DefaultStyle, NonCombat }.Distinct())
        {
            var final = _table.GetCycle(style, Dead);
            if (final is null) continue;
            var link = style == Style ? _table.GetLink(style, Motion, Dead) : null;
            link ??= _table.GetLink(style, _table.StyleDefaults.GetValueOrDefault(style, Ready), Dead);
            link ??= _table.GetLink(style, Ready, Dead);
            if (link is null) continue;
            Style = style;
            Motion = Dead;
            Speed = 1f;
            StartQueue(link, final, 1f, 1f, fade: true);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Maps a motion state to the one cycle to show, with its speed. Backwards, left-turn and
    /// left-sidestep motions fall back to their mirror played in reverse when the table lacks them.
    /// </summary>
    public static (uint Motion, float Speed) ChooseMotion(MotionState s, MotionTable table, uint style)
    {
        uint forward = s.ForwardCommand;
        if (forward != 0 && forward != Ready)
        {
            if (table.GetCycle(style, forward) is null && forward == WalkBackwards) return (WalkForward, -0.65f * s.ForwardSpeed);
            return (forward, s.ForwardSpeed);
        }
        if (s.SideStepCommand is uint side and not 0)
        {
            if (table.GetCycle(style, side) is null && side == SideStepLeft) return (SideStepRight, -s.SideStepSpeed);
            return (side, s.SideStepSpeed);
        }
        if (s.TurnCommand is uint turn and not 0)
        {
            if (table.GetCycle(style, turn) is null && turn == TurnLeft) return (TurnRight, -s.TurnSpeed);
            return (turn, s.TurnSpeed);
        }
        return (Ready, 1f);
    }

    /// <summary>
    /// How fast the object moves while doing what <paramref name="state"/> describes, from the
    /// motion table itself: each of the forward, sidestep and turn cycles contributes its root
    /// motion (the animation's per-frame root offsets plus the motion's own velocity and omega)
    /// times its speed, the way AC moves objects with their animations. Velocity is m/s and
    /// omega rad/s, both object-relative AC axes (+y forward, +x right, +z up); the heading
    /// (clockwise) changes at −Omega.Z. Zero without a table. Use it to move other objects
    /// between server positions at the pace their feet show.
    /// </summary>
    public (Vector3 Velocity, Vector3 Omega) StateMotion(MotionState state)
    {
        if (_table is null) return (Vector3.Zero, Vector3.Zero);
        uint style = _table.StyleDefaults.ContainsKey(state.Stance) || HasAnyCycle(state.Stance) ? state.Stance : Style;
        var velocity = Vector3.Zero;
        var omega = Vector3.Zero;
        void Add(uint command, float speed, uint mirrorOf, uint mirror, float mirrorFactor)
        {
            if (command is 0 or Ready) return;
            var cycle = _table.GetCycle(style, command);
            if (cycle is null && command == mirrorOf && _table.GetCycle(style, mirror) is { } m) { cycle = m; speed *= mirrorFactor; }
            if (cycle is null) return;
            var (v, w) = RootMotion(cycle, _animations);
            velocity += v * speed;
            omega += w * speed;
        }
        Add(state.ForwardCommand, state.ForwardSpeed, WalkBackwards, WalkForward, -0.65f);
        Add(state.SideStepCommand ?? 0, state.SideStepSpeed, SideStepLeft, SideStepRight, -1f);
        Add(state.TurnCommand ?? 0, state.TurnSpeed, TurnLeft, TurnRight, -1f);
        return (velocity, omega);
    }

    /// <summary>
    /// A motion's movement at speed 1: the root offsets of its animations' frames (PosFrames)
    /// over the time they take to play, plus its Velocity; and its Omega. For the human run
    /// cycle that is 4 m/s forward, the speed AC's physics gives running at run rate 1.
    /// </summary>
    public static (Vector3 Velocity, Vector3 Omega) RootMotion(MotionData data, Func<uint, PartAnimation?> animations)
    {
        var offset = Vector3.Zero;
        double seconds = 0;
        foreach (var seg in data.Anims)
        {
            if (seg.Framerate == 0 || animations(seg.AnimId) is not { FrameCount: > 0 } anim) continue;
            int high = seg.HighFrame < 0 || seg.HighFrame >= anim.FrameCount ? anim.FrameCount - 1 : seg.HighFrame;
            int low = Math.Clamp(seg.LowFrame, 0, high);
            seconds += (high - low + 1) / Math.Abs((double)seg.Framerate);
            if (anim.PosFrames.Count < anim.FrameCount) continue;
            var sum = Vector3.Zero;
            for (int f = low; f <= high; f++) sum += anim.PosFrames[f].Origin;
            offset += seg.Framerate < 0 ? -sum : sum; // played backwards, the offsets are undone
        }
        var velocity = seconds > 0 ? offset / (float)seconds : Vector3.Zero;
        return (velocity + data.Velocity, data.Omega);
    }

    /// <summary>
    /// Switches to <paramref name="motion"/> in <paramref name="style"/>. A motion with a cycle
    /// becomes the loop (through the link from the current motion, if the table has one); a
    /// motion with only a link (an emote, an attack) plays once and returns to the current cycle.
    /// Unknown motions fall back to the style's default. The same motion again only changes speed.
    /// </summary>
    public void Play(uint style, uint motion, float speed = 1f, bool immediate = false)
    {
        if (_table is null) return;
        if (speed == 0) speed = 1f;

        if (style == Style && motion == Motion && _queue.Count > 0)
        {
            if (speed != Speed) Rescale(speed);
            return;
        }

        var cycle = _table.GetCycle(style, motion);
        if (cycle is null)
        {
            // An action: a link out of the current motion, then back to it.
            if (Motion != 0 && style == Style && _table.GetLink(style, Motion, motion) is { } action)
            {
                var resume = _table.GetCycle(Style, Motion);
                StartQueue(action, resume, speed, Speed, fade: true);
                return;
            }
            uint fallback = _table.StyleDefaults.GetValueOrDefault(style, Ready);
            cycle = _table.GetCycle(style, fallback) ?? _table.GetCycle(_table.DefaultStyle, _table.StyleDefaults.GetValueOrDefault(_table.DefaultStyle, Ready));
            if (cycle is null) return;
            motion = fallback;
            speed = 1f;
            if (style == Style && motion == Motion && _queue.Count > 0) return;
        }

        var link = !immediate && speed > 0 && Motion != 0 && style == Style ? _table.GetLink(style, Motion, motion) : null;
        Style = style;
        Motion = motion;
        Speed = speed;
        StartQueue(link, cycle, speed, speed, fade: !immediate);
    }

    /// <summary>
    /// Plays <paramref name="motion"/> once out of the current motion and then carries on with it:
    /// the link animation if the table has one (spell gestures, emotes), else the motion's own
    /// cycle played through a single time. False if the table has neither.
    /// </summary>
    public bool PlayOnce(uint style, uint motion, float speed = 1f)
    {
        if (_table is null || Motion == 0) return false;
        if (speed <= 0) speed = 1f;
        var resume = _table.GetCycle(Style, Motion);
        var once = style == Style ? _table.GetLink(Style, Motion, motion) : null;
        once ??= _table.GetCycle(style, motion);
        if (once is null) return false;
        StartQueue(once, resume, speed, Speed, fade: true);
        return true;
    }

    /// <summary>How long what plays once (a gesture, a link) takes before the loop after it, in seconds.</summary>
    public double OnceSeconds
    {
        get
        {
            double seconds = 0;
            for (int i = 0; i < _cycleStart && i < _queue.Count; i++) seconds += (_queue[i].High - _queue[i].Low + 1) / Math.Abs((double)_queue[i].Rate);
            return seconds;
        }
    }

    /// <summary>Loops one animation regardless of the motion table (e.g. a Setup's DefaultAnimation: portals, lifestones).</summary>
    public void Loop(uint animId, float framerate = 30f)
    {
        Motion = 0;
        StartQueue(null, new MotionData([new AnimSegment(animId, 0, -1, framerate)], Vector3.Zero, Vector3.Zero), 1f, 1f, fade: true);
    }

    /// <summary>Advances time and recomputes <see cref="Pose"/>.</summary>
    public void Advance(double seconds)
    {
        if (_queue.Count == 0) return;

        _frame += _queue[_index].Rate * seconds;
        for (int guard = 0; guard < 32; guard++)
        {
            var p = _queue[_index];
            double overSeconds;
            if (p.Rate > 0 && _frame >= p.High + 1) overSeconds = (_frame - (p.High + 1)) / p.Rate;
            else if (p.Rate < 0 && _frame < p.Low) overSeconds = (p.Low - _frame) / -p.Rate;
            else break;

            _serial++;
            if (_index + 1 < _queue.Count) _index++;
            else if (_cycleStart < _queue.Count) _index = _cycleStart;
            else { _frame = p.Rate > 0 ? p.High + 0.999 : p.Low; break; } // nothing loops: hold the end
            var next = _queue[_index];
            _frame = next.Rate >= 0 ? next.Low + overSeconds * next.Rate : next.High + 1 + overSeconds * next.Rate;
        }

        Sample(_queue[_index], _frame, _pose);
        if (_fadeLeft > 0)
        {
            _fadeLeft = Math.Max(0, _fadeLeft - (float)seconds);
            float w = 1f - _fadeLeft / FadeSeconds;
            for (int i = 0; i < _pose.Length; i++)
                _pose[i] = Blend(_fadeFrom[i], _pose[i], w);
        }
    }

    private void StartQueue(MotionData? once, MotionData? cycle, float onceSpeed, float cycleSpeed, bool fade)
    {
        Array.Copy(_pose, _fadeFrom, _pose.Length);
        _fadeLeft = fade && _queue.Count > 0 ? FadeSeconds : 0;

        _queue.Clear();
        if (once is not null) Append(once, onceSpeed, wraps: false);
        _cycleStart = _queue.Count;
        if (cycle is not null) Append(cycle, cycleSpeed, wraps: cycle.Anims.Count == 1);

        _index = 0;
        _serial++;
        MotionSerial++;
        if (_queue.Count > 0)
        {
            var first = _queue[0];
            _frame = first.Rate >= 0 ? first.Low : first.High + 0.999;
        }
        Advance(0);
    }

    /// <param name="wraps">Whether the segment loops on itself, so its last frame blends into its first.</param>
    private void Append(MotionData data, float speed, bool wraps)
    {
        foreach (var seg in data.Anims)
        {
            if (_animations(seg.AnimId) is not { FrameCount: > 0 } anim) continue;
            int high = seg.HighFrame < 0 || seg.HighFrame >= anim.FrameCount ? anim.FrameCount - 1 : seg.HighFrame;
            int low = Math.Clamp(seg.LowFrame, 0, high);
            if (seg.Framerate == 0) high = low; // a held pose (a door's open or closed frame)
            float rate = seg.Framerate * speed;
            if (Math.Abs(rate) < 1e-3f) rate = 1e-3f; // a still frame: effectively holds
            _queue.Add(new Playing(anim, low, high, seg.Framerate, rate, wraps));
        }
    }

    private void Rescale(float speed)
    {
        Speed = speed;
        for (int i = _cycleStart; i < _queue.Count; i++)
        {
            float rate = _queue[i].Framerate * speed;
            _queue[i] = _queue[i] with { Rate = Math.Abs(rate) < 1e-3f ? 1e-3f : rate };
        }
    }

    private bool HasAnyCycle(uint style) => _table!.Cycles.Keys.Any(k => k >> 16 == (style & 0xFFFF));

    /// <summary>Interpolates between the two keyframes around <paramref name="frame"/>, wrapping within the segment.</summary>
    private void Sample(Playing p, double frame, PartFrame[] pose)
    {
        int i = Math.Clamp((int)Math.Floor(frame), p.Low, p.High);
        int j = i + 1 > p.High ? (p.Wraps ? p.Low : p.High) : i + 1;
        float t = (float)Math.Clamp(frame - i, 0, 1);
        var a = p.Anim.Frames[i];
        var b = p.Anim.Frames[j];
        for (int part = 0; part < pose.Length; part++)
            pose[part] = part < a.Length && part < b.Length ? Blend(a[part], b[part], t) : _rest[part];
    }

    private static PartFrame Blend(PartFrame a, PartFrame b, float t) =>
        new(Vector3.Lerp(a.Origin, b.Origin, t), Quaternion.Slerp(a.Orientation, b.Orientation, t));

    private readonly record struct Playing(PartAnimation Anim, int Low, int High, float Framerate, float Rate, bool Wraps);
}
