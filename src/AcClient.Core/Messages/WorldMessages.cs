using System.Numerics;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Appearance;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Messages;

/// <summary>Parsers for the messages that describe objects in the world and the player's stats.</summary>
public static class WorldMessages
{
    [Flags]
    private enum PhysicsFlags : uint
    {
        CSetup = 0x1, MTable = 0x2, Velocity = 0x4, Acceleration = 0x8, Omega = 0x10, Parent = 0x20,
        Children = 0x40, ObjScale = 0x80, Friction = 0x100, Elasticity = 0x200, STable = 0x800,
        PeTable = 0x1000, DefaultScript = 0x2000, DefaultScriptIntensity = 0x4000, Position = 0x8000,
        Movement = 0x10000, AnimationFrame = 0x20000, Translucency = 0x40000,
    }

    [Flags]
    private enum PositionFlags : uint
    {
        HasVelocity = 0x1, HasPlacementId = 0x2, IsGrounded = 0x4,
        NoW = 0x8, NoX = 0x10, NoY = 0x20, NoZ = 0x40,
    }

    /// <summary>
    /// Reads an ObjectCreate (0xF745): guid, model data (appearance), physics description, then the weenie
    /// header up to the object's type. Later optional weenie fields are not needed yet.
    /// </summary>
    public static WorldObject ReadObjectCreate(GameMessage m)
    {
        var r = m.Reader();
        var obj = new WorldObject(r.ReadUInt32());

        obj.Appearance = ObjDesc.Read(ref r);
        ReadPhysics(ref r, obj);
        // The whole weenie header, for the item fields (icon, stack, value, burden, slots).
        AcClient.Core.World.Inventory.WeenieHeader.Read(m.Payload.AsSpan(r.Position), obj);

        var weenie = (WeenieHeaderFlags)r.ReadUInt32();
        obj.Name = r.ReadString16L();
        obj.WeenieClassId = r.ReadPackedDword();
        r.ReadPackedDword(0x06000000); // icon
        obj.Type = (ItemType)r.ReadUInt32();
        if (r.Remaining >= 4) ReadWeenieOptionals(ref r, obj, weenie);
        return obj;
    }

    /// <summary>
    /// The rest of the weenie header, up to the fields the client uses (how it is used, where it
    /// is held). Fields past the wielder are not needed and are left unread. A short tail keeps
    /// what was read so far.
    /// </summary>
    private static void ReadWeenieOptionals(ref PacketReader r, WorldObject obj, WeenieHeaderFlags weenie)
    {
        try
        {
            obj.DescriptionFlags = (ObjectDescriptionFlags)r.ReadUInt32();
            r.Align();
            if ((obj.DescriptionFlags & ObjectDescriptionFlags.IncludesSecondHeader) != 0) r.ReadUInt32();

            if ((weenie & WeenieHeaderFlags.PluralName) != 0) r.ReadString16L();
            if ((weenie & WeenieHeaderFlags.ItemsCapacity) != 0) r.ReadByte();
            if ((weenie & WeenieHeaderFlags.ContainersCapacity) != 0) r.ReadByte();
            if ((weenie & WeenieHeaderFlags.AmmoType) != 0) r.ReadUInt16();
            if ((weenie & WeenieHeaderFlags.Value) != 0) r.ReadUInt32();
            if ((weenie & WeenieHeaderFlags.Usable) != 0) obj.Usable = (Usable)r.ReadUInt32();
            if ((weenie & WeenieHeaderFlags.UseRadius) != 0) obj.UseRadius = r.ReadSingle();
            if ((weenie & WeenieHeaderFlags.TargetType) != 0) obj.TargetType = (ItemType)r.ReadUInt32();
            if ((weenie & WeenieHeaderFlags.UiEffects) != 0) r.ReadUInt32();
            if ((weenie & WeenieHeaderFlags.CombatUse) != 0) r.ReadByte();
            if ((weenie & WeenieHeaderFlags.Structure) != 0) r.ReadUInt16();
            if ((weenie & WeenieHeaderFlags.MaxStructure) != 0) r.ReadUInt16();
            if ((weenie & WeenieHeaderFlags.StackSize) != 0) r.ReadUInt16();
            if ((weenie & WeenieHeaderFlags.MaxStackSize) != 0) r.ReadUInt16();
            if ((weenie & WeenieHeaderFlags.Container) != 0) obj.ContainerId = r.ReadUInt32();
            if ((weenie & WeenieHeaderFlags.Wielder) != 0) obj.WielderId = r.ReadUInt32();
        }
        catch (EndOfStreamException)
        {
            // A trimmed header: the fixed part is enough to show the object.
        }
    }

    /// <summary>SetState (0xF74B): guid, physics state, instance sequence, state sequence.</summary>
    public static (uint Guid, PhysicsState State, ushort Instance, ushort StateSequence) ReadSetState(GameMessage m)
    {
        var r = m.Reader();
        uint guid = r.ReadUInt32();
        var state = (PhysicsState)r.ReadUInt32();
        return (guid, state, r.ReadUInt16(), r.ReadUInt16());
    }

    /// <summary>PublicUpdatePropertyBool (0x02D2): sequence byte, guid, property id, value (0 or 1).</summary>
    public static (uint Guid, uint Property, bool Value) ReadPublicUpdatePropertyBool(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        uint guid = r.ReadUInt32();
        uint property = r.ReadUInt32();
        return (guid, property, r.ReadUInt32() != 0);
    }

    /// <summary>PropertyString key of an object's name.</summary>
    public const uint PropertyStringName = 1;

    /// <summary>
    /// PublicUpdatePropertyString (0x02D6): sequence byte, property id and guid, alignment, value.
    /// Whichever of the two is a guid is taken as one, as the other property updates send it first.
    /// </summary>
    public static (uint Guid, uint Property, string Value) ReadPublicUpdatePropertyString(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        uint a = r.ReadUInt32(), b = r.ReadUInt32();
        r.Align();
        string value = r.ReadString16L();
        return a > 0xFFFF ? (a, b, value) : (b, a, value);
    }

    /// <summary>ObjDescEvent (0xF625): guid, model data, then instance and visual-desc sequences.</summary>
    public static (uint Guid, ObjDesc Appearance) ReadObjDescEvent(GameMessage m)
    {
        var r = m.Reader();
        uint guid = r.ReadUInt32();
        return (guid, ObjDesc.Read(ref r));
    }

    private static void ReadPhysics(ref PacketReader r, WorldObject obj)
    {
        var flags = (PhysicsFlags)r.ReadUInt32();
        obj.PhysicsState = (PhysicsState)r.ReadUInt32();

        if ((flags & PhysicsFlags.Movement) != 0)
        {
            int length = (int)r.ReadUInt32();
            if (length > 0) { r.Skip(length); r.ReadUInt32(); } // movement data, then "is autonomous"
        }
        else if ((flags & PhysicsFlags.AnimationFrame) != 0)
        {
            obj.PlacementId = r.ReadUInt32();
        }

        if ((flags & PhysicsFlags.Position) != 0) obj.Position = ReadFullPosition(ref r);
        if ((flags & PhysicsFlags.MTable) != 0) obj.MotionTableId = r.ReadUInt32();
        if ((flags & PhysicsFlags.STable) != 0) obj.SoundTableId = r.ReadUInt32();
        if ((flags & PhysicsFlags.PeTable) != 0) obj.PhysicsScriptTableId = r.ReadUInt32();
        if ((flags & PhysicsFlags.CSetup) != 0) obj.SetupId = r.ReadUInt32();
        if ((flags & PhysicsFlags.Parent) != 0) { obj.WielderId = r.ReadUInt32(); obj.ParentLocation = r.ReadUInt32(); }
        if ((flags & PhysicsFlags.Children) != 0)
        {
            int count = r.ReadInt32();
            r.Skip(count * 8);
        }
        if ((flags & PhysicsFlags.ObjScale) != 0) obj.Scale = r.ReadSingle();
        if ((flags & PhysicsFlags.Friction) != 0) r.ReadSingle();
        if ((flags & PhysicsFlags.Elasticity) != 0) r.ReadSingle();
        if ((flags & PhysicsFlags.Translucency) != 0) obj.Translucency = r.ReadSingle();
        if ((flags & PhysicsFlags.Velocity) != 0) obj.Velocity = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        if ((flags & PhysicsFlags.Acceleration) != 0) r.Skip(12);
        if ((flags & PhysicsFlags.Omega) != 0) obj.Omega = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        if ((flags & PhysicsFlags.DefaultScript) != 0) obj.DefaultScriptType = r.ReadUInt32();
        if ((flags & PhysicsFlags.DefaultScriptIntensity) != 0) obj.DefaultScriptIntensity = r.ReadSingle();

        r.Skip(9 * 2); // nine ushort sequence stamps
        r.Align();
    }

    private static Position ReadFullPosition(ref PacketReader r)
    {
        uint cell = r.ReadUInt32();
        var origin = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        float w = r.ReadSingle(), x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        return new Position(cell, origin, new Quaternion(x, y, z, w));
    }

    /// <summary>Which of a character's kept positions is the corpse of the last death outdoors (PositionType).</summary>
    public const uint LastOutsideDeath = 14;

    /// <summary>One of the positions the server keeps for the character: which, then where.</summary>
    public static (uint Which, Position At) ReadKeptPosition(ref PacketReader r) => (r.ReadUInt32(), ReadFullPosition(ref r));

    /// <summary>UpdatePosition (0xF748): guid, then a position whose zero quaternion parts are omitted.</summary>
    public static (uint Guid, Position Position) ReadUpdatePosition(GameMessage m) => ReadUpdatePositionAndVelocity(m) is var (g, p, _) ? (g, p) : default;

    /// <summary>UpdatePosition (0xF748) with its velocity (zero when the message carries none).</summary>
    public static (uint Guid, Position Position, Vector3 Velocity) ReadUpdatePositionAndVelocity(GameMessage m)
    {
        var r = m.Reader();
        uint guid = r.ReadUInt32();
        var flags = (PositionFlags)r.ReadUInt32();
        uint cell = r.ReadUInt32();
        var origin = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        float w = (flags & PositionFlags.NoW) == 0 ? r.ReadSingle() : 0;
        float x = (flags & PositionFlags.NoX) == 0 ? r.ReadSingle() : 0;
        float y = (flags & PositionFlags.NoY) == 0 ? r.ReadSingle() : 0;
        float z = (flags & PositionFlags.NoZ) == 0 ? r.ReadSingle() : 0;
        var velocity = (flags & PositionFlags.HasVelocity) != 0 ? new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()) : Vector3.Zero;
        return (guid, new Position(cell, origin, new Quaternion(x, y, z, w)), velocity);
    }

    public static uint ReadObjectDelete(GameMessage m) => m.Reader().ReadUInt32();

    /// <summary>ParentEvent (0xF749): holder guid, item guid, parent location, placement, then two sequences.</summary>
    public static (uint Parent, uint Child, uint Location, uint Placement) ReadParentEvent(GameMessage m)
    {
        var r = m.Reader();
        return (r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
    }

    /// <summary>PickupEvent (0xF74A): the item taken out of the world or out of a hand, then two sequences.</summary>
    public static uint ReadPickupEvent(GameMessage m) => m.Reader().ReadUInt32();

    /// <summary>PlayScriptId (0xF754): guid, physics script id (0x33…).</summary>
    public static (uint Guid, uint ScriptId) ReadPlayScriptId(GameMessage m)
    {
        var r = m.Reader();
        return (r.ReadUInt32(), r.ReadUInt32());
    }

    /// <summary>PlayEffect (0xF755): guid, script type (PlayScript enum), speed/intensity.</summary>
    public static (uint Guid, uint ScriptType, float Intensity) ReadPlayEffect(GameMessage m)
    {
        var r = m.Reader();
        return (r.ReadUInt32(), r.ReadUInt32(), r.ReadSingle());
    }

    /// <summary>PrivateUpdateVital (0x02E7): sequence byte, vital id, ranks, start, xp, current.</summary>
    public static (int Index, uint Ranks, uint Current) ReadUpdateVital(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        uint vital = r.ReadUInt32();
        uint ranks = r.ReadUInt32(), start = r.ReadUInt32();
        r.ReadUInt32();
        return (VitalIndex(vital), ranks + start, r.ReadUInt32());
    }

    /// <summary>PrivateUpdateAttribute2ndLevel (0x02E9): sequence byte, vital id, current.</summary>
    public static (int Index, uint Current) ReadUpdateVitalCurrent(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        uint vital = r.ReadUInt32();
        return (VitalIndex(vital), r.ReadUInt32());
    }

    /// <summary>Maps the vital ids (1/2 health, 3/4 stamina, 5/6 mana) to 0, 1, 2; -1 if unknown.</summary>
    private static int VitalIndex(uint vital) => vital is >= 1 and <= 6 ? (int)(vital - 1) / 2 : -1;

    /// <summary>
    /// Reads the parts of PlayerDescription the HUD needs: name and level from the property
    /// tables, then the six attributes and three vitals. Everything after that is skipped.
    /// </summary>
    public static void ReadPlayerDescription(ref PacketReader r, CharacterSheet sheet)
    {
        const uint Int32 = 0x1, Bool = 0x2, Double = 0x4, Did = 0x8, Str = 0x10, Pos = 0x20, Iid = 0x40, Int64 = 0x80;
        const uint PropertyLevel = 25, PropertyName = 1, PropertyHeritage = 188;

        uint tables = r.ReadUInt32();
        r.ReadUInt32(); // weenie type

        if ((tables & Int32) != 0)
            foreach (var _ in Table(ref r))
            {
                uint key = r.ReadUInt32();
                int value = r.ReadInt32();
                if (key == PropertyLevel) sheet.Level = value;
                else if (key == PropertyHeritage) sheet.Heritage = value;
            }
        if ((tables & Int64) != 0) SkipTable(ref r, 12);
        if ((tables & Bool) != 0) SkipTable(ref r, 8);
        if ((tables & Double) != 0) SkipTable(ref r, 12);
        if ((tables & Str) != 0)
            foreach (var _ in Table(ref r))
            {
                uint key = r.ReadUInt32();
                string value = r.ReadString16L();
                if (key == PropertyName) sheet.Name = value;
            }
        if ((tables & Did) != 0) SkipTable(ref r, 8);
        if ((tables & Iid) != 0) SkipTable(ref r, 8);
        if ((tables & Pos) != 0) SkipTable(ref r, 4 + 32);

        uint vectors = r.ReadUInt32();
        r.ReadUInt32(); // has health
        if ((vectors & 0x1) == 0) return;

        uint attributes = r.ReadUInt32();
        uint Attribute(ref PacketReader rr) { uint ranks = rr.ReadUInt32(), start = rr.ReadUInt32(); rr.ReadUInt32(); return ranks + start; }
        if ((attributes & 0x01) != 0) sheet.Strength = Attribute(ref r);
        if ((attributes & 0x02) != 0) sheet.Endurance = Attribute(ref r);
        if ((attributes & 0x04) != 0) sheet.Quickness = Attribute(ref r);
        if ((attributes & 0x08) != 0) sheet.Coordination = Attribute(ref r);
        if ((attributes & 0x10) != 0) sheet.Focus = Attribute(ref r);
        if ((attributes & 0x20) != 0) sheet.Self = Attribute(ref r);
        for (int i = 0; i < 3; i++)
        {
            if ((attributes & (0x40u << i)) == 0) continue;
            sheet.VitalRanks[i] = Attribute(ref r);
            sheet.VitalCurrent[i] = r.ReadUInt32();
        }
    }

    /// <summary>A packable hash table: ushort count, ushort bucket count, then the entries.</summary>
    private static IEnumerable<int> Table(ref PacketReader r)
    {
        int count = r.ReadUInt16();
        r.ReadUInt16();
        return Enumerable.Range(0, count);
    }

    private static void SkipTable(ref PacketReader r, int entrySize)
    {
        int count = r.ReadUInt16();
        r.ReadUInt16();
        r.Skip(count * entrySize);
    }
}
