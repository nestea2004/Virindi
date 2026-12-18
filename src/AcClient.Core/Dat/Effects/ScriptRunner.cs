namespace AcClient.Core.Dat.Effects;

/// <summary>
/// Plays physics scripts on one object: fires each hook when its time comes. CallPES hooks are
/// followed here (the called script starts after its pause; scripts that call themselves loop);
/// every other hook goes to the caller.
/// </summary>
public sealed class ScriptRunner
{
    /// <summary>More concurrently running scripts than this on one object are dropped (runaway CallPES chains).</summary>
    public const int MaxRunning = 64;

    private readonly Func<uint, PhysicsScript?> _getScript;
    private readonly List<Running> _running = new();

    public ScriptRunner(Func<uint, PhysicsScript?> getScript) => _getScript = getScript;

    /// <summary>True while any script still has hooks to fire.</summary>
    public bool IsPlaying => _running.Count > 0;

    /// <summary>Starts a script (0x33…) after <paramref name="delay"/> seconds at <paramref name="speed"/> (2 = twice as fast). False when it can't be read.</summary>
    public bool Play(uint scriptId, float speed = 1f, double delay = 0)
    {
        if (_getScript(scriptId) is not { } script || _running.Count >= MaxRunning) return false;
        _running.Add(new Running(script, speed > 0 ? speed : 1f) { Elapsed = -delay });
        return true;
    }

    /// <summary>Forgets every running script (hooks already fired are not undone).</summary>
    public void Clear() => _running.Clear();

    /// <summary>Advances <paramref name="dt"/> seconds and hands each hook that falls due to <paramref name="fire"/>.</summary>
    public void Update(double dt, Action<EffectHook> fire)
    {
        // Index loop: hooks may start new scripts, appended at the end and handled next frame.
        int count = _running.Count;
        for (int i = 0; i < count; i++)
        {
            var run = _running[i];
            run.Elapsed += dt * run.Speed;
            var hooks = run.Script.Hooks;
            while (run.Next < hooks.Count && hooks[run.Next].StartTime <= run.Elapsed)
            {
                var hook = hooks[run.Next++].Hook;
                if (hook is CallScriptHook call) Play(call.ScriptId, run.Speed, call.Pause);
                else fire(hook);
            }
        }
        _running.RemoveAll(r => r.Next >= r.Script.Hooks.Count);
    }

    private sealed class Running(PhysicsScript script, float speed)
    {
        public PhysicsScript Script { get; } = script;
        public float Speed { get; } = speed;
        public double Elapsed;
        public int Next;
    }
}
