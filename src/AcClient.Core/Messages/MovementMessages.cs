using System.Numerics;
using AcClient.Core.Net;
using AcClient.Core.World;

namespace AcClient.Core.Messages;

/// <summary>Walk/run state of a movement key, as the client reports it (HoldKey).</summary>
public enum HoldKey : uint
{
    Invalid = 0,
    None    = 1,
    Run     = 2,
}

/// <summary>How an UpdateMotion describes the movement that follows (MovementType).</summary>
public enum MovementType : byte
{
    General        = 0x0, // an interpreted motion state ("Invalid" in ACE)
    MoveToObject   = 0x6,
    MoveToPosition = 0x7,
    TurnToObject   = 0x8,
    TurnToHeading  = 0x9,
}

/// <summary>Well-known MotionCommand and stance ids (full 32-bit form).</summary>
public static class MotionCommands
{
    public const uint Ready         = 0x41000003;
    public const uint WalkForward   = 0x45000005;
    public const uint WalkBackwards = 0x45000006;
    public const uint RunForward    = 0x44000007;
    public const uint TurnRight     = 0x6500000D;
    public const uint TurnLeft      = 0x6500000E;
    public const uint SideStepRight = 0x6500000F;
    public const uint SideStepLeft  = 0x65000010;
    public const uint Jump          = 0x2500003B;
    public const uint NonCombat     = 0x8000003D;

    // The wire carries only the low 16 bits of a command. Those are unique, and commands come in
    // runs that share a class byte, so a short table of (first low id, class byte) restores them.
    private static readonly (ushort From, byte Class)[] Runs =
    {
        (0x001, 0x85), (0x003, 0x41), (0x004, 0x40), (0x005, 0x45), (0x007, 0x44), (0x008, 0x40),
        (0x00D, 0x65), (0x011, 0x40), (0x012, 0x41), (0x015, 0x40), (0x03A, 0x20), (0x03B, 0x25),
        (0x03C, 0x80), (0x04A, 0x10), (0x04C, 0x13), (0x04D, 0x10), (0x079, 0x13), (0x09B, 0x12),
        (0x09C, 0x10), (0x0CA, 0x13), (0x0CD, 0x10), (0x0D3, 0x40), (0x0D4, 0x12), (0x0E0, 0x40),
        (0x0E2, 0x10), (0x0E4, 0x40), (0x0E8, 0x80), (0x0EA, 0x43), (0x0F9, 0x42), (0x0FA, 0x43),
        (0x10E, 0x10), (0x118, 0x43), (0x119, 0x13), (0x11A, 0x43), (0x11E, 0x10), (0x135, 0x13),
        (0x136, 0x40), (0x13A, 0x10), (0x13B, 0x80), (0x13D, 0x43), (0x14A, 0x13), (0x153, 0x10),
    };

    /// <summary>
    /// True for one-shot commands (spell gestures, attacks, emotes: classes 0x10, 0x12, 0x13), as
    /// opposed to looping states (Ready, walking, running, sitting) and stances.
    /// </summary>
    public static bool IsAction(uint command) => (command & 0x10000000) != 0 && (command & 0xC0000000) == 0;

    /// <summary>Restores a full command id from the 16 bits the server sends.</summary>
    public static uint FromWire(ushort low)
    {
        if (low == 0) return 0;
        byte cls = 0x40;
        foreach (var (from, c) in Runs)
        {
            if (low < from) break;
            cls = c;
        }
        return ((uint)cls << 24) | low;
    }

    /// <summary>Stances are sent as their low 16 bits; all of them have class 0x80.</summary>
    public static uint StanceFromWire(ushort low) => low == 0 ? NonCombat : 0x80000000u | low;
}

/// <summary>
/// The four physics timestamps the server expects a client to echo with its movement: the
/// object's instance, the last server-controlled move, the last teleport and the last forced
/// position. Taken from CreateObject, UpdatePosition, UpdateMotion and PlayerTeleport.
/// </summary>
public readonly record struct MotionSequences(ushort Instance, ushort ServerControl, ushort Teleport, ushort ForcePosition)
{
    /// <summary>True if <paramref name="a"/> is newer than <paramref name="b"/>, allowing for wrap-around.</summary>
    public static bool IsNewer(ushort a, ushort b) => (short)(a - b) > 0;
}

/// <summary>
/// The movement keys the client reports in MoveToState (RawMotionState). A zero command means
/// "not sent" (the server then assumes Ready / none). Speeds default to 1.
/// </summary>
public readonly record struct RawMotionState
{
    public HoldKey CurrentHoldKey { get; init; }
    public uint Stance { get; init; }
    public uint ForwardCommand { get; init; }
    public float ForwardSpeed { get; init; }
    public uint SideStepCommand { get; init; }
    public float SideStepSpeed { get; init; }
    public uint TurnCommand { get; init; }
    public float TurnSpeed { get; init; }
    /// <summary>One-off actions sent with the keys: the standard emotes (*wave*).</summary>
    public IReadOnlyList<RawMotionAction>? Actions { get; init; }

    public RawMotionState()
    {
        CurrentHoldKey = HoldKey.None;
        Stance = MotionCommands.NonCombat;
        ForwardSpeed = SideStepSpeed = TurnSpeed = 1f;
    }

    public bool IsIdle => ForwardCommand == 0 && SideStepCommand == 0 && TurnCommand == 0;
}

/// <summary>
/// An action in MoveToState's command list: the motion's low 16 bits, the client's action stamp
/// (the top bit marks it as the client's own), and its speed.
/// </summary>
public readonly record struct RawMotionAction(uint Motion, ushort Stamp, float Speed = 1f);

/// <summary>How a MoveTo is carried out (the retail client's movement parameters); only the flags used here.</summary>
[Flags]
public enum MoveToFlags : uint
{
    None = 0,
    CanWalk = 0x1,
    CanRun = 0x2,
    CanCharge = 0x10,
    /// <summary>On arriving it keeps at arm's length of its target for a moment.</summary>
    Sticky = 0x80,
    /// <summary>The distance to stop at is measured between the bodies' edges, not their middles.</summary>
    UseSpheres = 0x400,
}

/// <summary>
/// Where a move or turn goes: an object, a spot, or a heading. <paramref name="StopDistance"/>: a MoveTo
/// stops this far from its target. <paramref name="WalkWithin"/>: one that may walk does so when it has no
/// further than this to go, at <paramref name="Speed"/>.
/// </summary>
public readonly record struct MotionTarget(uint TargetGuid, uint Cell, Vector3 Origin, float Heading, float RunRate, float StopDistance = 0,
    MoveToFlags Flags = MoveToFlags.None, float WalkWithin = 0, float Speed = 1)
{
    /// <summary>Whether the retail client would walk rather than run the <paramref name="distance"/> left.</summary>
    public bool Walks(float distance) =>
        (Flags & MoveToFlags.CanCharge) == 0 && (Flags & MoveToFlags.CanWalk) != 0
        && ((Flags & MoveToFlags.CanRun) == 0 || distance - StopDistance <= WalkWithin);
}

/// <summary>A parsed UpdateMotion (0xF74C), or the motion carried in an ObjectCreate.</summary>
public sealed record MotionUpdate(
    uint Guid,
    ushort InstanceSequence,
    ushort MovementSequence,
    ushort ServerControlSequence,
    bool IsAutonomous,
    MovementType Type,
    MotionState State,
    MotionTarget? Target);

/// <summary>Builders and parsers for movement messages.</summary>
public static class MovementMessages
{
    [Flags]
    private enum RawFlags : uint
    {
        CurrentHoldKey = 0x1, CurrentStyle = 0x2, ForwardCommand = 0x4, ForwardHoldKey = 0x8,
        ForwardSpeed = 0x10, SideStepCommand = 0x20, SideStepHoldKey = 0x40, SideStepSpeed = 0x80,
        TurnCommand = 0x100, TurnHoldKey = 0x200, TurnSpeed = 0x400,
    }

    [Flags]
    private enum StateFlags : uint
    {
        CurrentStyle = 0x1, ForwardCommand = 0x2, ForwardSpeed = 0x4, SideStepCommand = 0x8,
        SideStepSpeed = 0x10, TurnCommand = 0x20, TurnSpeed = 0x40,
    }

    private const byte StickToObject = 0x1;

    // ------------------------------------------------------------------ client -> server

    /// <summary>
    /// MoveToState (game action 0xF61C), sent whenever a movement key goes down or up: the raw
    /// motion state, the current position, the four echoed sequences, then a contact byte
    /// (bit 0 on the ground, bit 1 standing long jump), padded to four bytes.
    /// </summary>
    public static GameMessage MoveToState(uint sequence, RawMotionState raw, Position position, MotionSequences seq, bool contact, bool standingLongJump = false) =>
        ClientMessages.GameAction(sequence, GameActionType.MoveToState, w =>
        {
            WriteRawMotionState(w, raw);
            WritePosition(w, position);
            WriteSequences(w, seq);
            w.Write((byte)((contact ? 1 : 0) | (standingLongJump ? 2 : 0)));
            w.Align();
        });

    /// <summary>AutonomousPosition (game action 0xF753): position, sequences, contact byte, padding.</summary>
    public static GameMessage AutonomousPosition(uint sequence, Position position, MotionSequences seq, bool contact) =>
        ClientMessages.GameAction(sequence, GameActionType.AutonomousPosition, w =>
        {
            WritePosition(w, position);
            WriteSequences(w, seq);
            w.Write((byte)(contact ? 1 : 0));
            w.Align();
        });

    /// <summary>
    /// Jump (game action 0xF61B): extent (0..1 power), launch velocity, the sequences. ACE then
    /// reads an object guid and spell id it does not use; they are sent as zero so it never
    /// runs past the end of the message.
    /// </summary>
    public static GameMessage Jump(uint sequence, float extent, Vector3 velocity, MotionSequences seq) =>
        ClientMessages.GameAction(sequence, GameActionType.Jump, w =>
        {
            w.Write(extent).Write(velocity.X).Write(velocity.Y).Write(velocity.Z);
            WriteSequences(w, seq);
            w.Write(0u).Write(0u);
        });

    /// <summary>
    /// The raw motion state: a dword of flags (low 11 bits) and command-list length (from bit 11),
    /// then each flagged field in flag order. Defaults (Ready, speed 1, NonCombat) are omitted.
    /// </summary>
    public static void WriteRawMotionState(PacketWriter w, RawMotionState raw)
    {
        RawFlags flags = 0;
        if (raw.CurrentHoldKey != HoldKey.Invalid) flags |= RawFlags.CurrentHoldKey;
        if (raw.Stance != 0 && raw.Stance != MotionCommands.NonCombat) flags |= RawFlags.CurrentStyle;
        if (raw.ForwardCommand != 0 && raw.ForwardCommand != MotionCommands.Ready) flags |= RawFlags.ForwardCommand | RawFlags.ForwardHoldKey;
        if (raw.ForwardCommand != 0 && raw.ForwardSpeed != 1f) flags |= RawFlags.ForwardSpeed;
        if (raw.SideStepCommand != 0) flags |= RawFlags.SideStepCommand | RawFlags.SideStepHoldKey;
        if (raw.SideStepCommand != 0 && raw.SideStepSpeed != 1f) flags |= RawFlags.SideStepSpeed;
        if (raw.TurnCommand != 0) flags |= RawFlags.TurnCommand | RawFlags.TurnHoldKey;
        if (raw.TurnCommand != 0 && raw.TurnSpeed != 1f) flags |= RawFlags.TurnSpeed;

        int actions = Math.Min(raw.Actions?.Count ?? 0, 0x1F);
        w.Write((uint)flags | ((uint)actions << 11)); // the command list's length sits above the flags
        if ((flags & RawFlags.CurrentHoldKey) != 0) w.Write((uint)raw.CurrentHoldKey);
        if ((flags & RawFlags.CurrentStyle) != 0) w.Write(raw.Stance);
        if ((flags & RawFlags.ForwardCommand) != 0) w.Write(raw.ForwardCommand);
        if ((flags & RawFlags.ForwardHoldKey) != 0) w.Write((uint)raw.CurrentHoldKey);
        if ((flags & RawFlags.ForwardSpeed) != 0) w.Write(raw.ForwardSpeed);
        if ((flags & RawFlags.SideStepCommand) != 0) w.Write(raw.SideStepCommand);
        if ((flags & RawFlags.SideStepHoldKey) != 0) w.Write((uint)raw.CurrentHoldKey);
        if ((flags & RawFlags.SideStepSpeed) != 0) w.Write(raw.SideStepSpeed);
        if ((flags & RawFlags.TurnCommand) != 0) w.Write(raw.TurnCommand);
        if ((flags & RawFlags.TurnHoldKey) != 0) w.Write((uint)raw.CurrentHoldKey);
        if ((flags & RawFlags.TurnSpeed) != 0) w.Write(raw.TurnSpeed);
        for (int i = 0; i < actions; i++)
        {
            var a = raw.Actions![i];
            w.Write((ushort)(a.Motion & 0xFFFF)).Write((ushort)(a.Stamp | 0x8000)).Write(a.Speed);
        }
    }

    /// <summary>A full position: cell, origin, then the quaternion as w, x, y, z (32 bytes).</summary>
    public static void WritePosition(PacketWriter w, Position p)
    {
        w.Write(p.Cell).Write(p.Local.X).Write(p.Local.Y).Write(p.Local.Z);
        w.Write(p.Rotation.W).Write(p.Rotation.X).Write(p.Rotation.Y).Write(p.Rotation.Z);
    }

    private static void WriteSequences(PacketWriter w, MotionSequences s) =>
        w.Write(s.Instance).Write(s.ServerControl).Write(s.Teleport).Write(s.ForcePosition);

    // ------------------------------------------------------------------ server -> client

    /// <summary>
    /// UpdateMotion (0xF74C): guid, instance sequence, movement sequence, server-control
    /// sequence, autonomous byte, padding, then the movement data.
    /// </summary>
    public static MotionUpdate ReadUpdateMotion(GameMessage m)
    {
        var r = m.Reader();
        uint guid = r.ReadUInt32();
        ushort instance = r.ReadUInt16();
        ushort movement = r.ReadUInt16();
        ushort serverControl = r.ReadUInt16();
        bool autonomous = r.ReadByte() != 0;
        r.Align();
        var (type, state, target) = ReadMovementData(ref r);
        return new MotionUpdate(guid, instance, movement, serverControl, autonomous, type, state, target);
    }

    /// <summary>
    /// Movement data without its sequence header: type byte, motion flags byte, stance (ushort),
    /// then either an interpreted motion state or a MoveTo/TurnTo description.
    /// MoveTo is shown as running at the given run rate, TurnTo as turning right.
    /// </summary>
    public static (MovementType Type, MotionState State, MotionTarget? Target) ReadMovementData(ref PacketReader r)
    {
        var type = (MovementType)r.ReadByte();
        byte motionFlags = r.ReadByte();
        uint stance = MotionCommands.StanceFromWire(r.ReadUInt16());

        switch (type)
        {
            case MovementType.General:
            {
                var state = ReadInterpretedMotionState(ref r, stance);
                uint sticky = (motionFlags & StickToObject) != 0 && r.Remaining >= 4 ? r.ReadUInt32() : 0;
                return (type, state, sticky != 0 ? new MotionTarget(sticky, 0, default, 0, 1) : null);
            }
            case MovementType.MoveToObject:
            case MovementType.MoveToPosition:
            {
                uint target = type == MovementType.MoveToObject ? r.ReadUInt32() : 0;
                uint cell = r.ReadUInt32();
                var origin = ReadVector3(ref r);
                var how = (MoveToFlags)r.ReadUInt32();
                float distance = r.ReadSingle(); // distance to object: where the move stops
                r.Skip(2 * 4);                  // min distance, fail distance
                float speed = r.ReadSingle();
                float walkWithin = r.ReadSingle(); // walk/run threshold
                float heading = r.ReadSingle(); // desired heading
                float runRate = r.ReadSingle();
                var state = new MotionState { Stance = stance, ForwardCommand = MotionCommands.RunForward, ForwardSpeed = runRate * (speed > 0 ? speed : 1) };
                return (type, state, new MotionTarget(target, cell, origin, heading, runRate, distance, how, walkWithin, speed > 0 ? speed : 1));
            }
            case MovementType.TurnToObject:
            case MovementType.TurnToHeading:
            {
                uint target = 0;
                float heading;
                if (type == MovementType.TurnToObject) { target = r.ReadUInt32(); r.ReadSingle(); }
                r.ReadUInt32();                 // movement parameter flags
                float speed = r.ReadSingle();
                heading = r.ReadSingle();
                var state = new MotionState { Stance = stance, TurnCommand = MotionCommands.TurnRight, TurnSpeed = speed == 0 ? 1 : speed, TurnsTo = true };
                return (type, state, new MotionTarget(target, 0, default, heading, 1));
            }
            default:
                return (type, new MotionState { Stance = stance }, null);
        }
    }

    /// <summary>
    /// InterpretedMotionState: flags (low 7 bits) with a command count from bit 7, the flagged
    /// commands as ushorts, the flagged speeds as floats, the command list (8 bytes each), padding.
    /// </summary>
    public static MotionState ReadInterpretedMotionState(ref PacketReader r, uint stance)
    {
        uint packed = r.ReadUInt32();
        var flags = (StateFlags)(packed & 0x7F);
        int commands = (int)(packed >> 7);

        if ((flags & StateFlags.CurrentStyle) != 0) stance = MotionCommands.StanceFromWire(r.ReadUInt16());
        uint forward = (flags & StateFlags.ForwardCommand) != 0 ? MotionCommands.FromWire(r.ReadUInt16()) : MotionCommands.Ready;
        uint? side = (flags & StateFlags.SideStepCommand) != 0 ? MotionCommands.FromWire(r.ReadUInt16()) : null;
        uint? turn = (flags & StateFlags.TurnCommand) != 0 ? MotionCommands.FromWire(r.ReadUInt16()) : null;
        float forwardSpeed = (flags & StateFlags.ForwardSpeed) != 0 ? r.ReadSingle() : 1f;
        float sideSpeed = (flags & StateFlags.SideStepSpeed) != 0 ? r.ReadSingle() : 1f;
        float turnSpeed = (flags & StateFlags.TurnSpeed) != 0 ? r.ReadSingle() : 1f;
        // One-shot actions: command (ushort), sequence (ushort, top bit = autonomous), speed.
        var actions = new List<MotionAction>(commands);
        for (int i = 0; i < commands && r.Remaining >= 8; i++)
        {
            uint command = MotionCommands.FromWire(r.ReadUInt16());
            ushort sequence = (ushort)(r.ReadUInt16() & 0x7FFF);
            float speed = r.ReadSingle();
            if (command != 0) actions.Add(new MotionAction(command, sequence, speed));
        }
        r.Align();

        return new MotionState
        {
            Stance = stance,
            ForwardCommand = forward,
            ForwardSpeed = forwardSpeed,
            SideStepCommand = side,
            SideStepSpeed = sideSpeed,
            TurnCommand = turn,
            TurnSpeed = turnSpeed,
            Actions = actions,
        };
    }

    /// <summary>VectorUpdate (0xF74E): guid, velocity, omega, instance and vector sequences.</summary>
    public static (uint Guid, Vector3 Velocity, Vector3 Omega, ushort Instance) ReadVectorUpdate(GameMessage m)
    {
        var r = m.Reader();
        uint guid = r.ReadUInt32();
        var velocity = ReadVector3(ref r);
        var omega = ReadVector3(ref r);
        ushort instance = r.ReadUInt16();
        return (guid, velocity, omega, instance);
    }

    /// <summary>PlayerTeleport (0xF751): the new teleport sequence, padded.</summary>
    public static ushort ReadPlayerTeleport(GameMessage m) => m.Reader().ReadUInt16();

    /// <summary>The four sequences that close an UpdatePosition (0xF748): instance, position, teleport, force position.</summary>
    public static (ushort Instance, ushort Position, ushort Teleport, ushort ForcePosition) ReadUpdatePositionSequences(GameMessage m)
    {
        const uint HasVelocity = 0x1, HasPlacement = 0x2, NoW = 0x8, NoX = 0x10, NoY = 0x20, NoZ = 0x40;
        var r = m.Reader();
        r.ReadUInt32(); // guid
        uint flags = r.ReadUInt32();
        r.Skip(4 + 12); // cell, origin
        foreach (uint omitted in new[] { NoW, NoX, NoY, NoZ })
            if ((flags & omitted) == 0) r.Skip(4);
        if ((flags & HasVelocity) != 0) r.Skip(12);
        if ((flags & HasPlacement) != 0) r.Skip(4);
        return (r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16());
    }

    /// <summary>
    /// The movement-related parts of an ObjectCreate (0xF745) that <see cref="WorldMessages"/> skips:
    /// the initial motion (if any) and the nine physics timestamps. Walks the same layout.
    /// </summary>
    public static (MotionState? Motion, MotionSequences Sequences) ReadObjectCreatePhysics(GameMessage m)
    {
        const uint Movement = 0x10000, AnimationFrame = 0x20000, HasPosition = 0x8000, MTable = 0x2, STable = 0x800,
            PeTable = 0x1000, CSetup = 0x1, Parent = 0x20, Children = 0x40, ObjScale = 0x80, Friction = 0x100,
            Elasticity = 0x200, Translucency = 0x40000, Velocity = 0x4, Acceleration = 0x8, Omega = 0x10,
            DefaultScript = 0x2000, DefaultScriptIntensity = 0x4000;

        var r = m.Reader();
        r.ReadUInt32(); // guid

        // Model data.
        r.ReadByte();
        int palettes = r.ReadByte(), textures = r.ReadByte(), models = r.ReadByte();
        if (palettes > 0) r.ReadPackedDword();
        for (int i = 0; i < palettes; i++) { r.ReadPackedDword(); r.Skip(2); }
        for (int i = 0; i < textures; i++) { r.ReadByte(); r.ReadPackedDword(); r.ReadPackedDword(); }
        for (int i = 0; i < models; i++) { r.ReadByte(); r.ReadPackedDword(); }
        r.Align();

        uint flags = r.ReadUInt32();
        r.ReadUInt32(); // physics state

        MotionState? motion = null;
        if ((flags & Movement) != 0)
        {
            int length = (int)r.ReadUInt32();
            if (length > 0)
            {
                var block = new PacketReader(r.ReadBytes(length));
                try { motion = ReadMovementData(ref block).State; }
                catch (EndOfStreamException) { }
                r.ReadUInt32(); // is autonomous
            }
        }
        else if ((flags & AnimationFrame) != 0) r.ReadUInt32();

        if ((flags & HasPosition) != 0) r.Skip(32);
        foreach (uint one in new[] { MTable, STable, PeTable, CSetup })
            if ((flags & one) != 0) r.Skip(4);
        if ((flags & Parent) != 0) r.Skip(8);
        if ((flags & Children) != 0) r.Skip(r.ReadInt32() * 8);
        foreach (uint one in new[] { ObjScale, Friction, Elasticity, Translucency })
            if ((flags & one) != 0) r.Skip(4);
        foreach (uint vector in new[] { Velocity, Acceleration, Omega })
            if ((flags & vector) != 0) r.Skip(12);
        if ((flags & DefaultScript) != 0) r.Skip(4);
        if ((flags & DefaultScriptIntensity) != 0) r.Skip(4);

        // position, movement, state, vector, teleport, server control, force position, visual desc, instance
        var stamps = new ushort[9];
        for (int i = 0; i < 9; i++) stamps[i] = r.ReadUInt16();
        return (motion, new MotionSequences(stamps[8], stamps[5], stamps[4], stamps[6]));
    }

    private static Vector3 ReadVector3(ref PacketReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
}
