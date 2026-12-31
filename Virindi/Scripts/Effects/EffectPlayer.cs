using AcClient.Core.Dat.Effects;
using AcClient.Core.World;
using Godot;

namespace Virindi.Effects;

/// <summary>
/// Plays physics scripts on the Node3D it is added to: fires the scripts' hooks on time and
/// runs the particle emitters they start, each placed on its part. Emitters that never stop
/// (portal swirls, lifestone glows, fires) keep going for as long as the player exists.
/// Add it as a direct child of the object's node, at identity.
/// </summary>
public partial class EffectPlayer : Node3D
{
    private readonly EffectResources _resources;
    private readonly ScriptRunner _runner;
    private readonly List<(Emitter Emitter, int Part, bool FromAnimation)> _emitters = new();

    /// <param name="resources">Shared effect data.</param>
    /// <param name="partTransform">
    /// Where part <c>i</c> is now, relative to this node's parent (the object), in Godot axes;
    /// null puts every emitter at the object's origin. Called every frame, so animated parts carry their effects.
    /// </param>
    public EffectPlayer(EffectResources resources, Func<int, Transform3D>? partTransform = null)
    {
        Name = "Effects";
        _resources = resources;
        _runner = new ScriptRunner(resources.Library.GetScript);
        PartTransform = partTransform;
    }

    public Func<int, Transform3D>? PartTransform { get; set; }

    /// <summary>
    /// Plays a script's sound hook (<see cref="SoundHook"/> or <see cref="SoundTableHook"/>: a
    /// spell's casting sound) for the object; null plays none. Animation sounds go their own way.
    /// </summary>
    public Action<EffectHook>? Sound { get; set; }

    /// <summary>Called for the hooks that change the object itself: Scale, SetOmega (spin), and the Transparent fades (whole object or one part).</summary>
    public Action<EffectHook>? ObjectHook { get; set; }

    /// <summary>Running emitters (for tests and the preview).</summary>
    public int EmitterCount => _emitters.Count;

    /// <summary>Live particles across all emitters.</summary>
    public int ParticleCount => _emitters.Sum(e => e.Emitter.Simulation.Count);

    /// <summary>Plays a physics script (0x33…). False when it can't be read.</summary>
    public bool Play(uint scriptId, float speed = 1f) => _runner.Play(scriptId, speed);

    /// <summary>Plays a script type (PlayScript enum) through a script table (0x34…) at an intensity. False when the table has none.</summary>
    public bool PlayType(uint tableId, uint scriptType, float intensity = 1f)
    {
        uint script = _resources.Library.ResolveScript(tableId, scriptType, intensity);
        return script != 0 && Play(script);
    }

    /// <summary>Stops every emitter (live particles finish) and forgets scripts still to come.</summary>
    public void StopAll()
    {
        _runner.Clear();
        foreach (var (e, _, _) in _emitters) e.Stop();
    }

    private readonly List<uint> _persistent = new();

    /// <summary>
    /// A teleport: ends every effect under way at once (a spell's glow, the recall's sparks) and
    /// starts the object's own lasting effects again. A teleport cuts scripts and animations off
    /// before the step that would end their particles, so without this they would hang on at the
    /// destination.
    /// </summary>
    public void EndTemporaryEffects()
    {
        _runner.Clear();
        foreach (var (e, _, _) in _emitters) e.QueueFree();
        _emitters.Clear();
        foreach (uint script in _persistent) Play(script);
    }

    /// <summary>
    /// Ends the particles the object's animations started (a gesture's sparks, the lifestone
    /// recall's glow), at once. A teleport cuts the animation off before the frame whose hook
    /// would end them, so without this they would hang on at the destination. Script and item
    /// effects are kept.
    /// </summary>
    public void EndAnimationEffects()
    {
        for (int i = _emitters.Count - 1; i >= 0; i--)
        {
            var (e, _, fromAnimation) = _emitters[i];
            if (!fromAnimation) continue;
            e.QueueFree();
            _emitters.RemoveAt(i);
        }
    }

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("spell effects");
        _runner.Update(delta, Fire);
        for (int i = _emitters.Count - 1; i >= 0; i--)
        {
            var (emitter, part, _) = _emitters[i];
            emitter.Transform = Place(part);
            emitter.Step(delta);
            if (emitter.IsFinished)
            {
                emitter.QueueFree();
                _emitters.RemoveAt(i);
            }
        }
    }

    private Transform3D Place(int part) =>
        part >= 0 && PartTransform is { } f ? f(part) : Transform3D.Identity;

    /// <summary>
    /// Fires a hook from the object's animation as its frames pass (spell-casting sparks on the
    /// hands). Its emitter names are kept apart from scripts' ones: a gesture starting again must
    /// not replace the emitter a spell's effect script is running under the same number.
    /// </summary>
    public void FireAnimationHook(EffectHook hook) => Fire(hook, AnimationNames);

    private const uint AnimationNames = 0x80000000;

    private void Fire(EffectHook hook) => Fire(hook, 0);

    private void Fire(EffectHook hook, uint names)
    {
        switch (hook)
        {
            case CallScriptHook call:
                _runner.Play(call.ScriptId, 1f, call.Pause);
                break;
            case CreateParticleHook c:
            {
                if (_resources.Library.GetEmitter(c.EmitterInfoId) is not { } info) return;
                // A named emitter replaces one of the same name (scripts restart their effects).
                uint name = c.EmitterId != 0 ? c.EmitterId | names : 0;
                if (name != 0) Remove(name, destroy: true);
                var emitter = new Emitter(info, c.Offset.Origin, _resources.Visual(info.DrawGfxObjId), name);
                int part = c.PartIndex; // 0xFFFFFFFF (-1) = the object itself
                emitter.Transform = Place(part);
                AddChild(emitter);
                _emitters.Add((emitter, part, names == AnimationNames));
                emitter.Step(0); // the initial particles appear this frame
                break;
            }
            case ParticleControlHook p:
                Remove(p.EmitterId | names, destroy: p.Type == HookType.DestroyParticle);
                break;
            case SoundHook or SoundTableHook when names == 0:
                Sound?.Invoke(hook);
                break;
            case ScaleHook or FadeHook or SpinHook:
                ObjectHook?.Invoke(hook);
                break;
        }
    }

    private void Remove(uint emitterId, bool destroy)
    {
        foreach (var (e, _, _) in _emitters)
        {
            if (e.EmitterId != emitterId) continue;
            if (destroy) e.Destroy(); else e.Stop();
        }
    }

    /// <summary>
    /// Adds a player to <paramref name="owner"/> running the object's persistent effects: the
    /// Setup's DefaultScript and the physics description's default script type (resolved through
    /// the object's script table, else the Setup's). Null when the object has none.
    /// </summary>
    public static EffectPlayer? AttachDefault(Node3D owner, WorldObject obj, World.ModelCache models, EffectResources resources,
        Func<int, Transform3D>? partTransform = null)
    {
        var setup = obj.SetupId >> 24 == 0x02 ? models.Library.GetSetup(obj.SetupId) : null;
        uint script = setup?.DefaultScript ?? 0;
        uint table = obj.PhysicsScriptTableId != 0 ? obj.PhysicsScriptTableId : setup?.DefaultScriptTable ?? 0;
        uint typed = obj.DefaultScriptType != 0 && table != 0 && !PlayScriptType.IsBarrier(obj.DefaultScriptType) // that one is for who walks into it
            ? resources.Library.ResolveScript(table, obj.DefaultScriptType, obj.DefaultScriptIntensity) : 0;
        if (script == 0 && typed == 0) return null;

        var player = new EffectPlayer(resources, partTransform);
        bool any = (script != 0 && player.Play(script)) | (typed != 0 && typed != script && player.Play(typed));
        if (script != 0) player._persistent.Add(script);
        if (typed != 0 && typed != script) player._persistent.Add(typed);
        if (!any)
        {
            player.Free();
            return null;
        }
        owner.AddChild(player);
        return player;
    }

    /// <summary>Part transforms for an unanimated Setup at rest (its Resting placement), for objects drawn as one baked mesh.</summary>
    public static Func<int, Transform3D> RestPose(AcClient.Core.Dat.Models.Setup setup, float scale = 1f)
    {
        var frames = setup.RestingFrames;
        var transforms = frames.Select(f => Scaled(new Transform3D(new Basis(ToGodot(f.Orientation)), World.ModelCache.ToGodot(f.Origin)), scale)).ToArray();
        return i => i < transforms.Length ? transforms[i] : Transform3D.Identity;
    }

    private static Transform3D Scaled(Transform3D t, float s) => s == 1f ? t : new Transform3D(t.Basis.Scaled(Vector3.One * s), t.Origin * s);

    /// <summary>An AC quaternion as a Godot one (same rotation, Godot axes).</summary>
    public static Quaternion ToGodot(System.Numerics.Quaternion q)
    {
        var g = new Quaternion(q.X, q.Z, -q.Y, q.W);
        return g.LengthSquared() > 1e-8f ? g.Normalized() : Quaternion.Identity;
    }
}
