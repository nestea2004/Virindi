using System.Numerics;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.Interaction;

/// <summary>Wire layouts for using things, door state messages, and the rules built on them.</summary>
public class InteractionMessageTests
{
    private const uint Player = 0x50000001, DoorGuid = 0x7A9B4001;

    [Fact]
    public void Use_carries_the_target_guid()
    {
        var r = ClientMessages.Use(7, DoorGuid).Reader();
        Assert.Equal(7u, r.ReadUInt32());
        Assert.Equal(0x0036u, r.ReadUInt32());
        Assert.Equal(DoorGuid, r.ReadUInt32());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void UseWithTarget_carries_source_then_target()
    {
        var m = ClientMessages.UseWithTarget(8, 0x80000042, DoorGuid);
        Assert.Equal(Opcode.GameAction, m.Opcode);
        var r = m.Reader();
        Assert.Equal(8u, r.ReadUInt32());
        Assert.Equal(0x0035u, r.ReadUInt32());
        Assert.Equal(0x80000042u, r.ReadUInt32());
        Assert.Equal(DoorGuid, r.ReadUInt32());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void SetState_is_read()
    {
        var w = new PacketWriter().Write(DoorGuid).Write(0x1u | 0x4 | 0x10000).Write((ushort)3).Write((ushort)9);
        var (guid, state, instance, sequence) = WorldMessages.ReadSetState(new GameMessage(Opcode.SetState, w.ToArray()));
        Assert.Equal(DoorGuid, guid);
        Assert.Equal(PhysicsState.Static | PhysicsState.Ethereal | PhysicsState.HasPhysicsBsp, state);
        Assert.Equal(3, instance);
        Assert.Equal(9, sequence);
    }

    [Fact]
    public void PublicUpdatePropertyBool_is_read()
    {
        var w = new PacketWriter().Write((byte)5).Write(DoorGuid).Write(3u).Write(1u);
        var (guid, property, value) = WorldMessages.ReadPublicUpdatePropertyBool(new GameMessage(Opcode.PublicUpdatePropertyBool, w.ToArray()));
        Assert.Equal((DoorGuid, Interactions.PropertyLocked, true), (guid, property, value));
    }

    [Fact]
    public void Door_motions_come_off_the_wire_as_On_and_Off()
    {
        Assert.Equal(Interactions.DoorOpenMotion, MotionCommands.FromWire(0x000B));
        Assert.Equal(Interactions.DoorClosedMotion, MotionCommands.FromWire(0x000C));
    }

    [Fact]
    public void ObjectCreate_reads_physics_state_and_the_use_fields_of_the_weenie_header()
    {
        var m = DoorCreate(DoorGuid, "Door", open: true);
        var obj = WorldMessages.ReadObjectCreate(m);

        Assert.Equal("Door", obj.Name);
        Assert.True(obj.IsEthereal);
        Assert.True(obj.IsDoor);
        Assert.Equal(Usable.Remote, obj.Usable);
        Assert.Equal(2.5f, obj.UseRadius);
        Assert.True(obj.IsInWorld);

        // The motion it was created in: open.
        var (motion, _) = MovementMessages.ReadObjectCreatePhysics(m);
        Assert.Equal(Interactions.DoorOpenMotion, motion?.ForwardCommand);
        Assert.Equal(DoorState.Open, Interactions.GetDoorState(obj, motion));
    }

    [Fact]
    public void ObjectCreate_reads_how_see_through_it_is_and_its_spin()
    {
        var w = new PacketWriter();
        w.Write(0x80000043u);
        w.Write((byte)0x11).Write((byte)0).Write((byte)0).Write((byte)0);
        w.Write(0x40000u | 0x10).Write(0u);                      // translucency, omega; state 0
        w.Write(0.25f).Write(0f).Write(0f).Write(1.5f);
        for (int i = 0; i < 9; i++) w.Write((ushort)0);
        w.Align();
        w.Write(0u);                                             // no optional weenie fields
        w.WriteString16L("Ghostly Orb").Write((ushort)0x1234).Write((ushort)0x1036).Write((uint)ItemType.Misc);
        w.Write(0u).Align();

        var orb = WorldMessages.ReadObjectCreate(new GameMessage(Opcode.ObjectCreate, w.ToArray()));
        Assert.Equal("Ghostly Orb", orb.Name); // the fields after are still read from the right place
        Assert.Equal(0.25f, orb.Translucency);
        Assert.Equal(new System.Numerics.Vector3(0, 0, 1.5f), orb.Omega);
    }

    [Fact]
    public void ObjectCreate_reads_where_a_carried_item_is()
    {
        var w = new PacketWriter();
        w.Write(0x80000042u);
        w.Write((byte)0x11).Write((byte)0).Write((byte)0).Write((byte)0);
        w.Write(0u).Write(0u);                                   // no physics fields, state 0
        for (int i = 0; i < 9; i++) w.Write((ushort)0);
        w.Align();
        w.Write(0x8u | 0x10 | 0x80000 | 0x4000);                 // value, usable, target type, container
        w.WriteString16L("Copper Key").Write((ushort)0x1234).Write((ushort)0x1036).Write((uint)ItemType.Key);
        w.Write(0u).Align();                                     // description flags
        w.Write(25u);                                            // value
        w.Write(0x200008u);                                      // usable: contained, on a remote target
        w.Write((uint)(ItemType.Misc | ItemType.Container));     // target type
        w.Write(Player);                                         // container

        var key = WorldMessages.ReadObjectCreate(new GameMessage(Opcode.ObjectCreate, w.ToArray()));
        Assert.Equal(Player, key.ContainerId);
        Assert.Equal(ItemType.Misc | ItemType.Container, key.TargetType);
        Assert.False(key.IsInWorld);
        Assert.True(Interactions.IsKey(key));
    }

    [Fact]
    public void Door_state_comes_from_motion_then_physics_then_lock()
    {
        var door = new WorldObject(DoorGuid) { Name = "Door", DescriptionFlags = ObjectDescriptionFlags.Door };
        Assert.Equal(DoorState.Closed, Interactions.GetDoorState(door, null));
        Assert.Equal(DoorState.Open, Interactions.GetDoorState(door, new MotionState { ForwardCommand = Interactions.DoorOpenMotion }));

        door.PhysicsState = PhysicsState.Ethereal;
        Assert.Equal(DoorState.Open, Interactions.GetDoorState(door, MotionState.Idle));
        Assert.Equal(DoorState.Closed, Interactions.GetDoorState(door, new MotionState { ForwardCommand = Interactions.DoorClosedMotion }));

        door.IsLocked = true;
        Assert.Equal(DoorState.Locked, Interactions.GetDoorState(door, new MotionState { ForwardCommand = Interactions.DoorClosedMotion }));
        Assert.Contains("Locked", Interactions.UseHint(door, new MotionState { ForwardCommand = Interactions.DoorClosedMotion }));
    }

    [Theory]
    [InlineData("Door", InteractionKind.Door)]
    [InlineData("Gate", InteractionKind.Door)]
    [InlineData("Portcullis", InteractionKind.Door)]
    [InlineData("Lever", InteractionKind.Switch)]
    [InlineData("Pressure Plate", InteractionKind.Switch)]
    [InlineData("Well", InteractionKind.Item)]
    public void Objects_without_flags_are_classified_by_name(string name, InteractionKind kind) =>
        Assert.Equal(kind, Interactions.Classify(new WorldObject(0x7A9B4002) { Name = name }));

    [Fact]
    public void Flags_win_over_names()
    {
        Assert.Equal(InteractionKind.Portal, Interactions.Classify(new WorldObject(1) { Name = "Gateway", Type = ItemType.Portal }));
        Assert.Equal(InteractionKind.Npc, Interactions.Classify(new WorldObject(2) { Name = "Town Crier", Type = ItemType.Creature }));
        Assert.Equal(InteractionKind.Creature, Interactions.Classify(new WorldObject(3) { Name = "Drudge", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable }));
        Assert.Equal(InteractionKind.Vendor, Interactions.Classify(new WorldObject(4) { Name = "Shopkeeper", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Vendor }));
        Assert.Equal(InteractionKind.Container, Interactions.Classify(new WorldObject(5) { Name = "Chest", Type = ItemType.Container }));
    }

    [Fact]
    public void Unlockers_are_found_in_the_pack_and_side_packs_keys_first()
    {
        var pack = new WorldObject(0x80000010) { Name = "Pack", Type = ItemType.Container, ContainerId = Player };
        var pick = new WorldObject(0x80000011) { Name = "Plain Lockpick", Type = ItemType.Misc, ContainerId = Player };
        var key = new WorldObject(0x80000012) { Name = "Iron Key", Type = ItemType.Key, ContainerId = pack.Guid };
        var someoneElses = new WorldObject(0x80000013) { Name = "Gold Key", Type = ItemType.Key, ContainerId = 0x50000002 };

        Assert.Same(key, Interactions.FindUnlocker([someoneElses, pick, pack, key], Player));
        Assert.Same(pick, Interactions.FindUnlocker([someoneElses, pick, pack], Player));
        Assert.Null(Interactions.FindUnlocker([someoneElses, pack], Player));
    }

    [Fact]
    public void Server_feedback_updates_lock_state()
    {
        var door = new WorldObject(DoorGuid) { Name = "Door" };
        Assert.Same(door, Interactions.ApplyFeedback("The Door is locked!", door, null));
        Assert.True(door.IsLocked);
        Assert.Null(Interactions.ApplyFeedback("The Door is locked!", door, null)); // no change the second time

        Assert.Same(door, Interactions.ApplyFeedback("The Door has been unlocked.\n", null, door));
        Assert.False(door.IsLocked);
        door.IsLocked = true;
        Assert.Same(door, Interactions.ApplyFeedback("You have successfully picked the lock!  It is now unlocked.\n ", null, door));
        Assert.False(door.IsLocked);
        Assert.Null(Interactions.ApplyFeedback("Hello there", door, door));
    }

    [Fact]
    public void Use_errors_read_well()
    {
        Assert.Null(WeenieErrors.Describe(0));
        Assert.Equal("The key doesn't fit this lock.", WeenieErrors.Describe(0x04B2));
        Assert.Equal("You're too busy!", WeenieErrors.Describe(0x001D));
        Assert.Equal("(error 0x1234)", WeenieErrors.Describe(0x1234));
        Assert.StartsWith("Either you or one of the items involved does not pass", WeenieErrors.Describe(0x0437));
        Assert.Equal("You must own a house to use this command.", WeenieErrors.Describe(0x047F));
        Assert.Equal("You must be above level 20 to purchase this dwelling.", WeenieErrors.Describe(0x0488, "20"));
        // The retail client's wording, the word put in where it goes.
        Assert.Equal("You fail to affect Bob because you are acting across a house boundary!", WeenieErrors.Describe(0x0054, "Bob"));
        Assert.Equal("Bob is too busy to accept gifts right now.", WeenieErrors.Describe(0x001E, "Bob"));
        Assert.Equal("Banned Characters: Bob", WeenieErrors.Describe(0x053B, "Bob"));
        Assert.Equal("You fail to affect Bob because Bob is not a player killer!", WeenieErrors.Describe(0x0052, "Bob"));
        Assert.Null(WeenieErrors.Describe(0x0054, "A sentence the server wrote itself."));
        Assert.Null(WeenieErrors.Describe(0x055E, "Away"));
        Assert.DoesNotContain("(error", WeenieErrors.Describe(0x0402));
    }

    [Fact]
    public void Every_trade_notice_has_words_and_a_closed_trade_says_nothing()
    {
        for (uint code = 0x044C; code <= 0x045B; code++)
            Assert.DoesNotContain("(error", WeenieErrors.Describe(code));
        Assert.True(WeenieErrors.IsSilent(0x0451));
        Assert.False(WeenieErrors.IsSilent(0x0455));
        Assert.False(WeenieErrors.IsSilent(0x0529)); // "Trade Complete!"
    }

    /// <summary>
    /// A door as ACE describes it: setup, motion table and position; the held motion (On if open);
    /// physics state Static | HasPhysicsBSP, plus Ethereal if open; weenie header with the Door
    /// flag, Usable Remote and a use radius.
    /// </summary>
    internal static GameMessage DoorCreate(uint guid, string name, bool open)
    {
        var w = new PacketWriter();
        w.Write(guid);
        w.Write((byte)0x11).Write((byte)0).Write((byte)0).Write((byte)0);
        w.Write(0x1u | 0x2 | 0x8000 | 0x10000);                  // setup, motion table, position, movement
        w.Write(0x1u | 0x10000 | (open ? 0x4u : 0));             // physics state
        var motion = new PacketWriter();
        motion.Write((byte)0).Write((byte)0).Write((ushort)0x003D)
              .Write(0x2u).Write((ushort)(open ? 0x000B : 0x000C)).Align();
        w.Write((uint)motion.Length).Write(motion.Span).Write(0u);
        MovementMessages.WritePosition(w, new Position(0xA9B40021, new Vector3(100, 50, 60), Quaternion.Identity));
        w.Write(0x09000004u);                                     // motion table
        w.Write(0x020000CEu);                                     // setup
        for (int i = 0; i < 9; i++) w.Write((ushort)1);
        w.Align();
        w.Write(0x10u | 0x20);                                    // usable, use radius
        w.WriteString16L(name).Write((ushort)412).Write((ushort)0x1317).Write((uint)ItemType.Misc);
        w.Write((uint)(ObjectDescriptionFlags.Door | ObjectDescriptionFlags.Stuck)).Align();
        w.Write((uint)Usable.Remote).Write(2.5f);
        return new GameMessage(Opcode.ObjectCreate, w.ToArray());
    }
}
