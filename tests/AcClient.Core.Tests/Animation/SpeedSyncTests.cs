using System.Numerics;
using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.Messages;
using AcClient.Core.Tests.Textures;
using AcClient.Core.World;
using AcClient.Core.World.Movement;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Animation;

/// <summary>
/// The walk/run/sidestep/turn cycles must carry the body exactly as fast as the character moves,
/// or the feet slide. Checked on the real human motion table (0x09000001).
/// </summary>
public class SpeedSyncTests(RetailDatFixture dats, ITestOutputHelper output) : IClassFixture<RetailDatFixture>
{
    private const uint HumanTable = 0x09000001;

    private (MotionTable Table, AnimationLibrary Lib)? Human()
    {
        if (dats.Portal is null) return null;
        var lib = new AnimationLibrary(dats.Portal);
        return (lib.GetMotionTable(HumanTable)!, lib);
    }

    private AnimationSequencer Sequencer(MotionTable table, AnimationLibrary lib) =>
        new(table, lib.GetAnimation, Enumerable.Repeat(new PartFrame(Vector3.Zero, Quaternion.Identity), 17).ToList());

    [Fact]
    public void Human_cycle_root_speeds_match_the_constants()
    {
        if (Human() is not var (table, lib)) return;
        MotionData Cycle(uint m) => table.GetCycle(AnimationSequencer.NonCombat, m)!;

        var run = AnimationSequencer.RootMotion(Cycle(AnimationSequencer.RunForward), lib.GetAnimation);
        var walk = AnimationSequencer.RootMotion(Cycle(AnimationSequencer.WalkForward), lib.GetAnimation);
        var side = AnimationSequencer.RootMotion(Cycle(AnimationSequencer.SideStepRight), lib.GetAnimation);
        var turn = AnimationSequencer.RootMotion(Cycle(AnimationSequencer.TurnRight), lib.GetAnimation);
        output.WriteLine($"run {run.Velocity}, walk {walk.Velocity}, sidestep {side.Velocity}, turn omega {turn.Omega}");

        Assert.Equal(MotionSpeeds.RunCycleSpeed, run.Velocity.Y, 2);
        Assert.Equal(MotionSpeeds.RunAnimSpeed, run.Velocity.Y, 2); // the physics' run speed: run rate = anim speed
        Assert.Equal(MotionSpeeds.WalkCycleSpeed, walk.Velocity.Y, 2);
        Assert.Equal(MotionSpeeds.SidestepCycleSpeed, side.Velocity.X, 2); // reversed playback still steps right
        Assert.Equal(MotionSpeeds.TurnCycleRate, -turn.Omega.Z, 3);        // clockwise
        Assert.True(Math.Abs(run.Velocity.X) < 1e-3 && Math.Abs(walk.Velocity.X) < 1e-3 && Math.Abs(side.Velocity.Y) < 1e-3);
    }

    public static TheoryData<int, int, int, bool, float> Keys => new()
    {
        // forward, strafe, turn, running, run rate
        { 1, 0, 0, true, 1f },
        { 1, 0, 0, true, MotionSpeeds.DefaultRunRate },
        { 1, 0, 0, true, MotionSpeeds.RunRate(800) },
        { 1, 0, 0, false, 2.6f },
        { -1, 0, 0, true, 2.6f },
        { -1, 0, 0, false, 2.6f },
        { 0, 1, 0, true, 2.6f },
        { 0, -1, 0, true, 2.6f },
        { 0, 1, 0, false, 2.6f },
        { 0, -1, 0, false, 2.6f },
        { 0, 0, 1, true, 2.6f },
        { 0, 0, -1, false, 2.6f },
        { 1, 1, 1, true, 2.6f },
    };

    /// <summary>Own character: the animated state for the keys moves exactly like the prediction.</summary>
    [Theory, MemberData(nameof(Keys))]
    public void Own_character_cycle_keeps_pace_with_the_prediction(int forward, int strafe, int turn, bool running, float runRate)
    {
        if (Human() is not var (table, lib)) return;
        var raw = new RawMotionState
        {
            CurrentHoldKey = running ? HoldKey.Run : HoldKey.None,
            ForwardCommand = forward switch { > 0 => MotionCommands.WalkForward, < 0 => MotionCommands.WalkBackwards, _ => 0 },
            SideStepCommand = strafe switch { > 0 => MotionCommands.SideStepRight, < 0 => MotionCommands.SideStepLeft, _ => 0 },
            TurnCommand = turn switch { > 0 => MotionCommands.TurnRight, < 0 => MotionCommands.TurnLeft, _ => 0 },
        };
        var state = MotionSpeeds.AnimationState(raw, runRate);
        var seq = Sequencer(table, lib);
        seq.SetMotion(state);
        var (velocity, omega) = seq.StateMotion(state);
        output.WriteLine($"{state} -> plays 0x{seq.Motion:X8} @ {seq.Speed}: v {velocity}, w {omega}");

        Assert.Equal(MotionSpeeds.Forward(forward, running, runRate), velocity.Y, 2);
        Assert.Equal(MotionSpeeds.Sidestep(strafe, running, runRate), velocity.X, 2);
        Assert.Equal(MotionSpeeds.Turn(turn, running), -omega.Z, 2);

        // The cycle actually playing is the one the speed was chosen for, at that speed.
        if (forward > 0 && running) Assert.Equal((AnimationSequencer.RunForward, runRate), (seq.Motion, seq.Speed));
        if (forward != 0) Assert.Equal(state.ForwardSpeed, seq.Speed);
    }

    /// <summary>
    /// The server's broadcast for a running player (RunForward at the run rate) plays the run
    /// cycle at that rate, and its root motion is AC's ground speed for it.
    /// </summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(2.65f)]
    [InlineData(4.5f)]
    public void Remote_running_animates_and_moves_at_the_run_rate(float runRate)
    {
        if (Human() is not var (table, lib)) return;
        var state = MotionState.Idle with { ForwardCommand = AnimationSequencer.RunForward, ForwardSpeed = runRate };
        var seq = Sequencer(table, lib);
        seq.SetMotion(state);
        Assert.Equal(AnimationSequencer.RunForward, seq.Motion);
        Assert.Equal(runRate, seq.Speed);
        Assert.Equal(MotionSpeeds.RunAnimSpeed * runRate, seq.StateMotion(state).Velocity.Y, 2);
    }

    /// <summary>A server's backwards walk (WalkBackwards, which the human table lacks) moves back at the mirrored walk's pace.</summary>
    [Fact]
    public void Remote_backwards_uses_the_mirrored_walk()
    {
        if (Human() is not var (table, lib)) return;
        var state = MotionState.Idle with { ForwardCommand = AnimationSequencer.WalkBackwards, ForwardSpeed = 1f };
        var seq = Sequencer(table, lib);
        seq.SetMotion(state);
        Assert.Equal((AnimationSequencer.WalkForward, -0.65f), (seq.Motion, seq.Speed));
        Assert.Equal(-0.65f * MotionSpeeds.WalkCycleSpeed, seq.StateMotion(state).Velocity.Y, 2);
    }

    /// <summary>The sequencer advances frames at framerate × speed: a run-rate-2 run cycle loops twice as often.</summary>
    [Fact]
    public void Cycle_playback_scales_with_speed()
    {
        if (Human() is not var (table, lib)) return;
        var cycle = table.GetCycle(AnimationSequencer.NonCombat, AnimationSequencer.RunForward)!;
        var anim = lib.GetAnimation(cycle.Anims[0].AnimId)!;
        double period = anim.FrameCount / cycle.Anims[0].Framerate; // 0.8 s at speed 1

        var a = Sequencer(table, lib);
        var b = Sequencer(table, lib);
        a.Play(AnimationSequencer.NonCombat, AnimationSequencer.RunForward, 1f, true);
        b.Play(AnimationSequencer.NonCombat, AnimationSequencer.RunForward, 2f, true);
        a.Advance(period * 0.25);
        b.Advance(period * 0.125);
        for (int i = 0; i < a.Pose.Count; i++)
            Assert.True(Vector3.Distance(a.Pose[i].Origin, b.Pose[i].Origin) < 1e-3, $"part {i}");
    }
}
