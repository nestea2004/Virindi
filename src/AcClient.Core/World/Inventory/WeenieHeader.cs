using AcClient.Core.Net;

namespace AcClient.Core.World.Inventory;

/// <summary>
/// Reads the weenie header at the end of CreateObject: flags, name, class, icon, item type and
/// description flags, then every optional field the flags announce, in wire order.
/// </summary>
public static class WeenieHeader
{
    [Flags]
    private enum Flags : uint
    {
        PluralName = 0x1, ItemsCapacity = 0x2, ContainersCapacity = 0x4, Value = 0x8, Usable = 0x10,
        UseRadius = 0x20, Monarch = 0x40, UiEffects = 0x80, AmmoType = 0x100, CombatUse = 0x200,
        Structure = 0x400, MaxStructure = 0x800, StackSize = 0x1000, MaxStackSize = 0x2000,
        Container = 0x4000, Wielder = 0x8000, ValidLocations = 0x10000, CurrentlyWieldedLocation = 0x20000,
        Priority = 0x40000, TargetType = 0x80000, RadarBlipColor = 0x100000, Burden = 0x200000,
        Spell = 0x400000, RadarBehavior = 0x800000, Workmanship = 0x1000000, HouseOwner = 0x2000000,
        HouseRestrictions = 0x4000000, PScript = 0x8000000, HookType = 0x10000000, HookItemTypes = 0x20000000,
        IconOverlay = 0x40000000, MaterialType = 0x80000000,
    }

    [Flags]
    private enum Flags2 : uint
    {
        IconUnderlay = 0x1, Cooldown = 0x2, CooldownDuration = 0x4, PetOwner = 0x8,
    }

    /// <summary>ObjectDescriptionFlags bit announcing the second flags dword.</summary>
    private const uint IncludesSecondHeader = 0x04000000;

    private const uint IconType = 0x06000000;

    /// <summary>
    /// Fills <paramref name="obj"/>'s <see cref="WorldObject.Details"/> (and its container and
    /// wielder) from a weenie header. <paramref name="header"/> starts at the header's flags, on
    /// a 4-byte boundary of the message. A short header keeps the fields read so far.
    /// </summary>
    public static void Read(ReadOnlySpan<byte> header, WorldObject obj)
    {
        var r = new PacketReader(header);
        try { Read(ref r, obj); }
        catch (EndOfStreamException) { }
    }

    /// <summary>
    /// Reads a whole weenie description in place (as in a vendor's ItemProfile list): name,
    /// class and type into <paramref name="obj"/> too, then the trailing 4-byte alignment.
    /// </summary>
    public static void ReadDescription(ref PacketReader r, WorldObject obj)
    {
        Read(ref r, obj);
        r.Align();
    }

    private static void Read(ref PacketReader r, WorldObject obj)
    {
        var d = obj.Details;
        var flags = (Flags)r.ReadUInt32();
        obj.Name = r.ReadString16L();
        obj.WeenieClassId = r.ReadPackedDword();
        d.IconId = r.ReadPackedDword(IconType);
        obj.Type = (ItemType)r.ReadUInt32();
        d.DescriptionFlags = r.ReadUInt32();
        r.Align();
        var flags2 = (d.DescriptionFlags & IncludesSecondHeader) != 0 ? (Flags2)r.ReadUInt32() : 0;

        if (Has(flags, Flags.PluralName)) d.PluralName = r.ReadString16L();
        if (Has(flags, Flags.ItemsCapacity)) d.ItemsCapacity = r.ReadByte();
        if (Has(flags, Flags.ContainersCapacity)) d.ContainersCapacity = r.ReadByte();
        if (Has(flags, Flags.AmmoType)) d.AmmoType = r.ReadUInt16();
        if (Has(flags, Flags.Value)) d.Value = r.ReadInt32();
        if (Has(flags, Flags.Usable)) d.Useability = r.ReadUInt32();
        if (Has(flags, Flags.UseRadius)) d.UseRadius = r.ReadSingle();
        if (Has(flags, Flags.TargetType)) d.TargetType = (ItemType)r.ReadUInt32();
        if (Has(flags, Flags.UiEffects)) d.UiEffects = (UiEffects)r.ReadUInt32();
        if (Has(flags, Flags.CombatUse)) d.CombatUse = (sbyte)r.ReadByte();
        if (Has(flags, Flags.Structure)) d.Structure = r.ReadUInt16();
        if (Has(flags, Flags.MaxStructure)) d.MaxStructure = r.ReadUInt16();
        if (Has(flags, Flags.StackSize)) d.StackSize = r.ReadUInt16();
        if (Has(flags, Flags.MaxStackSize)) d.MaxStackSize = r.ReadUInt16();
        if (Has(flags, Flags.Container)) obj.ContainerId = r.ReadUInt32();
        if (Has(flags, Flags.Wielder)) obj.WielderId = r.ReadUInt32();
        if (Has(flags, Flags.ValidLocations)) d.ValidLocations = (EquipMask)r.ReadUInt32();
        if (Has(flags, Flags.CurrentlyWieldedLocation)) d.CurrentWieldedLocation = (EquipMask)r.ReadUInt32();
        if (Has(flags, Flags.Priority)) d.Priority = r.ReadUInt32();
        if (Has(flags, Flags.RadarBlipColor)) d.RadarBlipColor = r.ReadByte();
        if (Has(flags, Flags.RadarBehavior)) d.RadarBehavior = r.ReadByte();
        if (Has(flags, Flags.PScript)) d.PhysicsScript = r.ReadUInt16();
        if (Has(flags, Flags.Workmanship)) d.Workmanship = r.ReadSingle();
        if (Has(flags, Flags.Burden)) d.Burden = r.ReadUInt16();
        if (Has(flags, Flags.Spell)) d.SpellId = r.ReadUInt16();
        if (Has(flags, Flags.HouseOwner)) d.HouseOwner = r.ReadUInt32();
        if (Has(flags, Flags.HouseRestrictions)) SkipRestrictions(ref r);
        if (Has(flags, Flags.HookItemTypes)) d.HookItemTypes = r.ReadInt32();
        if (Has(flags, Flags.Monarch)) d.MonarchId = r.ReadUInt32();
        if (Has(flags, Flags.HookType)) d.HookType = r.ReadUInt16();
        if (Has(flags, Flags.IconOverlay)) d.IconOverlayId = r.ReadPackedDword(IconType);
        if ((flags2 & Flags2.IconUnderlay) != 0) d.IconUnderlayId = r.ReadPackedDword(IconType);
        if (Has(flags, Flags.MaterialType)) d.MaterialType = r.ReadUInt32();
        if ((flags2 & Flags2.Cooldown) != 0) d.CooldownId = r.ReadInt32();
        if ((flags2 & Flags2.CooldownDuration) != 0) d.CooldownDuration = r.ReadDouble();
        if ((flags2 & Flags2.PetOwner) != 0) d.PetOwner = r.ReadUInt32();
    }

    private static bool Has(Flags flags, Flags bit) => (flags & bit) != 0;

    /// <summary>A house's access list: version, open status, monarch, then a guid → access table.</summary>
    private static void SkipRestrictions(ref PacketReader r)
    {
        r.Skip(12);
        int count = r.ReadUInt16();
        r.ReadUInt16(); // bucket count
        r.Skip(count * 8);
    }
}
