using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Sound;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Interaction;

/// <summary>
/// Door motion tables from the real portal dat: their On (open) and Off (closed) cycles are held
/// frames, joined by links that swing the door. The sequencer must swing, then hold the end pose.
/// </summary>
public class DoorAnimationTests(ITestOutputHelper output)
{
    private static readonly string PortalPath = TestDats.File("client_portal.dat");
    private const uint DoorSetup = 0x020000CE, DoorTable = 0x09000024;

    private static readonly MotionState Open = new() { ForwardCommand = Interactions.DoorOpenMotion };
    private static readonly MotionState Closed = new() { ForwardCommand = Interactions.DoorClosedMotion };

    [Fact]
    public void A_door_swings_open_holds_and_swings_shut()
    {
        if (!File.Exists(PortalPath)) return;
        using var portal = new DatDatabase(PortalPath);
        var anims = new AnimationLibrary(portal);
        var setup = new ModelLibrary(portal).GetSetup(DoorSetup)!;
        Assert.Equal(DoorTable, setup.DefaultMotionTable);
        var table = anims.GetMotionTable(DoorTable)!;
        var rest = Rest(setup);

        var door = new AnimationSequencer(table, anims.GetAnimation, rest);
        door.SetMotion(MotionState.Idle); // what a new marker does: falls back to the style default, Off
        door.Advance(0);
        Assert.Equal(Interactions.DoorClosedMotion, door.Motion);
        Assert.True(door.IsStill);
        var closed = door.Pose.ToArray();

        door.SetMotion(Open);
        door.Advance(0.5);
        Assert.False(door.IsStill);
        var swinging = door.Pose.ToArray();

        door.Advance(3);
        Assert.True(door.IsStill);
        var open = door.Pose.ToArray();
        output.WriteLine($"closed->swinging {Difference(closed, swinging):0.000}, swinging->open {Difference(swinging, open):0.000}, closed->open {Difference(closed, open):0.000}");
        Assert.True(Difference(closed, open) > 0.1f, "open and closed poses should differ");
        Assert.True(Difference(closed, swinging) > 0.01f && Difference(swinging, open) > 0.01f, "half-way should be between");

        door.Advance(120); // stays open: no creeping, no looping
        Assert.True(Difference(open, door.Pose.ToArray()) < 1e-4f);

        door.SetMotion(Closed);
        door.Advance(0.05);
        Assert.True(Difference(open, door.Pose.ToArray()) < Difference(closed, open), "closing starts from the open pose");
        door.Advance(3);
        Assert.True(door.IsStill);
        Assert.True(Difference(closed, door.Pose.ToArray()) < 1e-3f);

        // A door that is already open when it appears shows open at once.
        var appearing = new AnimationSequencer(table, anims.GetAnimation, rest);
        appearing.SetMotion(MotionState.Idle);
        appearing.SetMotion(Open, immediate: true);
        Assert.True(appearing.IsStill);
        Assert.True(Difference(open, appearing.Pose.ToArray()) < 1e-3f);
    }

    [Fact]
    public void Every_door_table_holds_distinct_open_and_closed_poses()
    {
        if (!File.Exists(PortalPath)) return;
        using var portal = new DatDatabase(PortalPath);
        var anims = new AnimationLibrary(portal);
        uint on = MotionTable.Key(MotionCommands.NonCombat, Interactions.DoorOpenMotion);
        uint off = MotionTable.Key(MotionCommands.NonCombat, Interactions.DoorClosedMotion);

        int tables = 0, distinct = 0, held = 0;
        foreach (var e in portal.Entries().Where(e => e.Id >> 24 == 0x09))
        {
            if (anims.GetMotionTable(e.Id) is not { } table || !table.Cycles.ContainsKey(on) || !table.Cycles.ContainsKey(off)) continue;
            var anim = anims.GetAnimation(table.Cycles[off].Anims[0].AnimId);
            if (anim is null) continue;
            tables++;
            var rest = Enumerable.Repeat(PartFrame.Identity, anim.PartCount).ToArray();

            var a = new AnimationSequencer(table, anims.GetAnimation, rest);
            a.SetMotion(Closed, immediate: true);
            var b = new AnimationSequencer(table, anims.GetAnimation, rest);
            b.SetMotion(Open, immediate: true);
            if (Difference(a.Pose.ToArray(), b.Pose.ToArray()) > 0.05f) distinct++;
            else output.WriteLine($"same pose: 0x{e.Id:X8} on {string.Join(" ", table.Cycles[on].Anims.Select(s => $"{s.AnimId:X8}[{s.LowFrame}..{s.HighFrame}]@{s.Framerate}"))} off {string.Join(" ", table.Cycles[off].Anims.Select(s => $"{s.AnimId:X8}[{s.LowFrame}..{s.HighFrame}]@{s.Framerate}"))} links {table.Links.Count}");
            if (a.IsStill) held++;
        }
        output.WriteLine($"{tables} door tables: {distinct} with distinct open/closed poses, {held} closed poses held still");
        Assert.True(tables > 20);
        // The rest are On/Off objects whose states differ only by effects (braziers, fountains: the
        // same looping or held animation in both), not by pose.
        Assert.True(distinct >= tables * 8 / 10);
        Assert.True(held >= tables * 9 / 10);
    }

    [Fact]
    public void Doors_sound_when_they_open_and_when_they_shut()
    {
        if (!File.Exists(PortalPath)) return;
        using var portal = new DatDatabase(PortalPath);
        var anims = new AnimationLibrary(portal);
        var sounds = new SoundLibrary(portal);
        uint on = MotionTable.Key(MotionCommands.NonCombat, Interactions.DoorOpenMotion);
        uint off = MotionTable.Key(MotionCommands.NonCombat, Interactions.DoorClosedMotion);

        int creak = 0;
        foreach (var e in portal.Entries().Where(e => e.Id >> 24 == 0x09))
        {
            // Those that stand on a held frame both ways: doors, chests and gates.
            if (anims.GetMotionTable(e.Id) is not { } table || !table.Cycles.TryGetValue(on, out var open) || !table.Cycles.TryGetValue(off, out var shut)) continue;
            if (open.Anims.Concat(shut.Anims).Any(a => a.Framerate != 0) || anims.GetAnimation(shut.Anims[0].AnimId) is not { } anim) continue;
            if (table.GetLink(MotionCommands.NonCombat, Interactions.DoorClosedMotion, Interactions.DoorOpenMotion) is not { } swing) continue;
            if (!swing.Anims.Any(a => a.Framerate > 0 && a.LowFrame == 0 && sounds.GetHooks(a.AnimId).Any(h => h is { Frame: 0, Direction: HookDirection.Forward }))) continue;

            var back = table.GetLink(MotionCommands.NonCombat, Interactions.DoorOpenMotion, Interactions.DoorClosedMotion);
            var door = new AnimationSequencer(table, anims.GetAnimation, Enumerable.Repeat(PartFrame.Identity, anim.PartCount).ToArray());
            var tracker = new SoundHookTracker(sounds.GetHooks);
            List<SoundHook> Heard(MotionState state, bool immediate = false)
            {
                var heard = new List<SoundHook>();
                door.SetMotion(state, immediate);
                for (int i = 0; i < 60 * 8; i++)
                {
                    door.Advance(1 / 60.0);
                    heard.AddRange(tracker.Update(AnimationPlace.Of(door)));
                }
                Assert.True(door.IsStill, $"0x{e.Id:X8}");
                return heard;
            }
            Assert.Empty(Heard(Closed, immediate: true)); // shut when it comes into view
            for (int twice = 0; twice < 2; twice++)
            {
                var opening = Heard(Open).Where(h => h.Frame == 0).ToList();
                Assert.NotEmpty(opening);
                Assert.Distinct(opening); // each of its sounds once
                // Shut by the same swing played backwards: not again as it comes to rest on frame 0.
                var closing = Heard(Closed);
                if (back?.Anims.All(a => a.Framerate < 0) == true) Assert.DoesNotContain(closing, h => h is { Frame: 0, Direction: HookDirection.Forward });
            }
            creak++;
        }
        output.WriteLine($"{creak} doors and chests sound as they open");
        Assert.True(creak > 15);

        uint common = new ModelLibrary(portal).GetSetup(DoorSetup)!.DefaultSoundTable;
        Assert.NotNull(sounds.Resolve(common, SoundType.Open, new Random(1)));
        Assert.NotNull(sounds.Resolve(common, SoundType.Close, new Random(1)));
    }

    private static PartFrame[] Rest(Setup setup) =>
        Enumerable.Range(0, setup.Parts.Count).Select(i => i < setup.DefaultFrames.Count ? setup.DefaultFrames[i] : PartFrame.Identity).ToArray();

    /// <summary>The largest move of any part between two poses: origin distance plus rotation angle.</summary>
    private static float Difference(PartFrame[] a, PartFrame[] b)
    {
        float most = 0;
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            float dot = Math.Min(1f, Math.Abs(Quaternion.Dot(Quaternion.Normalize(a[i].Orientation), Quaternion.Normalize(b[i].Orientation))));
            most = Math.Max(most, Vector3.Distance(a[i].Origin, b[i].Origin) + 2 * MathF.Acos(dot));
        }
        return most;
    }
}
