using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Effects;
using AcClient.Core.Dat.Models;
using AcClient.Core.Tests.Textures;
using AcClient.Core.World;
using Xunit;

namespace AcClient.Core.Tests.Movement;

public class CastGestureTests(RetailDatFixture dats) : IClassFixture<RetailDatFixture>
{
    [Theory]
    [InlineData(0x1000006Fu)] // an action-class gesture
    [InlineData(0x4000002Bu)] // a gesture substate
    public void A_magic_gesture_plays_once_then_returns_to_ready(uint gesture)
    {
        if (dats.Portal is null) return;
        var setup = new ModelLibrary(dats.Portal).GetSetup(0x02000001)!;
        var lib = new AnimationLibrary(dats.Portal);
        var seq = new AnimationSequencer(lib.GetMotionTable(0x09000001), lib.GetAnimation, setup.DefaultFrames);
        const uint Magic = 0x80000049;
        seq.SetMotion(MotionState.Idle with { Stance = Magic }, immediate: true);
        Assert.Equal(AnimationSequencer.Ready, seq.Motion);

        Assert.True(seq.PlayOnce(Magic, gesture));
        uint gestureAnim = seq.CurrentAnimation;
        for (int i = 0; i < 300; i++) seq.Advance(1 / 30.0); // ten seconds: long past any gesture
        Assert.Equal(AnimationSequencer.Ready, seq.Motion);
        Assert.NotEqual(gestureAnim, seq.CurrentAnimation);
    }

    [Fact]
    public void A_recall_gesture_fades_every_part_out()
    {
        if (dats.Portal is null) return;
        var setup = new ModelLibrary(dats.Portal).GetSetup(0x02000001)!;
        var lib = new AnimationLibrary(dats.Portal);
        var effects = new EffectLibrary(dats.Portal);
        var seq = new AnimationSequencer(lib.GetMotionTable(0x09000001), lib.GetAnimation, setup.DefaultFrames);
        var tracker = new EffectHookTracker(effects.GetAnimationHooks);
        seq.SetMotion(MotionState.Idle, immediate: true);
        Assert.True(seq.PlayOnce(seq.Style, 0x1000011E));
        var fades = new List<FadeHook>();
        for (int i = 0; i < 80; i++)
        {
            fades.AddRange(tracker.Update(seq.SegmentSerial, seq.CurrentAnimation, seq.CurrentFrame, seq.PlayingForward, seq.SegmentStartFrame, seq.SegmentEndFrame).OfType<FadeHook>());
            seq.Advance(1 / 10.0);
        }
        Assert.All(fades, f => Assert.Equal((HookType.TransparentPart, 0f, 1f), (f.Type, f.Start, f.End)));
        Assert.Equal(setup.Parts.Count, fades.Select(f => f.Part).Distinct().Count(p => p < setup.Parts.Count));
    }

    [Fact]
    public void A_magic_gesture_fires_its_particle_hooks()
    {
        if (dats.Portal is null) return;
        var setup = new ModelLibrary(dats.Portal).GetSetup(0x02000001)!;
        var lib = new AnimationLibrary(dats.Portal);
        var effects = new EffectLibrary(dats.Portal);
        var seq = new AnimationSequencer(lib.GetMotionTable(0x09000001), lib.GetAnimation, setup.DefaultFrames);
        var tracker = new EffectHookTracker(effects.GetAnimationHooks);
        seq.SetMotion(MotionState.Idle with { Stance = 0x80000049 }, immediate: true);
        IReadOnlyList<EffectHook> Step() => tracker.Update(seq.SegmentSerial, seq.CurrentAnimation, seq.CurrentFrame, seq.PlayingForward, seq.SegmentStartFrame, seq.SegmentEndFrame);
        Step();

        Assert.True(seq.PlayOnce(0x80000049, 0x1000006F));
        var created = new List<CreateParticleHook>();
        bool stopped = false;
        for (int i = 0; i < 30; i++)
        {
            seq.Advance(1 / 10.0); // a coarse step, as for a distant object: no frame's hooks may be skipped
            foreach (var h in Step())
            {
                if (h is CreateParticleHook c) created.Add(c);
                if (h.Type == HookType.StopParticle) stopped = true;
            }
        }
        Assert.Contains(created, c => c.PartIndex is 12 or 15); // the sparks on the hands
        Assert.All(created, c => Assert.NotNull(effects.GetEmitter(c.EmitterInfoId)));
        Assert.True(stopped); // played back out to Ready, the hand sparks are stopped
    }
}
