using System.Numerics;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;

namespace AcClient.Core.Tests.Movement;

/// <summary>Byte layouts of the movement messages, checked against the order ACE reads and writes them.</summary>
public class MovementMessageTests
{
    private static readonly Position Spot = new(0xA9B40017, new Vector3(84.5f, 36.25f, 94f), new Quaternion(0, 0, 0.7071f, 0.7071f));
    private static readonly MotionSequences Seq = new(Instance: 3, ServerControl: 5, Teleport: 7, ForcePosition: 9);

    private static void AssertPosition(ref PacketReader r, Position p)
    {
        Assert.Equal(p.Cell, r.ReadUInt32());
        Assert.Equal(p.Local.X, r.ReadSingle());
        Assert.Equal(p.Local.Y, r.ReadSingle());
        Assert.Equal(p.Local.Z, r.ReadSingle());
        Assert.Equal(p.Rotation.W, r.ReadSingle());
        Assert.Equal(p.Rotation.X, r.ReadSingle());
        Assert.Equal(p.Rotation.Y, r.ReadSingle());
        Assert.Equal(p.Rotation.Z, r.ReadSingle());
    }

    private static void AssertSequences(ref PacketReader r)
    {
        Assert.Equal(3, r.ReadUInt16());
        Assert.Equal(5, r.ReadUInt16());
        Assert.Equal(7, r.ReadUInt16());
        Assert.Equal(9, r.ReadUInt16());
    }

    [Fact]
    public void MoveToState_running_forward_matches_ace_layout()
    {
        var raw = new RawMotionState { CurrentHoldKey = HoldKey.Run, ForwardCommand = MotionCommands.WalkForward };
        var m = MovementMessages.MoveToState(42, raw, Spot, Seq, contact: true);

        Assert.Equal(Opcode.GameAction, m.Opcode);
        Assert.Equal(MessageQueue.Weenie, m.Queue);
        var r = m.Reader();
        Assert.Equal(42u, r.ReadUInt32());
        Assert.Equal(0xF61Cu, r.ReadUInt32());
        Assert.Equal(0x1u | 0x4 | 0x8, r.ReadUInt32());       // CurrentHoldKey, ForwardCommand, ForwardHoldKey; no commands
        Assert.Equal((uint)HoldKey.Run, r.ReadUInt32());
        Assert.Equal(0x45000005u, r.ReadUInt32());
        Assert.Equal((uint)HoldKey.Run, r.ReadUInt32());
        AssertPosition(ref r, Spot);
        AssertSequences(ref r);
        Assert.Equal(1, r.ReadByte());                         // contact
        Assert.Equal(3, r.Remaining);                          // padded to a dword
        Assert.Equal(0, m.Payload.Length % 4);
    }

    [Fact]
    public void MoveToState_walking_turn_and_stance_set_their_flags()
    {
        var raw = new RawMotionState
        {
            CurrentHoldKey = HoldKey.None,
            Stance = 0x8000003C,                                // HandCombat
            TurnCommand = MotionCommands.TurnLeft,
            SideStepCommand = MotionCommands.SideStepRight,
        };
        var r = MovementMessages.MoveToState(1, raw, Spot, Seq, contact: false).Reader();
        r.Skip(8);
        Assert.Equal(0x1u | 0x2 | 0x20 | 0x40 | 0x100 | 0x200, r.ReadUInt32());
        Assert.Equal((uint)HoldKey.None, r.ReadUInt32());
        Assert.Equal(0x8000003Cu, r.ReadUInt32());
        Assert.Equal(MotionCommands.SideStepRight, r.ReadUInt32());
        Assert.Equal((uint)HoldKey.None, r.ReadUInt32());
        Assert.Equal(MotionCommands.TurnLeft, r.ReadUInt32());
        Assert.Equal((uint)HoldKey.None, r.ReadUInt32());
        AssertPosition(ref r, Spot);
        AssertSequences(ref r);
        Assert.Equal(0, r.ReadByte());
    }

    [Fact]
    public void Idle_MoveToState_sends_only_the_hold_key()
    {
        var r = MovementMessages.MoveToState(1, new RawMotionState { CurrentHoldKey = HoldKey.Run }, Spot, Seq, true).Reader();
        r.Skip(8);
        Assert.Equal(0x1u, r.ReadUInt32());
        Assert.Equal((uint)HoldKey.Run, r.ReadUInt32());
        Assert.Equal(Spot.Cell, r.ReadUInt32());
    }

    [Fact]
    public void AutonomousPosition_matches_ace_layout()
    {
        var m = MovementMessages.AutonomousPosition(7, Spot, Seq, contact: true);
        var r = m.Reader();
        Assert.Equal(7u, r.ReadUInt32());
        Assert.Equal(0xF753u, r.ReadUInt32());
        AssertPosition(ref r, Spot);
        AssertSequences(ref r);
        Assert.Equal(1, r.ReadByte());
        Assert.Equal(3, r.Remaining);
        Assert.Equal(8 + 32 + 8 + 4, m.Payload.Length);
    }

    [Fact]
    public void Jump_carries_extent_velocity_and_sequences()
    {
        var r = MovementMessages.Jump(9, 0.5f, new Vector3(1, 2, 3), Seq).Reader();
        Assert.Equal(9u, r.ReadUInt32());
        Assert.Equal(0xF61Bu, r.ReadUInt32());
        Assert.Equal(0.5f, r.ReadSingle());
        Assert.Equal(1f, r.ReadSingle());
        Assert.Equal(2f, r.ReadSingle());
        Assert.Equal(3f, r.ReadSingle());
        AssertSequences(ref r);
        Assert.Equal(0u, r.ReadUInt32()); // object guid ACE reads but ignores
        Assert.Equal(0u, r.ReadUInt32()); // spell id
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void QueryHealth_carries_the_target()
    {
        var r = ClientMessages.QueryHealth(4, 0x80001234).Reader();
        Assert.Equal(4u, r.ReadUInt32());
        Assert.Equal(0x01BFu, r.ReadUInt32());
        Assert.Equal(0x80001234u, r.ReadUInt32());
    }

    [Theory]
    [InlineData(0x0003, 0x41000003u)] // Ready
    [InlineData(0x0005, 0x45000005u)] // WalkForward
    [InlineData(0x0006, 0x45000006u)] // WalkBackwards
    [InlineData(0x0007, 0x44000007u)] // RunForward
    [InlineData(0x000D, 0x6500000Du)] // TurnRight
    [InlineData(0x0010, 0x65000010u)] // SideStepLeft
    [InlineData(0x0011, 0x40000011u)] // Dead
    [InlineData(0x0013, 0x41000013u)] // Sitting
    [InlineData(0x003B, 0x2500003Bu)] // Jump
    [InlineData(0x0057, 0x10000057u)] // an attack
    [InlineData(0x0087, 0x13000087u)] // an emote
    public void Wire_commands_get_their_class_back(ushort wire, uint full) =>
        Assert.Equal(full, MotionCommands.FromWire(wire));

    /// <summary>Writes an UpdateMotion the way ACE does: header, padding, movement data.</summary>
    private static GameMessage UpdateMotion(uint guid, ushort movementSeq, Action<PacketWriter> movement, bool autonomous = false)
    {
        var w = new PacketWriter();
        w.Write(guid).Write((ushort)2).Write(movementSeq).Write((ushort)6).Write((byte)(autonomous ? 1 : 0));
        w.Align();
        movement(w);
        return new GameMessage(Opcode.UpdateMotion, w.ToArray());
    }

    [Fact]
    public void UpdateMotion_reads_an_interpreted_state()
    {
        var m = UpdateMotion(0x50000001, 11, w =>
        {
            w.Write((byte)0).Write((byte)0).Write((ushort)0x003D);      // general, no flags, NonCombat
            w.Write(0x2u | 0x4 | 0x20 | (1u << 7));                     // forward cmd + speed, turn cmd; one action
            w.Write((ushort)0x0007).Write((ushort)0x000D);              // RunForward, TurnRight
            w.Write(2.5f);                                              // forward speed
            w.Write((ushort)0x0087).Write((ushort)0x8001).Write(1f);    // the action item
        }, autonomous: true);

        var u = MovementMessages.ReadUpdateMotion(m);
        Assert.Equal(0x50000001u, u.Guid);
        Assert.Equal(2, u.InstanceSequence);
        Assert.Equal(11, u.MovementSequence);
        Assert.Equal(6, u.ServerControlSequence);
        Assert.True(u.IsAutonomous);
        Assert.Equal(MovementType.General, u.Type);
        Assert.Equal(0x8000003Du, u.State.Stance);
        Assert.Equal(MotionCommands.RunForward, u.State.ForwardCommand);
        Assert.Equal(2.5f, u.State.ForwardSpeed);
        Assert.Equal(MotionCommands.TurnRight, u.State.TurnCommand);
        Assert.Equal(1f, u.State.TurnSpeed);
        Assert.Null(u.State.SideStepCommand);
        Assert.Null(u.Target);
    }

    [Fact]
    public void UpdateMotion_with_no_flags_is_standing_ready()
    {
        var m = UpdateMotion(0x80000010, 1, w =>
        {
            w.Write((byte)0).Write((byte)0).Write((ushort)0x003C);      // HandCombat
            w.Write(0u);
        });
        var u = MovementMessages.ReadUpdateMotion(m);
        Assert.Equal(0x8000003Cu, u.State.Stance);
        Assert.Equal(MotionCommands.Ready, u.State.ForwardCommand);
        Assert.Null(u.State.TurnCommand);
    }

    [Fact]
    public void UpdateMotion_reads_sidestep_and_stance_inside_the_state_and_a_sticky_target()
    {
        var m = UpdateMotion(0x80000010, 1, w =>
        {
            w.Write((byte)0).Write((byte)1).Write((ushort)0x003D);      // stick to object
            w.Write(0x1u | 0x8 | 0x10);
            w.Write((ushort)0x003E).Write((ushort)0x0010);              // SwordCombat, SideStepLeft
            w.Write(1.5f);
            w.Write(0x50000002u);                                       // sticky object
        });
        var u = MovementMessages.ReadUpdateMotion(m);
        Assert.Equal(0x8000003Eu, u.State.Stance);
        Assert.Equal(MotionCommands.SideStepLeft, u.State.SideStepCommand);
        Assert.Equal(1.5f, u.State.SideStepSpeed);
        Assert.Equal(0x50000002u, u.Target?.TargetGuid);
    }

    [Fact]
    public void UpdateMotion_move_to_object_runs_toward_the_target()
    {
        var m = UpdateMotion(0x80000010, 1, w =>
        {
            w.Write((byte)6).Write((byte)0).Write((ushort)0x003D);
            w.Write(0x50000001u);                                       // target
            w.Write(0xA9B40017u).Write(10f).Write(20f).Write(30f);      // origin
            w.Write(0x1EEu);                                            // movement parameters
            w.Write(0.6f).Write(0f).Write(float.MaxValue).Write(1f).Write(15f).Write(1.25f);
            w.Write(1.8f);                                              // run rate
        });
        var u = MovementMessages.ReadUpdateMotion(m);
        Assert.Equal(MovementType.MoveToObject, u.Type);
        Assert.Equal(MotionCommands.RunForward, u.State.ForwardCommand);
        Assert.Equal(1.8f, u.State.ForwardSpeed);
        Assert.Equal(new MotionTarget(0x50000001, 0xA9B40017, new Vector3(10, 20, 30), 1.25f, 1.8f, 0.6f, (MoveToFlags)0x1EE, 15f), u.Target); // stops 0.6 m off
    }

    [Fact]
    public void UpdateMotion_turn_to_heading_turns()
    {
        var m = UpdateMotion(0x80000010, 1, w =>
        {
            w.Write((byte)9).Write((byte)0).Write((ushort)0x003D);
            w.Write(0u).Write(1.5f).Write(90f);
        });
        var u = MovementMessages.ReadUpdateMotion(m);
        Assert.Equal(MotionCommands.TurnRight, u.State.TurnCommand);
        Assert.Equal(1.5f, u.State.TurnSpeed);
        Assert.True(u.State.TurnsTo);
        Assert.Equal(90f, u.Target?.Heading);
    }

    [Fact]
    public void VectorUpdate_and_teleport_are_read()
    {
        var w = new PacketWriter();
        w.Write(0x50000001u).Write(1f).Write(2f).Write(3f).Write(0f).Write(0f).Write(0.5f).Write((ushort)4).Write((ushort)8);
        var (guid, velocity, omega, instance) = MovementMessages.ReadVectorUpdate(new GameMessage(Opcode.VectorUpdate, w.ToArray()));
        Assert.Equal(0x50000001u, guid);
        Assert.Equal(new Vector3(1, 2, 3), velocity);
        Assert.Equal(new Vector3(0, 0, 0.5f), omega);
        Assert.Equal(4, instance);

        var t = new PacketWriter().Write((ushort)12).Write((ushort)0);
        Assert.Equal(12, MovementMessages.ReadPlayerTeleport(new GameMessage(Opcode.PlayerTeleport, t.ToArray())));
    }

    [Fact]
    public void UpdatePosition_trailing_sequences_are_found_past_optional_fields()
    {
        var w = new PacketWriter();
        w.Write(0x50000001u).Write(0x1u | 0x2 | 0x10 | 0x20);           // velocity, placement, no x, no y
        w.Write(0xA9B40017u).Write(1f).Write(2f).Write(3f);
        w.Write(0.7f).Write(0.7f);                                       // w, z
        w.Write(0f).Write(0f).Write(1f);                                 // velocity
        w.Write(0x65u);                                                  // placement
        w.Write((ushort)1).Write((ushort)2).Write((ushort)3).Write((ushort)4);
        var m = new GameMessage(Opcode.UpdatePosition, w.ToArray());

        Assert.Equal(((ushort)1, (ushort)2, (ushort)3, (ushort)4), MovementMessages.ReadUpdatePositionSequences(m));
        Assert.Equal(0xA9B40017u, WorldMessages.ReadUpdatePosition(m).Position.Cell);
        // A projectile's flight between updates comes from this velocity.
        Assert.Equal(new Vector3(0, 0, 1f), WorldMessages.ReadUpdatePositionAndVelocity(m).Velocity);
    }

    /// <summary>A minimal ObjectCreate: model header, physics with movement and position, timestamps, weenie header.</summary>
    internal static GameMessage ObjectCreate(uint guid, Position position, ushort[] stamps, bool withMotion)
    {
        var w = new PacketWriter();
        w.Write(guid);
        w.Write((byte)0x11).Write((byte)0).Write((byte)0).Write((byte)0);
        w.Write(0x8000u | (withMotion ? 0x10000u : 0) | 0x1); // position, movement, setup
        w.Write(0x400u);                                        // physics state
        if (withMotion)
        {
            var motion = new PacketWriter();
            motion.Write((byte)0).Write((byte)0).Write((ushort)0x003D).Write(0x2u).Write((ushort)0x0013).Align(); // Sitting
            w.Write((uint)motion.Length).Write(motion.Span).Write(0u);
        }
        MovementMessages.WritePosition(w, position);
        w.Write(0x02000001u);                                   // setup
        foreach (var s in stamps) w.Write(s);
        w.Align();
        w.Write(0u).WriteString16L("Tester").Write((ushort)1).Write((ushort)0x1036).Write(0x10u);
        return new GameMessage(Opcode.ObjectCreate, w.ToArray());
    }

    [Fact]
    public void ObjectCreate_physics_timestamps_and_motion_are_read()
    {
        ushort[] stamps = { 10, 11, 12, 13, 14, 15, 16, 17, 18 };
        var m = ObjectCreate(0x50000001, Spot, stamps, withMotion: true);

        var (motion, seq) = MovementMessages.ReadObjectCreatePhysics(m);
        Assert.Equal(new MotionSequences(Instance: 18, ServerControl: 15, Teleport: 14, ForcePosition: 16), seq);
        Assert.Equal(0x41000013u, motion?.ForwardCommand);

        // The existing parser reads the same message.
        var obj = WorldMessages.ReadObjectCreate(m);
        Assert.Equal("Tester", obj.Name);
        Assert.Equal(Spot.Cell, obj.Position?.Cell);
    }

    [Fact]
    public void Sequence_comparison_wraps()
    {
        Assert.True(MotionSequences.IsNewer(1, 0xFFFF));
        Assert.True(MotionSequences.IsNewer(5, 4));
        Assert.False(MotionSequences.IsNewer(4, 5));
        Assert.False(MotionSequences.IsNewer(4, 4));
    }
}
