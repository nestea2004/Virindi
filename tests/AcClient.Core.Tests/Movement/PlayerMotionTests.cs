using System.Numerics;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Movement;

public class PlayerMotionTests
{
    private const float Tick = 1f / 60f;

    private static Position At(int lbX, int lbY, float x, float y, float heading = 0, float z = 0) =>
        new(OutdoorCells.CellId(lbX, lbY, x, y), new Vector3(x, y, z), OutdoorCells.RotationFor(heading));

    private static MotionStep Run(PlayerMotion motion, MovementInput input, float seconds)
    {
        MotionStep last = default;
        int ticks = (int)MathF.Round(seconds / Tick);
        for (int i = 0; i < ticks; i++) last = motion.Update(input, Tick);
        return last;
    }

    [Fact]
    public void Outdoor_cell_ids_follow_the_8x8_grid()
    {
        Assert.Equal(0xA9B40001u, OutdoorCells.CellId(0xA9, 0xB4, 0, 0));
        Assert.Equal(0xA9B40002u, OutdoorCells.CellId(0xA9, 0xB4, 0, 24));
        Assert.Equal(0xA9B40009u, OutdoorCells.CellId(0xA9, 0xB4, 24, 0));
        Assert.Equal(0xA9B40040u, OutdoorCells.CellId(0xA9, 0xB4, 191.9f, 191.9f));
    }

    [Fact]
    public void Rotation_for_a_heading_reads_back_as_that_heading()
    {
        foreach (float h in new[] { 0f, 1f, MathF.PI / 2, 3f, 5f })
        {
            float back = At(1, 1, 5, 5, h).Heading;
            Assert.Equal(h, back < 0 ? back + MathF.Tau : back, 3);
        }
    }

    [Fact]
    public void Runs_north_at_the_run_rate_and_stays_on_the_ground()
    {
        var motion = new PlayerMotion((x, y) => 10f) { RunRate = 2.5f };
        motion.Reset(At(0x7F, 0x7F, 96, 20));

        Run(motion, new MovementInput(Forward: 1), 1f);

        var p = motion.Position!.Value;
        Assert.Equal(96f, p.Local.X, 2);
        Assert.Equal(20f + 4f * 2.5f, p.Local.Y, 1);   // 10 m/s
        Assert.Equal(10f, p.Local.Z);
    }

    [Fact]
    public void Walks_east_when_facing_east()
    {
        var motion = new PlayerMotion();
        motion.Reset(At(0x7F, 0x7F, 20, 96, MathF.PI / 2, z: 5));

        Run(motion, new MovementInput(Forward: 1, Walk: true), 1f);

        var p = motion.Position!.Value;
        Assert.Equal(20f + MotionSpeeds.WalkAnimSpeed, p.Local.X, 1);
        Assert.Equal(96f, p.Local.Y, 2);
        Assert.Equal(5f, p.Local.Z);                     // no height callback: z kept
    }

    [Fact]
    public void Follows_a_sloped_height_callback()
    {
        var motion = new PlayerMotion((x, y) => y * 0.5f);
        motion.Reset(At(0x10, 0x10, 50, 50));
        Run(motion, new MovementInput(Forward: 1), 0.5f);
        var g = motion.Position!.Value.Global;
        Assert.Equal(g.Y * 0.5f, g.Z, 3);
    }

    [Fact]
    public void Turning_right_increases_heading_and_curves_the_path()
    {
        var motion = new PlayerMotion();
        motion.Reset(At(0x10, 0x10, 96, 96));
        Run(motion, new MovementInput(Turn: 1), 1f);
        Assert.Equal(MotionSpeeds.TurnRate * MotionSpeeds.RunTurnFactor, motion.Heading, 1);

        Run(motion, new MovementInput(Turn: -1, Walk: true), 1f);
        Assert.Equal(MotionSpeeds.TurnRate * 0.5f, motion.Heading, 1);
    }

    [Fact]
    public void Sidesteps_right_and_backs_up_slower()
    {
        var motion = new PlayerMotion { RunRate = 2f };
        motion.Reset(At(0x10, 0x10, 96, 96));
        Run(motion, new MovementInput(Strafe: 1), 1f);
        // run rate 2 -> sidestep rate 2 * 3.12 / 1.25 * 0.5 = 2.496 -> 3.12 m/s
        Assert.Equal(96f + 3.12f, motion.Position!.Value.Local.X, 1);

        motion.Reset(At(0x10, 0x10, 96, 96));
        Run(motion, new MovementInput(Forward: -1, Walk: true), 1f);
        Assert.Equal(96f - 3.12f * 0.65f, motion.Position!.Value.Local.Y, 1);
    }

    [Fact]
    public void Cell_id_changes_across_a_24m_cell_boundary()
    {
        var motion = new PlayerMotion();
        motion.Reset(At(0xA9, 0xB4, 30, 23));
        Assert.Equal(0xA9B40009u, motion.Position!.Value.Cell);   // cx 1, cy 0

        Run(motion, new MovementInput(Forward: 1, Walk: true), 1f);

        var p = motion.Position!.Value;
        Assert.True(p.Local.Y > 24);
        Assert.Equal(0xA9B4000Au, p.Cell);                       // cx 1, cy 1
    }

    [Fact]
    public void Landblock_changes_across_a_192m_boundary()
    {
        var motion = new PlayerMotion { RunRate = 2.5f };
        motion.Reset(At(0xA9, 0xB4, 100, 190));

        Run(motion, new MovementInput(Forward: 1), 1f);

        var p = motion.Position!.Value;
        Assert.Equal(0xA9, p.LandblockX);
        Assert.Equal(0xB5, p.LandblockY);
        Assert.Equal(8f, p.Local.Y, 1);                          // 190 + 10 - 192
        Assert.Equal(0xA9B50000u | (4 * 8 + 0 + 1), p.Cell);
        Assert.Equal(0xB4 * 192f + 200f, p.Global.Y, 1);

        // And west, across x.
        motion.Reset(At(0xA9, 0xB4, 2, 50, heading: -MathF.PI / 2));
        Run(motion, new MovementInput(Forward: 1, Walk: true), 1f);
        p = motion.Position!.Value;
        Assert.Equal(0xA8, p.LandblockX);
        Assert.Equal(192f - 1.12f, p.Local.X, 1);
        Assert.Equal(0xA8B40000u | (7 * 8 + 2 + 1), p.Cell);
    }

    [Fact]
    public void Sends_move_to_state_on_key_changes_and_autonomous_position_periodically()
    {
        var motion = new PlayerMotion();
        motion.Reset(At(0x10, 0x10, 96, 96));

        var idle = motion.Update(MovementInput.None, Tick);
        Assert.False(idle.SendMoveToState);
        Assert.False(idle.SendAutonomousPosition);

        var press = motion.Update(new MovementInput(Forward: 1), Tick);
        Assert.True(press.SendMoveToState);
        Assert.Equal(MotionCommands.WalkForward, motion.State.ForwardCommand);
        Assert.Equal(HoldKey.Run, motion.State.CurrentHoldKey);

        int moveToStates = 0, autonomous = 0;
        for (int i = 0; i < 150; i++) // 2.5 s holding the key
        {
            var step = motion.Update(new MovementInput(Forward: 1), Tick);
            if (step.SendMoveToState) moveToStates++;
            if (step.SendAutonomousPosition) autonomous++;
        }
        Assert.Equal(0, moveToStates);
        Assert.Equal(2, autonomous);

        var walk = motion.Update(new MovementInput(Forward: 1, Walk: true), Tick);
        Assert.True(walk.SendMoveToState);
        Assert.Equal(HoldKey.None, motion.State.CurrentHoldKey);

        var release = motion.Update(MovementInput.None, Tick);
        Assert.True(release.SendMoveToState);
        Assert.True(release.SendAutonomousPosition);
        Assert.True(motion.State.IsIdle);

        Assert.False(Run(motion, MovementInput.None, 3f).SendAutonomousPosition);
    }

    [Fact]
    public void Far_corrections_snap_and_near_ones_blend()
    {
        var motion = new PlayerMotion();
        motion.Reset(At(0x10, 0x10, 96, 96));

        motion.ApplyServerPosition(At(0x10, 0x10, 96, 120));
        Assert.Equal(120f, motion.Position!.Value.Local.Y);

        motion.ApplyServerPosition(At(0x10, 0x10, 96, 122));
        Assert.Equal(120f, motion.Position!.Value.Local.Y);      // not yet
        motion.Update(MovementInput.None, Tick);
        float partway = motion.Position!.Value.Local.Y;
        Assert.InRange(partway, 120.01f, 121.99f);
        Run(motion, MovementInput.None, 1f);
        Assert.Equal(122f, motion.Position!.Value.Local.Y, 2);
    }

    [Fact]
    public void Suspended_motion_ignores_input_until_the_server_places_the_player()
    {
        var motion = new PlayerMotion();
        motion.Reset(At(0x10, 0x10, 96, 96));
        motion.Suspend();
        Assert.Equal(default, motion.Update(new MovementInput(Forward: 1), 1f));
        Assert.Equal(96f, motion.Position!.Value.Local.Y);

        motion.ApplyServerPosition(At(0x20, 0x20, 10, 10));
        Assert.False(motion.IsSuspended);
        Assert.Equal(0x20, motion.Position!.Value.LandblockX);
    }

    [Fact]
    public void Jumps_and_lands_back_on_the_ground()
    {
        var motion = new PlayerMotion((x, y) => 0f) { JumpSkill = 200, JumpExtent = 1f };
        motion.Reset(At(0x10, 0x10, 96, 96));

        var step = motion.Update(new MovementInput(Jump: true), Tick);
        Assert.True(step.Jumped);
        Assert.False(motion.OnGround);
        Assert.True(motion.JumpVelocity.Z > 5f);

        float peak = 0;
        bool landedAutonomous = false;
        for (int i = 0; i < 180 && !motion.OnGround; i++)
        {
            var s = motion.Update(MovementInput.None, Tick);
            peak = MathF.Max(peak, motion.Position!.Value.Local.Z);
            landedAutonomous |= s.SendAutonomousPosition && motion.OnGround;
        }
        Assert.True(motion.OnGround);
        Assert.True(landedAutonomous);
        float height = MotionSpeeds.JumpHeight(200, 1f);
        Assert.InRange(peak, height - 0.2f, height + 0.05f);
        Assert.Equal(0f, motion.Position!.Value.Local.Z);
    }

    [Fact]
    public void Indoors_keeps_the_cell_and_height()
    {
        var motion = new PlayerMotion((x, y) => 99f);
        motion.Reset(new Position(0x01D90105, new Vector3(50, 50, -6), OutdoorCells.RotationFor(0)));
        Run(motion, new MovementInput(Forward: 1, Walk: true), 1f);
        var p = motion.Position!.Value;
        Assert.Equal(0x01D90105u, p.Cell);
        Assert.Equal(-6f, p.Local.Z);
        Assert.Equal(53.12f, p.Local.Y, 1);
    }

    [Theory]
    [InlineData(200, 1f, 1f, 3.01f)]
    [InlineData(400, 1f, 1f, 5.27f)]
    [InlineData(700, 1f, 1f, 7.82f)]
    [InlineData(400, 0.5f, 1f, 2.64f)]
    [InlineData(400, 1f, 0.5f, 2.64f)]
    [InlineData(400, 0.01f, 1f, 0.35f)] // the least
    [InlineData(400, 1f, 0f, 0.35f)]
    public void Jumps_rise_with_the_skill_and_sink_with_the_load(int skill, float power, float burden, float metres)
    {
        Assert.Equal(metres, MotionSpeeds.JumpHeight(skill, power, burden), 0.01f);
        var motion = new PlayerMotion((x, y) => 0f) { JumpSkill = skill, JumpExtent = power, JumpBurden = burden };
        motion.Reset(At(0x10, 0x10, 96, 96));
        motion.Update(new MovementInput(Jump: true), 1 / 240f);
        float peak = 0;
        for (int i = 0; i < 1200 && !motion.OnGround; i++) { motion.Update(MovementInput.None, 1 / 240f); peak = MathF.Max(peak, motion.Position!.Value.Local.Z); }
        Assert.InRange(peak, metres - 0.08f, metres + 0.02f);
    }

    [Fact]
    public void Load_slows_only_past_a_full_one()
    {
        Assert.Equal(1f, MotionSpeeds.BurdenFactor(0.9));
        Assert.Equal(0.5f, MotionSpeeds.BurdenFactor(1.5), 3);
        Assert.Equal(0f, MotionSpeeds.BurdenFactor(2.4));
    }

    [Fact]
    public void Jump_is_skill_22_in_the_dats()
    {
        using var dats = new AcClient.Core.Dat.DatCollection(TestDats.Folder);
        Assert.Equal("Jump", AcClient.Core.World.Character.SkillTable.Load(dats.Portal)!.Get(22)!.Name);
    }

    [Fact]
    public void Run_rate_formula_matches_ace()
    {
        Assert.Equal(1f, MotionSpeeds.RunRate(0));
        Assert.Equal((0.5f * 11 + 4) / 4, MotionSpeeds.RunRate(200), 4);
        Assert.Equal(4.5f, MotionSpeeds.RunRate(900));
    }
}
