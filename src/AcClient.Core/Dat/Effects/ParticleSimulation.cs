using System.Numerics;

namespace AcClient.Core.Dat.Effects;

/// <summary>A position and orientation in AC world axes (x east, y north, z up).</summary>
public readonly record struct EffectFrame(Vector3 Origin, Quaternion Rotation)
{
    public static EffectFrame Identity => new(Vector3.Zero, Quaternion.Identity);
    public Vector3 Rotate(Vector3 v) => Vector3.Transform(v, Rotation);
}

/// <summary>One live particle: where it is (AC world axes), how big (multiplier of its GfxObj) and how transparent (0 opaque … 1 invisible).</summary>
public struct Particle
{
    public Vector3 Position;
    public float Scale;
    public float Transparency;
    /// <summary>Spin about the view axis in radians (the GR/LR types turn their card as it flies).</summary>
    public float Spin;
    /// <summary>
    /// Its orientation in AC world axes, for a particle drawn as a solid shape (a ribbon, a ring):
    /// the part's at birth, turned about C by |C| radians a second for the GR/LR types, and
    /// following the part for parent-local ones.
    /// </summary>
    public Quaternion Orientation;

    internal double Age, Lifespan;
    internal Vector3 Offset, A, B, C;
    internal float StartScale, FinalScale, StartTrans, FinalTrans;
    internal EffectFrame Birth;
}

/// <summary>
/// Runs one emitter: births particles at its rate until it stops (after TotalSeconds or
/// TotalParticles, or when told to), moves each by its <see cref="ParticleType"/>, and fades and
/// scales them over their life. Engine-free; positions are in AC world axes. Movement follows
/// the retail client as documented by ACViewer: p = origin + offset + t·A + t²/2·B for the
/// velocity/parabolic types, sin/cos orbits for Swarm, and the radial Explode/Implode forms.
/// </summary>
public sealed class ParticleSimulation
{
    private readonly Random _rng;
    private readonly Vector3 _hookOffset;
    private readonly Particle[] _particles;
    private int _count;
    private double _time, _lastEmit;
    private int _emitted;
    private bool _started;
    private Vector3 _lastEmitPosition;

    /// <param name="info">The emitter description.</param>
    /// <param name="hookOffset">The CreateParticle hook's offset from the part, in the part's axes.</param>
    public ParticleSimulation(ParticleEmitterInfo info, Vector3 hookOffset = default, Random? rng = null)
    {
        Info = info;
        _hookOffset = hookOffset;
        _rng = rng ?? Random.Shared;
        _particles = new Particle[Math.Clamp(info.MaxParticles, 1, 2048)];
    }

    public ParticleEmitterInfo Info { get; }

    /// <summary>Live particles; only the first <see cref="Count"/> are valid.</summary>
    public ReadOnlySpan<Particle> Particles => _particles.AsSpan(0, _count);
    public int Count => _count;

    /// <summary>False once the emitter has stopped making new particles.</summary>
    public bool IsEmitting { get; private set; } = true;

    /// <summary>True when it has stopped and every particle has died: the emitter can be removed.</summary>
    public bool IsFinished => !IsEmitting && _count == 0;

    /// <summary>Stops births; live particles finish their lives (StopParticle).</summary>
    public void Stop() => IsEmitting = false;

    /// <summary>Stops and removes every particle at once (DestroyParticle).</summary>
    public void Destroy()
    {
        IsEmitting = false;
        _count = 0;
    }

    /// <summary>Advances by <paramref name="dt"/> seconds with the emitter's part at <paramref name="part"/>.</summary>
    public void Update(double dt, EffectFrame part)
    {
        _time += Math.Max(dt, 0);
        if (Info.TotalSeconds > 0 && _time >= Info.TotalSeconds) IsEmitting = false;

        // Age and cull.
        for (int i = 0; i < _count;)
        {
            ref var p = ref _particles[i];
            p.Age += dt;
            if (p.Age >= p.Lifespan) _particles[i] = _particles[--_count];
            else i++;
        }

        if (!_started)
        {
            _started = true;
            _lastEmit = _time;
            _lastEmitPosition = part.Origin;
            for (int i = 0; i < Info.InitialParticles && CanEmit(); i++) Emit(part);
        }
        EmitDue(part);

        for (int i = 0; i < _count; i++) Place(ref _particles[i], part);
    }

    private bool CanEmit() =>
        IsEmitting && _count < _particles.Length && (Info.TotalParticles <= 0 || _emitted < Info.TotalParticles);

    private void EmitDue(EffectFrame part)
    {
        if (Info.EmitterType == EmitterType.BirthratePerMeter)
        {
            if (CanEmit() && Vector3.Distance(part.Origin, _lastEmitPosition) > Info.Birthrate)
            {
                Emit(part);
                _lastEmitPosition = part.Origin;
            }
            return;
        }

        double rate = Math.Max(Info.Birthrate, 0.001);
        // Catch up on missed births, but not by more than a full emitter's worth after a hitch.
        double due = Math.Floor((_time - _lastEmit) / rate);
        if (due < 1) return;
        int births = (int)Math.Min(due, _particles.Length);
        for (int i = 0; i < births; i++)
        {
            if (!CanEmit())
            {
                // Full: the birth waits for a place, it is not lost. A steady glow is one short-lived
                // particle remade as it dies; dropping the birth would leave a gap each time.
                return;
            }
            _lastEmit = Math.Max(_lastEmit + rate, _time - rate * (births - i - 1) - rate);
            Emit(part);
        }
    }

    private void Emit(EffectFrame part)
    {
        var info = Info;
        var p = new Particle
        {
            Lifespan = Math.Max(0, info.Lifespan + info.LifespanRand * Signed()),
            Birth = part,
            StartScale = Math.Clamp(info.StartScale + Signed() * info.ScaleRand, 0.1f, 10f),
            FinalScale = Math.Clamp(info.FinalScale + Signed() * info.ScaleRand, 0.1f, 10f),
            StartTrans = Math.Clamp(info.StartTrans + Signed() * info.TransRand, 0f, 1f),
            FinalTrans = Math.Clamp(info.FinalTrans + Signed() * info.TransRand, 0f, 1f),
        };
        p.Offset = part.Rotate(_hookOffset + RandomOffset());

        Vector3 a = info.A * Lerp(info.MinA, info.MaxA), b = info.B * Lerp(info.MinB, info.MaxB), c = info.C * Lerp(info.MinC, info.MaxC);
        switch (info.ParticleType)
        {
            case ParticleType.Still:
                break;
            case ParticleType.LocalVelocity:
                p.A = part.Rotate(a);
                break;
            case ParticleType.ParabolicLVGA or ParticleType.ParabolicLVGAGR or ParticleType.Swarm:
                p.A = part.Rotate(a); p.B = b; p.C = c;
                break;
            case ParticleType.ParabolicLVLA or ParticleType.ParabolicLVLALR:
                p.A = part.Rotate(a); p.B = part.Rotate(b); p.C = part.Rotate(c);
                break;
            case ParticleType.Explode:
            {
                p.A = a; p.B = b;
                double yaw = (_rng.NextDouble() * 2 - 1) * Math.PI, pitch = (_rng.NextDouble() * 2 - 1) * Math.PI;
                float cp = (float)Math.Cos(pitch);
                var dir = new Vector3((float)Math.Cos(yaw) * c.X * cp, (float)Math.Sin(yaw) * c.Y * cp, (float)Math.Sin(pitch) * c.Z * cp);
                p.C = dir.LengthSquared() < 1e-12f ? Vector3.Zero : Vector3.Normalize(dir);
                break;
            }
            case ParticleType.Implode:
                p.A = a; p.B = b;
                p.Offset *= c;
                p.C = p.Offset;
                break;
            default: // GlobalVelocity, ParabolicGVGA(GR) and anything unknown: all global
                p.A = a; p.B = b; p.C = c;
                break;
        }

        _particles[_count++] = p;
        _emitted++;
        // Its last one: without this it would never count as finished, and repeating effects pile up.
        if (Info.TotalParticles > 0 && _emitted >= Info.TotalParticles) IsEmitting = false;
        Place(ref _particles[_count - 1], part);
    }

    /// <summary>Sets a particle's position, scale and transparency for its age.</summary>
    private void Place(ref Particle p, EffectFrame part)
    {
        float t = (float)p.Age;
        Vector3 rel = Info.ParticleType switch
        {
            ParticleType.Still => p.Offset,
            ParticleType.LocalVelocity or ParticleType.GlobalVelocity => p.Offset + t * p.A,
            ParticleType.Swarm => p.Offset + t * p.A + new Vector3(
                p.C.X * MathF.Cos(t * p.B.X), p.C.Y * MathF.Sin(t * p.B.Y), p.C.Z * MathF.Cos(t * p.B.Z)),
            ParticleType.Explode => p.Offset + t * t * p.B + t * p.A.X * p.C,
            ParticleType.Implode => p.Offset + t * t * p.B + MathF.Cos(p.A.X * t) * p.C,
            _ => p.Offset + t * p.A + 0.5f * t * t * p.B,
        };

        // Parent-local particles ride along with the part; the rest stay where they were born.
        p.Position = Info.IsParentLocal
            ? part.Origin + Vector3.Transform(rel, part.Rotation * Quaternion.Conjugate(p.Birth.Rotation))
            : p.Birth.Origin + rel;

        float k = p.Lifespan > 0 ? Math.Min((float)(p.Age / p.Lifespan), 1f) : 1f;
        p.Scale = p.StartScale + (p.FinalScale - p.StartScale) * k;
        p.Transparency = p.StartTrans + (p.FinalTrans - p.StartTrans) * k;
        var orientation = p.Birth.Rotation;
        if (Info.ParticleType is ParticleType.ParabolicLVGAGR or ParticleType.ParabolicLVLALR or ParticleType.ParabolicGVGAGR)
        {
            p.Spin = t * (p.C.X + p.C.Y + p.C.Z); // a camera-facing card can only turn in its plane: the spin's signed rate
            float rate = p.C.Length();
            if (rate > 1e-6f) orientation = Quaternion.CreateFromAxisAngle(p.C / rate, rate * t) * orientation;
        }
        p.Orientation = Info.IsParentLocal ? part.Rotation * Quaternion.Conjugate(p.Birth.Rotation) * orientation : orientation;
    }

    /// <summary>A random offset perpendicular to OffsetDir, MinOffset..MaxOffset long.</summary>
    private Vector3 RandomOffset()
    {
        var info = Info;
        if (info.MaxOffset <= 0 && info.MinOffset <= 0) return Vector3.Zero;
        var v = new Vector3(Signed(), Signed(), Signed());
        var d = info.OffsetDir.LengthSquared() > 1e-12f ? Vector3.Normalize(info.OffsetDir) : Vector3.Zero;
        v -= d * Vector3.Dot(d, v);
        if (v.LengthSquared() < 1e-12f) return Vector3.Zero;
        return Vector3.Normalize(v) * Lerp(info.MinOffset, info.MaxOffset);
    }

    private float Signed() => (float)(_rng.NextDouble() * 2 - 1);
    private float Lerp(float min, float max) => min + (max - min) * (float)_rng.NextDouble();
}
