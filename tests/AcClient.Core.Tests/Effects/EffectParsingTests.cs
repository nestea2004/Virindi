using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Effects;
using AcClient.Core.Dat.Models;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Effects;

/// <summary>The real portal dat and every emitter, script and script-table id in it; empty when not installed.</summary>
public sealed class EffectDatFixture : IDisposable
{
    public static readonly string PortalPath = TestDats.File("client_portal.dat");

    public EffectDatFixture()
    {
        if (!File.Exists(PortalPath)) return;
        Portal = new DatDatabase(PortalPath);
        foreach (var e in Portal.Entries())
        {
            switch (e.Id >> 24)
            {
                case 0x32: Emitters.Add(e.Id); break;
                case 0x33: Scripts.Add(e.Id); break;
                case 0x34: Tables.Add(e.Id); break;
                case 0x02: Setups.Add(e.Id); break;
            }
        }
    }

    public DatDatabase? Portal { get; }
    public List<uint> Emitters { get; } = new();
    public List<uint> Scripts { get; } = new();
    public List<uint> Tables { get; } = new();
    public List<uint> Setups { get; } = new();

    public void Dispose() => Portal?.Dispose();
}

public class EffectParsingTests(EffectDatFixture dat, ITestOutputHelper output) : IClassFixture<EffectDatFixture>
{
    [Fact]
    public void Every_emitter_parses_exactly()
    {
        if (dat.Portal is null) return;
        int ok = 0;
        var failures = new List<string>();
        var types = new Dictionary<ParticleType, int>();
        foreach (uint id in dat.Emitters)
        {
            try
            {
                var e = ParticleEmitterInfo.Parse(dat.Portal.Read(id)!);
                if (e.Id != id || e.Trailing != 0) { failures.Add($"0x{id:X8}: id 0x{e.Id:X8}, {e.Trailing} trailing"); continue; }
                types[e.ParticleType] = types.GetValueOrDefault(e.ParticleType) + 1;
                ok++;
            }
            catch (Exception ex) { failures.Add($"0x{id:X8}: {ex.Message}"); }
        }
        output.WriteLine($"Emitters: {ok}/{dat.Emitters.Count} parsed exactly");
        output.WriteLine("Types: " + string.Join(", ", types.OrderBy(t => t.Key).Select(t => $"{t.Key}={t.Value}")));
        foreach (var f in failures.Take(10)) output.WriteLine(f);
        Assert.NotEmpty(dat.Emitters);
        Assert.Empty(failures);
        Assert.DoesNotContain(ParticleType.Unknown, types.Keys);
    }

    [Fact]
    public void Every_script_parses_exactly()
    {
        if (dat.Portal is null) return;
        int ok = 0, hooks = 0;
        var failures = new List<string>();
        var kinds = new Dictionary<HookType, int>();
        foreach (uint id in dat.Scripts)
        {
            try
            {
                var s = PhysicsScript.Parse(dat.Portal.Read(id)!);
                if (s.Id != id || s.Trailing != 0) { failures.Add($"0x{id:X8}: id 0x{s.Id:X8}, {s.Trailing} trailing"); continue; }
                foreach (var h in s.Hooks) kinds[h.Hook.Type] = kinds.GetValueOrDefault(h.Hook.Type) + 1;
                hooks += s.Hooks.Count;
                ok++;
            }
            catch (Exception ex) { failures.Add($"0x{id:X8}: {ex.Message}"); }
        }
        output.WriteLine($"Scripts: {ok}/{dat.Scripts.Count} parsed exactly, {hooks} hooks");
        output.WriteLine("Hooks: " + string.Join(", ", kinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
        foreach (var f in failures.Take(10)) output.WriteLine(f);
        Assert.NotEmpty(dat.Scripts);
        Assert.Empty(failures);
    }

    [Fact]
    public void Every_script_table_parses_exactly()
    {
        if (dat.Portal is null) return;
        int ok = 0;
        var failures = new List<string>();
        foreach (uint id in dat.Tables)
        {
            try
            {
                var t = PhysicsScriptTable.Parse(dat.Portal.Read(id)!);
                if (t.Id != id || t.Trailing != 0) { failures.Add($"0x{id:X8}: id 0x{t.Id:X8}, {t.Trailing} trailing"); continue; }
                ok++;
            }
            catch (Exception ex) { failures.Add($"0x{id:X8}: {ex.Message}"); }
        }
        output.WriteLine($"Script tables: {ok}/{dat.Tables.Count} parsed exactly");
        foreach (var f in failures.Take(10)) output.WriteLine(f);
        Assert.NotEmpty(dat.Tables);
        Assert.Empty(failures);
    }

    [Fact]
    public void Referenced_emitters_and_scripts_resolve()
    {
        if (dat.Portal is null) return;
        var lib = new EffectLibrary(dat.Portal);
        int emitterRefs = 0, emitterMissing = 0, scriptRefs = 0, scriptMissing = 0;
        foreach (uint id in dat.Scripts)
        foreach (var h in lib.GetScript(id)!.Hooks)
        {
            if (h.Hook is CreateParticleHook c) { emitterRefs++; if (lib.GetEmitter(c.EmitterInfoId) is null) emitterMissing++; }
            if (h.Hook is CallScriptHook s) { scriptRefs++; if (lib.GetScript(s.ScriptId) is null) scriptMissing++; }
        }
        foreach (uint id in dat.Tables)
        foreach (var list in lib.GetScriptTable(id)!.Scripts.Values)
        foreach (var s in list) { scriptRefs++; if (lib.GetScript(s.ScriptId) is null) scriptMissing++; }
        output.WriteLine($"Emitter references: {emitterRefs}, missing {emitterMissing}; script references: {scriptRefs}, missing {scriptMissing}");
        Assert.True(emitterMissing <= emitterRefs / 100);
        Assert.True(scriptMissing <= scriptRefs / 100);
    }

    [Fact]
    public void Emitter_pictures_load()
    {
        if (dat.Portal is null) return;
        var lib = new EffectLibrary(dat.Portal);
        var models = new ModelLibrary(dat.Portal);
        int ok = 0, polys = 0, hwDiffers = 0;
        var samples = new List<string>();
        foreach (uint id in dat.Emitters)
        {
            var e = lib.GetEmitter(id)!;
            if (e.HwGfxObjId != 0 && e.HwGfxObjId != e.GfxObjId) hwDiffers++;
            if (models.GetGfxObj(e.DrawGfxObjId) is not { } mesh) continue;
            ok++;
            polys += mesh.TriangleCount;
            if (samples.Count < 8)
                samples.Add($"0x{id:X8} {e.ParticleType} gfx 0x{e.GfxObjId:X8}/0x{e.HwGfxObjId:X8}: {mesh.TriangleCount} tris, bounds {mesh.BoundsMin} .. {mesh.BoundsMax}, surfaces {string.Join(",", mesh.Submeshes.Select(s => $"0x{s.SurfaceId:X8}"))}");
        }
        output.WriteLine($"Emitter GfxObjs loading: {ok}/{dat.Emitters.Count}, mean {polys / Math.Max(ok, 1)} triangles; hardware GfxObj differs on {hwDiffers}");
        foreach (var s in samples) output.WriteLine(s);
        Assert.True(ok >= dat.Emitters.Count * 95 / 100);
    }

    [Fact]
    public void Setups_with_default_scripts_are_listed()
    {
        if (dat.Portal is null) return;
        var lib = new EffectLibrary(dat.Portal);
        var models = new ModelLibrary(dat.Portal);
        int withScript = 0, resolved = 0;
        var samples = new List<string>();
        foreach (uint id in dat.Setups)
        {
            if (models.GetSetup(id) is not { DefaultScript: not 0 } setup) continue;
            withScript++;
            if (lib.GetScript(setup.DefaultScript) is { } s)
            {
                resolved++;
                if (samples.Count < 15) samples.Add($"setup 0x{id:X8} -> script 0x{s.Id:X8} ({s.Hooks.Count} hooks)");
            }
        }
        output.WriteLine($"Setups with a DefaultScript: {withScript}, resolving: {resolved}");
        foreach (var s in samples) output.WriteLine(s);
        Assert.Equal(withScript, resolved);
    }

    [Fact]
    public void Script_table_picks_by_intensity()
    {
        var data = new List<byte>();
        void U(uint v) => data.AddRange(BitConverter.GetBytes(v));
        void F(float v) => data.AddRange(BitConverter.GetBytes(v));
        U(0x34000001); U(1); U(PlayScriptType.Create); U(2); F(0.5f); U(0x33000010); F(1f); U(0x33000011);
        var table = PhysicsScriptTable.Parse(data.ToArray());
        Assert.Equal(0x33000010u, table.GetScript(PlayScriptType.Create, 0.2f));
        Assert.Equal(0x33000011u, table.GetScript(PlayScriptType.Create, 0.8f));
        Assert.Equal(0x33000011u, table.GetScript(PlayScriptType.Create, 5f));
        Assert.Equal(0u, table.GetScript(PlayScriptType.Destroy, 1f));
    }
}

public class ParticleSimulationTests(EffectDatFixture dat, ITestOutputHelper output) : IClassFixture<EffectDatFixture>
{
    [Fact]
    public void Every_emitter_simulates_without_nan()
    {
        if (dat.Portal is null) return;
        var lib = new EffectLibrary(dat.Portal);
        var rng = new Random(1);
        int peak = 0;
        foreach (uint id in dat.Emitters)
        {
            var sim = new ParticleSimulation(lib.GetEmitter(id)!, new Vector3(0, 0, 1), rng);
            var frame = new EffectFrame(new Vector3(10, 20, 30), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.7f));
            for (int step = 0; step < 90; step++)
            {
                sim.Update(1 / 30.0, frame with { Origin = frame.Origin + new Vector3(step * 0.05f, 0, 0) });
                foreach (var p in sim.Particles)
                {
                    Assert.True(float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y) && float.IsFinite(p.Position.Z), $"0x{id:X8}");
                    Assert.InRange(p.Transparency, 0f, 1f);
                }
            }
            peak = Math.Max(peak, sim.Count);
        }
        output.WriteLine($"Peak particles on one emitter: {peak}");
    }

    [Fact]
    public void Local_velocity_moves_along_the_parts_axes_and_dies_on_time()
    {
        // A synthetic emitter: one particle per 0.1 s, 1 s life, 2 m/s along local x.
        var info = Synthetic(ParticleType.LocalVelocity, a: new Vector3(2, 0, 0), birthrate: 0.1, lifespan: 1, max: 50);
        var sim = new ParticleSimulation(info, rng: new Random(2));
        var turned = new EffectFrame(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)); // local x = north
        sim.Update(0, turned);
        Assert.Equal(1, sim.Count); // the initial particle
        for (int i = 0; i < 5; i++) sim.Update(0.1, turned);
        var oldest = sim.Particles.ToArray().MaxBy(p => p.Position.Y);
        Assert.Equal(1.0f, oldest.Position.Y, 2); // 0.5 s at 2 m/s, northwards
        Assert.Equal(0f, oldest.Position.X, 3);
        for (int i = 0; i < 30; i++) sim.Update(0.1, turned);
        Assert.InRange(sim.Count, 9, 11); // a steady state of ~1 s / 0.1 s
        sim.Stop();
        for (int i = 0; i < 12; i++) sim.Update(0.1, turned);
        Assert.True(sim.IsFinished);
    }

    [Fact]
    public void Scale_and_transparency_follow_the_life()
    {
        var info = Synthetic(ParticleType.Still, birthrate: 100, lifespan: 2, max: 1, startScale: 1, finalScale: 3, startTrans: 0, finalTrans: 1);
        var sim = new ParticleSimulation(info, rng: new Random(3));
        sim.Update(0, EffectFrame.Identity);
        sim.Update(1, EffectFrame.Identity);
        var p = sim.Particles[0];
        Assert.Equal(2f, p.Scale, 3);
        Assert.Equal(0.5f, p.Transparency, 3);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(300)]
    public void A_glow_of_one_short_lived_particle_stays_lit(int fps)
    {
        // A wand's halo: one particle living 0.03 s, a birth due every 1/34 s.
        var info = Synthetic(ParticleType.Still, birthrate: 1 / 34.0, lifespan: 0.03, max: 1);
        var sim = new ParticleSimulation(info, rng: new Random(6));
        int lit = 0;
        for (int i = 0; i < fps * 3; i++)
        {
            sim.Update(1.0 / fps, EffectFrame.Identity);
            if (i >= fps && sim.Count == 1) lit++;
        }
        Assert.Equal(fps * 2, lit);
    }

    [Fact]
    public void Spinning_types_turn_a_solid_particle_about_C()
    {
        // The heal and drain ribbons: global rotation, C = 2 rad/s about up.
        var info = Synthetic(ParticleType.ParabolicGVGAGR, birthrate: 100, lifespan: 5, max: 1, c: new Vector3(0, 0, 2));
        var sim = new ParticleSimulation(info, rng: new Random(4));
        sim.Update(0, EffectFrame.Identity);
        sim.Update(MathF.PI / 4, EffectFrame.Identity); // a quarter turn
        var east = Vector3.Transform(Vector3.UnitX, sim.Particles[0].Orientation);
        Assert.Equal(0f, east.X, 3);
        Assert.Equal(1f, east.Y, 3); // east now points north
        // A type without spin keeps the orientation it was born with.
        var still = new ParticleSimulation(Synthetic(ParticleType.Still, birthrate: 100, lifespan: 5, max: 1, c: new Vector3(0, 0, 2)), rng: new Random(5));
        still.Update(0, EffectFrame.Identity);
        still.Update(1, EffectFrame.Identity);
        Assert.Equal(Quaternion.Identity, still.Particles[0].Orientation);
    }

    /// <summary>Builds emitter bytes in dat layout and parses them, so the test also covers the field order.</summary>
    internal static ParticleEmitterInfo Synthetic(ParticleType type, Vector3 a = default, double birthrate = 0.1, double lifespan = 1, int max = 10,
        float startScale = 1, float finalScale = 1, float startTrans = 0, float finalTrans = 0, Vector3 c = default)
    {
        var d = new List<byte>();
        void U(uint v) => d.AddRange(BitConverter.GetBytes(v));
        void I(int v) => d.AddRange(BitConverter.GetBytes(v));
        void F(float v) => d.AddRange(BitConverter.GetBytes(v));
        void D(double v) => d.AddRange(BitConverter.GetBytes(v));
        void V(Vector3 v) { F(v.X); F(v.Y); F(v.Z); }
        U(0x32000001); U(0); I((int)EmitterType.BirthratePerSec); I((int)type); U(0x01000001); U(0);
        D(birthrate); I(max); I(1); I(0); D(0); D(lifespan); D(0);
        V(Vector3.UnitZ); F(0); F(0);       // offset
        V(a); F(1); F(1);                   // A
        V(Vector3.Zero); F(1); F(1);        // B
        V(c); F(1); F(1);                   // C
        F(startScale); F(finalScale); F(0);
        F(startTrans); F(finalTrans); F(0);
        I(0);
        var info = ParticleEmitterInfo.Parse(d.ToArray());
        Assert.Equal(0, info.Trailing);
        return info;
    }
}

public class ScriptRunnerTests
{
    [Fact]
    public void Hooks_fire_on_time_and_call_scripts_after_their_pause()
    {
        var scripts = new Dictionary<uint, PhysicsScript>
        {
            [0x33000001] = Script(0x33000001, (0, Create(1)), (1.0, Call(0x33000002, 0.5f))),
            [0x33000002] = Script(0x33000002, (0, Create(2))),
        };
        var runner = new ScriptRunner(id => scripts.GetValueOrDefault(id));
        var fired = new List<uint>();
        void Step(double dt) => runner.Update(dt, h => fired.Add(((CreateParticleHook)h).EmitterId));

        Assert.True(runner.Play(0x33000001));
        Step(0);
        Assert.Equal([1u], fired);
        Step(1.0); // the call fires; the called script waits 0.5 s
        Step(0.4);
        Assert.Equal([1u], fired);
        Step(0.2);
        Assert.Equal([1u, 2u], fired);
        Assert.False(runner.IsPlaying);
    }

    private static PhysicsScript Script(uint id, params (double Time, byte[] Hook)[] hooks)
    {
        var d = new List<byte>();
        d.AddRange(BitConverter.GetBytes(id));
        d.AddRange(BitConverter.GetBytes((uint)hooks.Length));
        foreach (var (time, hook) in hooks) { d.AddRange(BitConverter.GetBytes(time)); d.AddRange(hook); }
        var s = PhysicsScript.Parse(d.ToArray());
        Assert.Equal(0, s.Trailing);
        return s;
    }

    private static byte[] Create(uint emitterId)
    {
        var d = new List<byte>();
        foreach (uint v in new uint[] { (uint)HookType.CreateParticle, 1, 0x32000001, 0 }) d.AddRange(BitConverter.GetBytes(v));
        foreach (float v in new float[] { 0, 0, 0, 1, 0, 0, 0 }) d.AddRange(BitConverter.GetBytes(v)); // frame: origin, quaternion w x y z
        d.AddRange(BitConverter.GetBytes(emitterId));
        return d.ToArray();
    }

    private static byte[] Call(uint scriptId, float pause)
    {
        var d = new List<byte>();
        foreach (uint v in new uint[] { (uint)HookType.CallPES, 1, scriptId }) d.AddRange(BitConverter.GetBytes(v));
        d.AddRange(BitConverter.GetBytes(pause));
        return d.ToArray();
    }
}
