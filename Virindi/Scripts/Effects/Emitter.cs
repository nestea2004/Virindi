using AcClient.Core.Dat.Effects;
using Godot;
using SysQuaternion = System.Numerics.Quaternion;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.Effects;

/// <summary>
/// One running particle emitter. The node sits where the emitter is attached (a part of an
/// object); its <see cref="ParticleSimulation"/> works in AC axes, and the particles are drawn
/// as one MultiMesh of camera-facing quads placed in world space (so particles that are not
/// parent-local stay where they were born when the object moves).
/// </summary>
public partial class Emitter : Node3D
{
    private readonly ParticleSimulation _sim;
    private readonly MultiMeshInstance3D? _draw;
    private readonly MultiMesh? _multimesh;
    /// <summary>Floats per instance: a 3x4 transform, a colour, custom data.</summary>
    private const int Stride = 20;
    private float[] _buffer = [];
    private readonly bool _solid;
    /// <summary>The particle picture's reach from its centre at scale 1 (for the culling bounds).</summary>
    private readonly float _reach = 1f;

    /// <param name="info">The emitter description (0x32…).</param>
    /// <param name="hookOffset">The CreateParticle hook's offset from the part, in AC part axes.</param>
    /// <param name="visual">The particle picture; null draws nothing (the simulation still runs, so timing holds).</param>
    public Emitter(ParticleEmitterInfo info, SysVector3 hookOffset, ParticleVisual? visual, uint emitterId = 0)
    {
        EmitterId = emitterId;
        Name = $"Emitter {info.Id:X8}";
        _sim = new ParticleSimulation(info, hookOffset);
        if (visual is null) return;
        _solid = visual.Solid;
        var box = visual.Mesh.GetAabb();
        _reach = Math.Max(1f, Math.Max(box.Position.Length(), box.End.Length()));

        _multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true, // x = spin
            Mesh = visual.Mesh,
            InstanceCount = Math.Clamp(info.MaxParticles, 1, 2048),
            VisibleInstanceCount = 0,
        };
        _buffer = new float[_multimesh.InstanceCount * Stride];
        _draw = new MultiMeshInstance3D
        {
            Multimesh = _multimesh,
            MaterialOverride = visual.Material,
            TopLevel = true, // instance transforms are world positions
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_draw);
    }

    /// <summary>The id the script gave this emitter (for StopParticle / DestroyParticle); 0 = none.</summary>
    public uint EmitterId { get; }

    public ParticleSimulation Simulation => _sim;

    /// <summary>True once it has stopped emitting and every particle has died.</summary>
    public bool IsFinished => _sim.IsFinished;

    public void Stop() => _sim.Stop();
    public void Destroy() => _sim.Destroy();

    /// <summary>Advances the particles; call after this node has been moved to the part's current place.</summary>
    public void Step(double delta)
    {
        if (!IsInsideTree()) return;
        var global = GlobalTransform;
        float objectScale = global.Basis.Scale.X;
        _sim.Update(delta, ToAc(global));
        if (_multimesh is null || _draw is null) return;

        var particles = _sim.Particles;
        int n = Math.Min(particles.Length, _multimesh.InstanceCount);
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = -min;
        for (int i = 0; i < n; i++)
        {
            var p = particles[i];
            var pos = new Vector3(p.Position.X, p.Position.Z, -p.Position.Y);
            float s = p.Scale * objectScale;
            int o = i * Stride;
            if (_solid)
            {
                // A solid shape keeps its orientation (AC axes to Godot: x, z, -y).
                var q = p.Orientation;
                var b = new Basis(new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized()).Scaled(Vector3.One * s);
                _buffer[o + 0] = b.X.X; _buffer[o + 1] = b.Y.X; _buffer[o + 2] = b.Z.X; _buffer[o + 3] = pos.X;
                _buffer[o + 4] = b.X.Y; _buffer[o + 5] = b.Y.Y; _buffer[o + 6] = b.Z.Y; _buffer[o + 7] = pos.Y;
                _buffer[o + 8] = b.X.Z; _buffer[o + 9] = b.Y.Z; _buffer[o + 10] = b.Z.Z; _buffer[o + 11] = pos.Z;
            }
            else
            {
                _buffer[o + 0] = s; _buffer[o + 1] = 0; _buffer[o + 2] = 0; _buffer[o + 3] = pos.X;
                _buffer[o + 4] = 0; _buffer[o + 5] = s; _buffer[o + 6] = 0; _buffer[o + 7] = pos.Y;
                _buffer[o + 8] = 0; _buffer[o + 9] = 0; _buffer[o + 10] = s; _buffer[o + 11] = pos.Z;
            }
            _buffer[o + 12] = 1; _buffer[o + 13] = 1; _buffer[o + 14] = 1; _buffer[o + 15] = 1f - p.Transparency;
            _buffer[o + 16] = p.Spin;
            min = min.Min(pos - Vector3.One * (s * _reach));
            max = max.Max(pos + Vector3.One * (s * _reach));
        }
        _multimesh.Buffer = _buffer;
        _multimesh.VisibleInstanceCount = n;
        // Instance positions are world space and change every frame: give culling explicit bounds.
        _draw.CustomAabb = n > 0 ? new Aabb(min, max - min) : new Aabb();
    }

    /// <summary>A Godot global transform as an AC-axes frame (godot = (x, z, -y)).</summary>
    public static EffectFrame ToAc(Transform3D t)
    {
        var q = t.Basis.GetRotationQuaternion();
        return new EffectFrame(new SysVector3(t.Origin.X, -t.Origin.Z, t.Origin.Y), new SysQuaternion(q.X, -q.Z, q.Y, q.W));
    }
}
