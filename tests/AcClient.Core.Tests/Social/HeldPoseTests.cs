using AcClient.Core.Dat;
using AcClient.Core.Dat.Animation;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Movement;
using AcClient.Core.World.Social;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Social;

/// <summary>Every standard emote goes out in a form ACE accepts, and the human motion table can play it.</summary>
public class HeldPoseTests(ITestOutputHelper output)
{
    // The standard emotes ACE's SoulEmote list takes as one-off actions, and as poses.
    private static readonly uint[] OneOff =
    [
        0x1300004C, 0x13000079, 0x1300007A, 0x1300007B, 0x1300007C, 0x1300007E, 0x1300007F, 0x13000080, 0x13000081, 0x13000082,
        0x13000083, 0x13000085, 0x13000086, 0x13000087, 0x13000089, 0x1300008B, 0x1300008C, 0x1300008E, 0x1300008F, 0x13000090,
        0x13000091, 0x13000094, 0x13000095, 0x13000097, 0x1200009B, 0x130000CB, 0x130000CC, 0x13000119, 0x13000135,
        0x1300014A, 0x1300014B, 0x1300014C, 0x1300014D, 0x1300014E, 0x1300014F, 0x13000150, 0x13000151, 0x13000152,
    ];
    private static readonly uint[] Poses =
    [
        0x430000EB, 0x430000EC, 0x430000F0, 0x430000F2, 0x430000F3, 0x430000F5, 0x430000F7, 0x430000F8, 0x430000FA, 0x430000FB, 0x430000FC, 0x430000FD,
        0x430000EA, 0x430000ED, 0x430000EE, 0x430000F1, 0x430000F4, 0x430000F6, 0x420000F9, 0x43000118, 0x4300011A, 0x4300011B, 0x4300011C, 0x4300013D,
        0x4300013E, 0x4300013F, 0x43000140, 0x43000141, 0x43000142, 0x43000143, 0x43000144, 0x43000145, 0x43000146, 0x43000147, 0x43000148, 0x43000149,
    ];

    [Fact]
    public void The_server_accepts_every_emote()
    {
        foreach (var (name, motion) in GameCommands.Gestures)
            Assert.True(GameCommands.HeldPoses.TryGetValue(motion, out uint pose) ? Poses.Contains(pose) : OneOff.Contains(motion), name);
        Assert.All(Poses, p => Assert.Equal(p, MotionCommands.FromWire((ushort)p)));
        Assert.All(OneOff, p => Assert.Equal(p, MotionCommands.FromWire((ushort)p)));
    }

    [Theory]
    [InlineData("*bow*", 0x1300007Du)]
    [InlineData("*Sit Down*", 0x4300013Du)]
    [InlineData("*play dead*", 0x43000145u)]
    [InlineData("*point left*", 0x1300014Cu)]
    [InlineData("*pointing left*", 0x43000140u)]
    [InlineData("*hmmm*", 0x430000F4u)]
    [InlineData("*lol*", 0x13000089u)]
    [InlineData("*doh!*", 0x1300008Cu)]
    [InlineData("*away from keyboard*", 0x4300011Bu)]
    public void The_original_clients_names_work(string typed, uint motion) => Assert.Equal(motion, GameCommands.Gesture(typed));

    [Fact]
    public void Everything_the_help_lists_is_an_emote()
    {
        foreach (var name in GameCommands.GestureList.Split(", ")) Assert.True(GameCommands.Gesture($"*{name}*") is not null, name);
    }

    [Fact]
    public void The_human_motion_table_plays_every_emote()
    {
        string path = TestDats.File("client_portal.dat");
        if (!File.Exists(path)) return;
        using var portal = new DatDatabase(path);
        var anims = new AnimationLibrary(portal);
        var table = anims.GetMotionTable(0x09000001)!;
        uint peace = MotionCommands.NonCombat;
        foreach (var (name, motion) in GameCommands.Gestures)
        {
            bool held = GameCommands.HeldPoses.TryGetValue(motion, out uint pose);
            if (held) Assert.True(table.GetCycle(peace, pose) is not null, $"{name}: no pose");
            else Assert.True(table.GetLink(peace, MotionCommands.Ready, motion) is not null, $"{name}: no action");
            output.WriteLine($"{name}: held {held}, into {held && table.GetLink(peace, MotionCommands.Ready, pose) is not null}, out {held && table.GetLink(peace, pose, MotionCommands.Ready) is not null}");
        }
    }

    [Fact]
    public void Every_emote_visibly_moves_your_own_character()
    {
        string path = TestDats.File("client_portal.dat");
        if (!File.Exists(path)) return;
        using var portal = new DatDatabase(path);
        var anims = new AnimationLibrary(portal);
        var table = anims.GetMotionTable(0x09000001)!;
        var rest = AcClient.Core.Dat.Models.Setup.Parse(portal.Read(0x02000001)!).DefaultFrames;
        var still = new List<string>();
        foreach (var emote in GameCommands.Gestures.GroupBy(g => g.Value))
        {
            AnimationSequencer Standing()
            {
                var s = new AnimationSequencer(table, anims.GetAnimation, rest);
                s.SetMotion(MotionState.Idle, immediate: true);
                return s;
            }
            var (standing, acting) = (Standing(), Standing());
            // The way the game shows it: a pose through the player's own state, the rest as the server sends them back.
            if (GameCommands.HeldPoses.TryGetValue(emote.Key, out uint pose))
                acting.SetMotion(MotionSpeeds.AnimationState(new RawMotionState { Stance = MotionCommands.NonCombat, ForwardCommand = pose, CurrentHoldKey = HoldKey.Run }, 1));
            else Assert.True(acting.PlayOnce(MotionCommands.NonCombat, emote.Key), emote.First().Key);
            float most = 0;
            for (int i = 0; i < 90; i++)
            {
                standing.Advance(1 / 30.0);
                acting.Advance(1 / 30.0);
                for (int p = 0; p < acting.Pose.Count; p++) most = MathF.Max(most, (acting.Pose[p].Origin - standing.Pose[p].Origin).Length()
                    + 2 * MathF.Acos(MathF.Min(1, MathF.Abs(System.Numerics.Quaternion.Dot(acting.Pose[p].Orientation, standing.Pose[p].Orientation))))); // a shaken head only turns
            }
            output.WriteLine($"{emote.First().Key}: {most:0.00}");
            if (most < 0.1f) still.Add(emote.First().Key);
        }
        Assert.Empty(still);
    }

    [Theory]
    [InlineData(GameCommands.Crouch)]
    [InlineData(GameCommands.Sit)]
    [InlineData(GameCommands.LieDown)]
    public void Resting_poses_reach_the_server_and_play(uint pose)
    {
        Assert.Equal(pose, GameCommands.HeldPoses[pose]);
        Assert.Equal(pose, MotionCommands.FromWire((ushort)pose)); // others resting
        var motion = new PlayerMotion();
        motion.Reset(new Position(0xA9B40011, new System.Numerics.Vector3(20, 20, 0), System.Numerics.Quaternion.Identity));
        motion.Update(MovementInput.None, 0.1f);
        motion.HeldPose = pose;
        Assert.True(motion.Update(MovementInput.None, 0.1f).SendMoveToState);
        Assert.Equal(pose, motion.State.ForwardCommand);
        Assert.Equal(pose, MotionSpeeds.AnimationState(motion.State, 1).ForwardCommand);
        motion.HeldPose = 0; // up again
        Assert.True(motion.Update(MovementInput.None, 0.1f).SendMoveToState);
        Assert.Equal(0u, motion.State.ForwardCommand);

        string path = TestDats.File("client_portal.dat");
        if (!File.Exists(path)) return;
        using var portal = new DatDatabase(path);
        Assert.NotNull(new AnimationLibrary(portal).GetMotionTable(0x09000001)!.GetCycle(MotionCommands.NonCombat, pose));
    }

    [Fact]
    public void A_pose_is_reported_once_and_held_until_you_move()
    {
        var motion = new PlayerMotion();
        motion.Reset(new Position(0xA9B40011, new System.Numerics.Vector3(20, 20, 0), System.Numerics.Quaternion.Identity));
        motion.Update(MovementInput.None, 0.1f);
        motion.HeldPose = 0x430000F7;
        Assert.True(motion.Update(MovementInput.None, 0.1f).SendMoveToState);
        Assert.Equal(0x430000F7u, motion.State.ForwardCommand);
        Assert.Equal(0x430000F7u, MotionSpeeds.AnimationState(motion.State, 1).ForwardCommand);
        Assert.False(motion.Update(new MovementInput(0, 0, 0, true, false), 0.1f).SendMoveToState); // Shift alone
        var still = motion.Update(MovementInput.None, 5f);
        Assert.False(still.SendMoveToState || still.SendAutonomousPosition || still.Moved);

        Assert.True(motion.Update(new MovementInput(1, 0, 0, false, false), 0.1f).SendMoveToState);
        Assert.Equal(MotionCommands.WalkForward, motion.State.ForwardCommand);
        motion.Update(MovementInput.None, 0.1f);
        Assert.Equal(0u, motion.State.ForwardCommand);
    }

    [Fact]
    public void A_combat_stance_ends_a_pose()
    {
        var motion = new PlayerMotion();
        motion.Reset(new Position(0xA9B40011, new System.Numerics.Vector3(20, 20, 0), System.Numerics.Quaternion.Identity));
        motion.HeldPose = 0x430000F7;
        motion.Update(MovementInput.None, 0.1f);
        motion.Stance = 0x8000003E;
        Assert.True(motion.Update(MovementInput.None, 0.1f).SendMoveToState);
        Assert.True(motion.State.IsIdle);
    }
}
