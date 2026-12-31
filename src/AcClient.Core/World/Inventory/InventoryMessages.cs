using System.Buffers.Binary;
using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Inventory;

/// <summary>An entry of a container's contents list: the item and how it is filed.</summary>
public readonly record struct ContentEntry(uint Guid, ContainerType Type);

/// <summary>An equipped item as PlayerDescription lists it.</summary>
public readonly record struct EquippedEntry(uint Guid, EquipMask Location, uint Priority);

/// <summary>The player's carried and worn items, from the end of PlayerDescription.</summary>
public sealed record InventoryList(IReadOnlyList<ContentEntry> Contents, IReadOnlyList<EquippedEntry> Equipped);

/// <summary>
/// Parsers for the server's inventory messages and builders for the client's inventory actions.
/// Game-event parsers take the reader positioned just after the event header.
/// </summary>
public static class InventoryMessages
{
    // ------------------------------------------------------------------ server → client

    /// <summary>ViewContents (event 0x0196): container guid, count, then (guid, container type) pairs.</summary>
    public static (uint Container, List<ContentEntry> Items) ReadViewContents(ref PacketReader r)
    {
        uint container = r.ReadUInt32();
        int count = r.ReadInt32();
        var items = new List<ContentEntry>(Math.Clamp(count, 0, 256));
        for (int i = 0; i < count; i++) items.Add(new ContentEntry(r.ReadUInt32(), (ContainerType)r.ReadUInt32()));
        return (container, items);
    }

    /// <summary>InventoryPutObjInContainer (event 0x0022): item, container, placement slot, container type.</summary>
    public static (uint Item, uint Container, int Placement, ContainerType Type) ReadPutObjInContainer(ref PacketReader r) =>
        (r.ReadUInt32(), r.ReadUInt32(), r.ReadInt32(), (ContainerType)r.ReadUInt32());

    /// <summary>WieldObject (event 0x0023): item and the slot(s) it now occupies.</summary>
    public static (uint Item, EquipMask Location) ReadWieldObject(ref PacketReader r) =>
        (r.ReadUInt32(), (EquipMask)r.ReadUInt32());

    /// <summary>InventoryPutObjectIn3D (event 0x019A) and CloseGroundContainer (event 0x0052): one guid.</summary>
    public static uint ReadGuid(ref PacketReader r) => r.ReadUInt32();

    /// <summary>InventoryServerSaveFailed (event 0x00A0): the item whose move was refused, and why.</summary>
    public static (uint Item, uint Error) ReadServerSaveFailed(ref PacketReader r) => (r.ReadUInt32(), r.ReadUInt32());

    /// <summary>InventoryRemoveObject (0x0024): the item that is no longer ours to see.</summary>
    public static uint ReadInventoryRemoveObject(GameMessage m) => m.Reader().ReadUInt32();

    /// <summary>SetStackSize (0x0197): sequence byte, item, new stack size, new total value.</summary>
    public static (uint Item, int StackSize, int Value) ReadSetStackSize(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return (r.ReadUInt32(), r.ReadInt32(), r.ReadInt32());
    }

    /// <summary>PublicUpdatePropertyInt (0x02CE): sequence byte, object, property id, value.</summary>
    public static (uint Guid, uint Property, int Value) ReadPublicUpdatePropertyInt(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return (r.ReadUInt32(), r.ReadUInt32(), r.ReadInt32());
    }

    /// <summary>PublicUpdateInstanceId (0x02DA): sequence byte, object, property id (2 container, 3 wielder), guid.</summary>
    public static (uint Guid, uint Property, uint Value) ReadPublicUpdateInstanceId(GameMessage m)
    {
        var r = m.Reader();
        r.ReadByte();
        return (r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
    }

    /// <summary>PropertyInstanceId keys that move items.</summary>
    public const uint PropertyContainer = 2, PropertyWielder = 3, PropertyMonarch = 26, PropertyHouseOwner = 32;

    /// <summary>PropertyInt keys the inventory follows.</summary>
    public const uint PropertyEncumbrance = 5, PropertyCurrentWieldedLocation = 10, PropertyStackSize = 12,
        PropertyUiEffects = 18, PropertyValue = 19, PropertyStructure = 92;

    /// <summary>
    /// The inventory and equipment lists that close a PlayerDescription:
    /// <c>count, (guid, container type)×count, count, (guid, location, priority)×count</c>.
    /// They follow the character options, whose last part (gameplay options) is an opaque blob,
    /// so they are found from the end of the message: the layout must fill the tail exactly and
    /// every entry must look like an item. Returns null when no layout fits.
    /// </summary>
    public static InventoryList? ReadPlayerDescriptionInventory(ReadOnlySpan<byte> message)
    {
        const int MaxEquipped = 64, MaxContents = 256;
        int end = message.Length;
        for (int equipped = 0; equipped <= MaxEquipped; equipped++)
        {
            int equipStart = end - 4 - 12 * equipped;
            if (equipStart < 4) break;
            if (U32(message, equipStart) != equipped || !EquippedLooksValid(message, equipStart + 4, equipped)) continue;

            for (int contents = 0; contents <= MaxContents; contents++)
            {
                int contentStart = equipStart - 4 - 8 * contents;
                if (contentStart < 0) break;
                if (U32(message, contentStart) != contents || !ContentsLookValid(message, contentStart + 4, contents)) continue;

                var items = new List<ContentEntry>(contents);
                for (int i = 0; i < contents; i++)
                    items.Add(new ContentEntry(U32(message, contentStart + 4 + 8 * i), (ContainerType)U32(message, contentStart + 8 + 8 * i)));
                var worn = new List<EquippedEntry>(equipped);
                for (int i = 0; i < equipped; i++)
                {
                    int at = equipStart + 4 + 12 * i;
                    worn.Add(new EquippedEntry(U32(message, at), (EquipMask)U32(message, at + 4), U32(message, at + 8)));
                }
                return new InventoryList(items, worn);
            }
        }
        return null;
    }

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    /// <summary>Item guids are dynamic ids, well above the player range's start.</summary>
    private static bool LooksLikeGuid(uint guid) => guid >= 0x50000000 && guid != 0xFFFFFFFF;

    private static bool EquippedLooksValid(ReadOnlySpan<byte> data, int start, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int at = start + 12 * i;
            if (!LooksLikeGuid(U32(data, at)) || U32(data, at + 4) is 0 or >= 0x80000000) return false;
        }
        return true;
    }

    private static bool ContentsLookValid(ReadOnlySpan<byte> data, int start, int count)
    {
        for (int i = 0; i < count; i++)
            if (!LooksLikeGuid(U32(data, start + 8 * i)) || U32(data, start + 8 * i + 4) > 2) return false;
        return true;
    }

    // ------------------------------------------------------------------ client → server

    /// <summary>Moves an item into a container (a pack, the main pack = the player, or a ground container) at a slot.</summary>
    public static GameMessage PutItemInContainer(uint sequence, uint item, uint container, int placement) =>
        ClientMessages.GameAction(sequence, GameActionType.PutItemInContainer, w => w.Write(item).Write(container).Write(placement));

    /// <summary>Wields or wears an item in the given slot(s).</summary>
    public static GameMessage GetAndWieldItem(uint sequence, uint item, EquipMask location) =>
        ClientMessages.GameAction(sequence, GameActionType.GetAndWieldItem, w => w.Write(item).Write((uint)location));

    /// <summary>Drops an item on the ground at the player's feet.</summary>
    public static GameMessage DropItem(uint sequence, uint item) =>
        ClientMessages.GameAction(sequence, GameActionType.DropItem, w => w.Write(item));

    /// <summary>Offers <paramref name="amount"/> of an item to a player or NPC (who may accept attuned items, like an Academy token).</summary>
    public static GameMessage GiveObject(uint sequence, uint target, uint item, int amount) =>
        ClientMessages.GameAction(sequence, GameActionType.GiveObjectRequest, w => w.Write(target).Write(item).Write(amount));

    public static GameMessage Use(uint sequence, uint item) =>
        ClientMessages.GameAction(sequence, GameActionType.Use, w => w.Write(item));

    /// <summary>Uses one thing on another (a key on a door, a kit on yourself).</summary>
    public static GameMessage UseWithTarget(uint sequence, uint source, uint target) =>
        ClientMessages.GameAction(sequence, GameActionType.UseWithTarget, w => w.Write(source).Write(target));

    /// <summary>Moves <paramref name="amount"/> of one stack onto another of the same kind.</summary>
    public static GameMessage StackableMerge(uint sequence, uint from, uint to, int amount) =>
        ClientMessages.GameAction(sequence, GameActionType.StackableMerge, w => w.Write(from).Write(to).Write(amount));

    /// <summary>Splits <paramref name="amount"/> off a stack into a container slot.</summary>
    public static GameMessage StackableSplitToContainer(uint sequence, uint stack, uint container, int placement, int amount) =>
        ClientMessages.GameAction(sequence, GameActionType.StackableSplitToContainer, w => w.Write(stack).Write(container).Write(placement).Write(amount));

    /// <summary>Splits <paramref name="amount"/> off a stack onto the ground.</summary>
    public static GameMessage StackableSplitTo3D(uint sequence, uint stack, int amount) =>
        ClientMessages.GameAction(sequence, GameActionType.StackableSplitTo3D, w => w.Write(stack).Write(amount));

    /// <summary>Splits <paramref name="amount"/> off a stack straight into an equipment slot (ammunition).</summary>
    public static GameMessage StackableSplitToWield(uint sequence, uint stack, EquipMask location, int amount) =>
        ClientMessages.GameAction(sequence, GameActionType.StackableSplitToWield, w => w.Write(stack).Write((uint)location).Write(amount));

    /// <summary>Tells the server the client closed a ground container (chest, corpse).</summary>
    public static GameMessage NoLongerViewingContents(uint sequence, uint container) =>
        ClientMessages.GameAction(sequence, GameActionType.NoLongerViewingContents, w => w.Write(container));
}
