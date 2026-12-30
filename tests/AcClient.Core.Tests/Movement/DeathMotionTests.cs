using AcClient.Core.Dat.Animation;
using AcClient.Core.Dat.Models;
using AcClient.Core.Tests.Textures;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Movement;

public class DeathMotionTests(RetailDatFixture dats) : IClassFixture<RetailDatFixture>
{
    [Theory]
    [InlineData(0x09000002u, 0x02000003u, 0x8000003cu)]
    [InlineData(0x09000001u, 0x02000001u, 0x8000003eu)]
    public void Fall_from_combat_run_survives_a_stance_change_and_holds_the_final_pose(uint id, uint model, uint stance)
    {
        if (dats.Portal is null) return;
        var library = new AnimationLibrary(dats.Portal);
        var table = library.GetMotionTable(id)!;
        var rest = new ModelLibrary(dats.Portal).GetSetup(model)!.DefaultFrames;
        var seq = new AnimationSequencer(table, library.GetAnimation, rest);
        seq.SetMotion(MotionState.Idle with { Stance = stance, ForwardCommand = AnimationSequencer.RunForward }, true);
        seq.Advance(0.24);
        var before = seq.Pose.ToArray();
        Assert.True(seq.PlayDeath(AnimationSequencer.NonCombat));
        Assert.True(seq.OnceSeconds > 0.3);
        // Quaternion interpolation at weight zero can still round the last bit.
        for (int i = 0; i < before.Length; i++)
        {
            Assert.InRange(System.Numerics.Vector3.Distance(before[i].Origin, seq.Pose[i].Origin), 0f, 1e-5f);
            Assert.InRange(Math.Abs(System.Numerics.Quaternion.Dot(before[i].Orientation, seq.Pose[i].Orientation)), 0.9999f, 1.0001f);
        }
        seq.Advance(seq.OnceSeconds / 2);
        var middle = seq.Pose.ToArray();
        Assert.False(before.SequenceEqual(middle));
        int serial = seq.SegmentSerial;
        Assert.True(seq.PlayDeath(stance));
        Assert.Equal(serial, seq.SegmentSerial);
        seq.Advance(seq.OnceSeconds);
        Assert.True(seq.IsStill);
        Assert.False(middle.SequenceEqual(seq.Pose));
        var corpse = new AnimationSequencer(table, library.GetAnimation, rest);
        corpse.SetMotion(MotionState.Idle with { ForwardCommand = AnimationSequencer.Dead }, true);
        Assert.Equal(corpse.Pose.Count, seq.Pose.Count);
        for (int i = 0; i < corpse.Pose.Count; i++)
        {
            Assert.InRange(System.Numerics.Vector3.Distance(corpse.Pose[i].Origin, seq.Pose[i].Origin), 0f, 1e-5f);
            Assert.InRange(Math.Abs(System.Numerics.Quaternion.Dot(corpse.Pose[i].Orientation, seq.Pose[i].Orientation)), 0.9999f, 1.0001f);
        }
    }
}
