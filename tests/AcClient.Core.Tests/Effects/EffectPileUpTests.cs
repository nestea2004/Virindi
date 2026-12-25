using AcClient.Core.Dat.Effects;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Effects;

/// <summary>
/// Many lasting effects are scripts that play themselves again and again, each time starting emitters
/// that end by themselves. If those never counted as finished they would pile up for as long as the
/// object is in sight (it brought the game down to 5 fps in the Gateway).
/// </summary>
public class EffectPileUpTests(EffectDatFixture dat, ITestOutputHelper output) : IClassFixture<EffectDatFixture>
{
    [Fact]
    public void Effects_that_repeat_do_not_pile_up()
    {
        if (dat.Portal is null) return;
        var lib = new EffectLibrary(dat.Portal);
        var repeating = dat.Scripts.Where(id => Repeats(lib, id)).ToList();
        Assert.NotEmpty(repeating);
        var piling = new System.Collections.Concurrent.ConcurrentBag<(uint Id, int Early, int Late)>();
        int most = 0;
        Parallel.ForEach(repeating, new ParallelOptions { MaxDegreeOfParallelism = 4 }, id =>
        {
            var (early, late) = Running(lib, id);
            lock (piling) most = Math.Max(most, late);
            if (late > early * 1.3 + 5) piling.Add((id, early, late));
        });
        output.WriteLine($"{repeating.Count} repeating scripts, {piling.Count} pile up, most emitters at once {most}");
        foreach (var (id, early, late) in piling.OrderByDescending(p => p.Late).Take(20)) output.WriteLine($"0x{id:X8}: {early} emitters after 40 s, {late} after 80 s");
        Assert.Empty(piling);
    }

    private static bool Repeats(EffectLibrary lib, uint start)
    {
        var seen = new HashSet<uint>();
        var todo = new Stack<uint>([start]);
        while (todo.TryPop(out uint id))
            foreach (var h in lib.GetScript(id)?.Hooks ?? [])
                if (h.Hook is CallScriptHook c) { if (c.ScriptId == start) return true; if (seen.Add(c.ScriptId)) todo.Push(c.ScriptId); }
        return false;
    }

    /// <summary>Emitters still there after 40 and 80 seconds, as the client's effect player keeps them.</summary>
    private static (int Early, int Late) Running(EffectLibrary lib, uint script)
    {
        const double step = 0.05;
        var runner = new ScriptRunner(lib.GetScript);
        var live = new List<(uint Name, ParticleSimulation Sim)>();
        runner.Play(script);
        int early = 0;
        for (int i = 0; i < 1600; i++)
        {
            runner.Update(step, hook =>
            {
                if (hook is CreateParticleHook c && lib.GetEmitter(c.EmitterInfoId) is { } info)
                {
                    if (c.EmitterId != 0) foreach (var (name, sim) in live) if (name == c.EmitterId) sim.Destroy();
                    live.Add((c.EmitterId, new ParticleSimulation(info, c.Offset.Origin, new Random(i))));
                }
                else if (hook is ParticleControlHook p)
                    foreach (var (name, sim) in live)
                        if (name == p.EmitterId) { if (p.Type == HookType.DestroyParticle) sim.Destroy(); else sim.Stop(); }
            });
            foreach (var (_, sim) in live) sim.Update(step, EffectFrame.Identity);
            live.RemoveAll(e => e.Sim.IsFinished);
            if (i == 799) early = live.Count;
        }
        return (early, live.Count);
    }
}
