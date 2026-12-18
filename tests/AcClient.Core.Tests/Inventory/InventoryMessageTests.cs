using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Inventory;

/// <summary>Hand-built server payloads for the inventory messages, laid out as ACE writes them.</summary>
public class InventoryMessageTests
{
    public const uint Player = 0x50000001;

    /// <summary>A packed dword as ACE writes it; ids of a known type are sent minus the type.</summary>
    internal static void Packed(PacketWriter w, uint value, uint knownType = 0)
    {
        if (knownType != 0 && (value & knownType) != 0) value -= knownType;
        if (value <= 0x7FFF) w.Write((ushort)value);
        else w.Write((ushort)((value >> 16) | 0x8000)).Write((ushort)value);
    }

    /// <summary>ObjectCreate start: guid, empty model data, empty physics, nine timestamps, aligned.</summary>
    internal static PacketWriter ObjectCreateStart(uint guid)
    {
        var w = new PacketWriter();
        w.Write(guid);
        w.Write((byte)0x11).Write((byte)0).Write((byte)0).Write((byte)0);
        w.Write(0u).Write(0u); // physics flags, state
        for (int i = 0; i < 9; i++) w.Write((ushort)i);
        w.Align();
        return w;
    }

    /// <summary>A pack item: name, icon, container, burden, value; no other optional fields.</summary>
    internal static GameMessage SimpleItem(uint guid, string name, uint container, ItemType type = ItemType.Misc,
        uint icon = 0x06001234, int value = 10, ushort burden = 5, ushort? stack = null)
    {
        const uint flags = 0x8 | 0x4000 | 0x200000 | 0x1000 | 0x2000; // value, container, burden, stack, max stack
        var w = ObjectCreateStart(guid);
        w.Write(stack is null ? flags & ~0x3000u : flags).WriteString16L(name);
        Packed(w, 0x1234);
        Packed(w, icon, 0x06000000);
        w.Write((uint)type).Write(0u).Align();
        w.Write(value);
        if (stack is { } s) w.Write(s).Write((ushort)100);
        w.Write(container);
        w.Write(burden);
        w.Align();
        return new GameMessage(Opcode.ObjectCreate, w.ToArray());
    }

    [Fact]
    public void Weenie_header_reads_every_optional_field_in_wire_order()
    {
        var w = ObjectCreateStart(0x80000010);
        w.Write(0xFFFFFFFFu & ~0x06000000u)          // every field but the house ones
         .WriteString16L("Sword");
        Packed(w, 0x5678);                             // weenie class (two ushorts)
        Packed(w, 0x06002345, 0x06000000);              // icon
        w.Write((uint)ItemType.MeleeWeapon);
        w.Write(0x04000000u | 0x10u);                  // description flags: second header, attackable
        w.Align();
        w.Write(0xFu);                                 // flags2: underlay, cooldown, duration, pet owner
        w.WriteString16L("Swords");                    // plural name
        w.Write((byte)24).Write((byte)7);              // items / containers capacity
        w.Write((ushort)3);                            // ammo type
        w.Write(1500);                                 // value
        w.Write(0x00080008u);                          // useability (contained, target contained)
        w.Write(2.5f);                                 // use radius
        w.Write((uint)ItemType.Creature);              // target type
        w.Write((uint)(UiEffects.Magical | UiEffects.Fire));
        w.Write((byte)1);                              // combat use
        w.Write((ushort)9).Write((ushort)10);          // structure, max structure
        w.Write((ushort)1).Write((ushort)1);           // stack, max stack
        w.Write(Player);                               // container
        w.Write(0u);                                   // wielder
        w.Write((uint)(EquipMask.MeleeWeapon | EquipMask.Held));
        w.Write(0u);                                   // currently wielded location
        w.Write(0x8u);                                 // priority
        w.Write((byte)4).Write((byte)2);               // radar colour, behaviour
        w.Write((ushort)0x51);                         // physics script
        w.Write(7.5f);                                 // workmanship
        w.Write((ushort)350);                          // burden
        w.Write((ushort)0x0BAD);                       // spell
        w.Write(0x20u);                                // hook item types
        w.Write(0x50000099u);                          // monarch
        w.Write((ushort)2);                            // hook type
        Packed(w, 0x06003456, 0x06000000);              // overlay
        Packed(w, 0x06004567, 0x06000000);              // underlay
        w.Write(0x40u);                                // material
        w.Write(77);                                   // cooldown id
        w.Write(30.0);                                 // cooldown duration
        w.Write(0x50000042u);                          // pet owner
        w.Align();

        var obj = WorldMessages.ReadObjectCreate(new GameMessage(Opcode.ObjectCreate, w.ToArray()));
        var d = obj.Details;

        Assert.Equal("Sword", obj.Name);
        Assert.Equal(ItemType.MeleeWeapon, obj.Type);
        Assert.Equal(0x06002345u, d.IconId);
        Assert.Equal("Swords", d.PluralName);
        Assert.Equal(24, d.ItemsCapacity);
        Assert.Equal(7, d.ContainersCapacity);
        Assert.Equal(1500, d.Value);
        Assert.Equal(0x00080008u, d.Useability);
        Assert.Equal(2.5f, d.UseRadius);
        Assert.Equal(ItemType.Creature, d.TargetType);
        Assert.Equal(UiEffects.Magical | UiEffects.Fire, d.UiEffects);
        Assert.Equal((ushort)9, d.Structure);
        Assert.Equal((ushort)10, d.MaxStructure);
        Assert.Equal(1, d.StackSize);
        Assert.Equal(Player, obj.ContainerId);
        Assert.Equal(EquipMask.MeleeWeapon | EquipMask.Held, d.ValidLocations);
        Assert.Equal(8u, d.Priority);
        Assert.Equal(7.5f, d.Workmanship);
        Assert.Equal(350, d.Burden);
        Assert.Equal((ushort)0x0BAD, d.SpellId);
        Assert.Equal(0x50000099u, d.MonarchId);
        Assert.Equal(0x06003456u, d.IconOverlayId);
        Assert.Equal(0x06004567u, d.IconUnderlayId);
        Assert.Equal(0x40u, d.MaterialType);
        Assert.Equal(77, d.CooldownId);
        Assert.Equal(30.0, d.CooldownDuration);
        Assert.Equal(0x50000042u, d.PetOwner); // the last field: everything before lined up
    }

    [Fact]
    public void Weenie_header_skips_house_restrictions()
    {
        var w = ObjectCreateStart(0x7A9B4001);
        w.Write(0x04000000u | 0x02000000u | 0x00200000u).WriteString16L("Cottage"); // restrictions, owner, burden
        Packed(w, 0x100);
        Packed(w, 0x06001000, 0x06000000);
        w.Write(0u).Write(0u).Align();
        w.Write((ushort)0);                    // burden
        w.Write(0x50000007u);                  // house owner
        w.Write(0x10000002u).Write(1u).Write(0u); // version, open, monarch
        w.Write((ushort)2).Write((ushort)768);
        w.Write(0x50000008u).Write(1u).Write(0x50000009u).Write(0u);
        w.Align();

        var obj = WorldMessages.ReadObjectCreate(new GameMessage(Opcode.ObjectCreate, w.ToArray()));
        Assert.Equal(0x50000007u, obj.Details.HouseOwner);
        Assert.Equal(0, obj.Details.Burden);
    }

    [Fact]
    public void A_short_weenie_header_keeps_what_was_read()
    {
        var w = ObjectCreateStart(0x80000011);
        w.Write(0x8u).WriteString16L("Gem"); // promises a value but ends first
        Packed(w, 0x22);
        Packed(w, 0x06000999, 0x06000000);
        w.Write((uint)ItemType.Gem);

        var obj = WorldMessages.ReadObjectCreate(new GameMessage(Opcode.ObjectCreate, w.ToArray()));
        Assert.Equal("Gem", obj.Name);
        Assert.Equal(0x06000999u, obj.Details.IconId);
        Assert.Null(obj.Details.Value);
    }

    [Fact]
    public void Player_description_inventory_is_found_from_the_end()
    {
        var w = new PacketWriter();
        w.Write(Player).Write(5u).Write((uint)GameEventType.PlayerDescription);
        w.Write(0u).Write(1u).Write(0u).Write(1u);       // no property tables, no vectors
        w.Write(0x00000140u).Write(0x1234u);            // option flags, options 1
        for (int i = 0; i < 8; i++) w.Write(0);         // eight empty spell bars
        w.Write(0u).Write(0u);                          // spellbook filters, options 2
        w.Write(new byte[] { 3, 0, 0, 0, 9, 9, 1, 2, 0, 0, 0, 0, 5 }); // gameplay options: an opaque blob
        w.Write(3u);
        w.Write(0x80000001u).Write(0u);                 // a gem
        w.Write(0x80000002u).Write(0u);                 // a key
        w.Write(0x80000003u).Write(1u);                 // a side pack
        w.Write(2u);
        w.Write(0x80000004u).Write((uint)EquipMask.MeleeWeapon).Write(0u);
        w.Write(0x80000005u).Write((uint)EquipMask.ChestArmor).Write(0x400u);

        var list = InventoryMessages.ReadPlayerDescriptionInventory(w.Span);

        Assert.NotNull(list);
        Assert.Equal(new[] { 0x80000001u, 0x80000002u, 0x80000003u }, list!.Contents.Select(c => c.Guid));
        Assert.Equal(ContainerType.Container, list.Contents[2].Type);
        Assert.Equal(2, list.Equipped.Count);
        Assert.Equal(EquipMask.ChestArmor, list.Equipped[1].Location);
        Assert.Equal(0x400u, list.Equipped[1].Priority);
    }

    [Fact]
    public void Player_description_with_nothing_carried()
    {
        var w = new PacketWriter();
        w.Write(Player).Write(5u).Write(0x13u).Write(0x0BADF00Du).Write(0u).Write(0u);
        var list = InventoryMessages.ReadPlayerDescriptionInventory(w.Span);
        Assert.NotNull(list);
        Assert.Empty(list!.Contents);
        Assert.Empty(list.Equipped);
    }

    [Fact]
    public void Event_parsers_read_ace_layouts()
    {
        var w = new PacketWriter();
        w.Write(0x80000003u).Write(2u).Write(0x80000006u).Write(0u).Write(0x80000007u).Write(2u);
        var r = new PacketReader(w.Span);
        var (container, items) = InventoryMessages.ReadViewContents(ref r);
        Assert.Equal(0x80000003u, container);
        Assert.Equal(new[] { new ContentEntry(0x80000006, ContainerType.NonContainer), new ContentEntry(0x80000007, ContainerType.Foci) }, items);

        w = new PacketWriter().Write(0x80000006u).Write(Player).Write(4).Write(0u);
        r = new PacketReader(w.Span);
        Assert.Equal((0x80000006u, Player, 4, ContainerType.NonContainer), InventoryMessages.ReadPutObjInContainer(ref r));

        w = new PacketWriter().Write(0x80000006u).Write((uint)EquipMask.Shield);
        r = new PacketReader(w.Span);
        Assert.Equal((0x80000006u, EquipMask.Shield), InventoryMessages.ReadWieldObject(ref r));

        var stack = new GameMessage(Opcode.SetStackSize, new PacketWriter().Write((byte)1).Write(0x80000006u).Write(25).Write(250).ToArray());
        Assert.Equal((0x80000006u, 25, 250), InventoryMessages.ReadSetStackSize(stack));

        var iid = new GameMessage(Opcode.PublicUpdateInstanceId, new PacketWriter().Write((byte)1).Write(0x80000006u).Write(2u).Write(Player).ToArray());
        Assert.Equal((0x80000006u, InventoryMessages.PropertyContainer, Player), InventoryMessages.ReadPublicUpdateInstanceId(iid));

        var prop = new GameMessage(Opcode.PublicUpdatePropertyInt, new PacketWriter().Write((byte)1).Write(0x80000006u).Write(12u).Write(7).ToArray());
        Assert.Equal((0x80000006u, InventoryMessages.PropertyStackSize, 7), InventoryMessages.ReadPublicUpdatePropertyInt(prop));
    }

    [Fact]
    public void Client_actions_are_laid_out_as_ace_reads_them()
    {
        static uint[] Words(GameMessage m) =>
            Enumerable.Range(0, m.Payload.Length / 4).Select(i => BitConverter.ToUInt32(m.Payload, i * 4)).ToArray();

        Assert.Equal(new[] { 7u, 0x19u, 0x80000006u, Player, 3u }, Words(InventoryMessages.PutItemInContainer(7, 0x80000006, Player, 3)));
        Assert.Equal(new[] { 7u, 0x1Au, 0x80000006u, 0x200000u }, Words(InventoryMessages.GetAndWieldItem(7, 0x80000006, EquipMask.Shield)));
        Assert.Equal(new[] { 7u, 0x1Bu, 0x80000006u }, Words(InventoryMessages.DropItem(7, 0x80000006)));
        Assert.Equal(new[] { 7u, 0x36u, 0x80000006u }, Words(InventoryMessages.Use(7, 0x80000006)));
        Assert.Equal(new[] { 7u, 0x54u, 1u, 2u, 5u }, Words(InventoryMessages.StackableMerge(7, 1, 2, 5)));
        Assert.Equal(new[] { 7u, 0x55u, 1u, Player, 0u, 5u }, Words(InventoryMessages.StackableSplitToContainer(7, 1, Player, 0, 5)));
        Assert.Equal(new[] { 7u, 0x56u, 1u, 5u }, Words(InventoryMessages.StackableSplitTo3D(7, 1, 5)));
        Assert.Equal(new[] { 7u, 0x195u, 0x80000003u }, Words(InventoryMessages.NoLongerViewingContents(7, 0x80000003)));
        Assert.All(new[] { InventoryMessages.DropItem(7, 1) }, m => Assert.Equal(Opcode.GameAction, m.Opcode));
    }
}
