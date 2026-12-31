using AcClient.Core.World.Interaction;

namespace AcClient.Core.World.Map;

/// <summary>What a radar dot stands for; decides its colour and size.</summary>
public enum BlipKind
{
    Item, Player, PlayerKiller, PlayerKillerLite, Admin, Npc, Vendor, Creature, Portal, LifeStone, Door, Corpse,
}

/// <summary>How another player stands to you; decides their mark's shape on the radar.</summary>
public enum BlipBond { None, Allegiance, Fellow, FellowshipLeader }

/// <summary>
/// The server's RadarBlipColor values (weenie header). 0 means "use the default for the object".
/// </summary>
public enum RadarColor : byte
{
    Default = 0, Blue = 1, Gold = 2, White = 3, Purple = 4, Red = 5, Pink = 6, Green = 7, Yellow = 8, Cyan = 9, BrightGreen = 10,
}

/// <summary>The server's word on when an object shows on the radar (weenie header).</summary>
public enum RadarBehavior : byte { Undefined = 0, ShowNever = 1, ShowMovement = 2, ShowAttacking = 3, ShowAlways = 4 }

/// <summary>
/// Classifies objects for the radar and picks the colours AC players know: white players
/// (red player killers, pink PK-lites), yellow NPCs and vendors, orange monsters, purple portals,
/// blue lifestones, grey items and doors.
/// </summary>
public static class RadarBlips
{
    /// <summary>Decides what <paramref name="o"/> is from its description flags and item type.</summary>
    public static BlipKind Classify(WorldObject o)
    {
        var f = o.DescriptionFlags;
        if ((f & ObjectDescriptionFlags.LifeStone) != 0 || (o.Type & ItemType.LifeStone) != 0) return BlipKind.LifeStone;
        if ((f & ObjectDescriptionFlags.Portal) != 0 || (o.Type & ItemType.Portal) != 0) return BlipKind.Portal;
        if ((f & ObjectDescriptionFlags.Corpse) != 0) return BlipKind.Corpse;
        if ((f & ObjectDescriptionFlags.Door) != 0) return BlipKind.Door;
        if (o.IsPlayer || (f & ObjectDescriptionFlags.Player) != 0)
        {
            if ((f & ObjectDescriptionFlags.Admin) != 0) return BlipKind.Admin;
            if ((f & ObjectDescriptionFlags.PlayerKiller) != 0) return BlipKind.PlayerKiller;
            if ((f & ObjectDescriptionFlags.PkLiteStatus) != 0) return BlipKind.PlayerKillerLite;
            return BlipKind.Player;
        }
        if ((f & ObjectDescriptionFlags.Vendor) != 0) return BlipKind.Vendor;
        if (o.IsCreature)
            // A creature you cannot attack is an NPC; when the server sent no flags at all, assume a monster.
            return f != ObjectDescriptionFlags.None && (f & ObjectDescriptionFlags.Attackable) == 0 ? BlipKind.Npc : BlipKind.Creature;
        return BlipKind.Item;
    }

    /// <summary>
    /// How a player stands to you: in your fellowship (which counts first), its leader, or under
    /// the same monarch.
    /// </summary>
    public static BlipBond BondOf(WorldObject o, Social.Fellowship? fellowship, uint yourMonarch)
    {
        if (!o.IsPlayer) return BlipBond.None;
        if (fellowship?.Find(o.Guid) is not null) return fellowship.Leader == o.Guid ? BlipBond.FellowshipLeader : BlipBond.Fellow;
        return yourMonarch != 0 && (o.Details.MonarchId == yourMonarch || o.Guid == yourMonarch) ? BlipBond.Allegiance : BlipBond.None;
    }

    /// <summary>
    /// Whether the radar shows it: what the server marks as never shown is left out, and plain
    /// items (torches, furniture, things on the floor) show only when the server asks for them.
    /// Doors never show.
    /// </summary>
    public static bool IsShown(WorldObject o)
    {
        var show = (RadarBehavior)o.Details.RadarBehavior;
        if (show == RadarBehavior.ShowNever || (o.DescriptionFlags & ObjectDescriptionFlags.UiHidden) != 0) return false;
        var kind = Classify(o);
        if (kind == BlipKind.Door) return false;
        return kind != BlipKind.Item || show != RadarBehavior.Undefined;
    }

    /// <summary>What a kind is called, for the radar's tooltips.</summary>
    public static string NameOf(BlipKind kind) => kind switch
    {
        BlipKind.Player => "Player", BlipKind.PlayerKiller => "Player killer", BlipKind.PlayerKillerLite => "PK-lite player",
        BlipKind.Admin => "Admin", BlipKind.Npc => "NPC", BlipKind.Vendor => "Vendor", BlipKind.Creature => "Monster",
        BlipKind.Portal => "Portal", BlipKind.LifeStone => "Lifestone", BlipKind.Door => "Door", BlipKind.Corpse => "Corpse",
        _ => "Item",
    };

    /// <summary>The conventional colour of a kind, as 0xRRGGBBAA.</summary>
    public static uint ColourOf(BlipKind kind) => kind switch
    {
        BlipKind.Player => 0xFFFFFFFF,
        BlipKind.PlayerKiller => 0xFF3030FF,
        BlipKind.PlayerKillerLite => 0xFF80C0FF,
        BlipKind.Admin => 0x40E0FFFF,
        BlipKind.Npc => 0xFFE040FF,
        BlipKind.Vendor => 0xFFE040FF,
        BlipKind.Creature => 0xFF8C1AFF,
        BlipKind.Portal => 0xC060FFFF,
        BlipKind.LifeStone => 0x3C8CFFFF,
        BlipKind.Door => 0xA08C70D0,
        BlipKind.Corpse => 0x909090D0,
        _ => 0xB4B4B4C0,
    };

    /// <summary>The colour the server asked for, as 0xRRGGBBAA, or null for "default".</summary>
    public static uint? ColourOf(RadarColor colour) => colour switch
    {
        RadarColor.Blue => 0x3C8CFFFF,
        RadarColor.Gold => 0xFFC830FF,
        RadarColor.White => 0xFFFFFFFF,
        RadarColor.Purple => 0xC060FFFF,
        RadarColor.Red => 0xFF3030FF,
        RadarColor.Pink => 0xFF80C0FF,
        RadarColor.Green => 0x40C040FF,
        RadarColor.Yellow => 0xFFE040FF,
        RadarColor.Cyan => 0x40E0FFFF,
        RadarColor.BrightGreen => 0x60FF60FF,
        _ => null,
    };

    /// <summary>Dot radius in pixels at the minimap's normal size.</summary>
    public static float SizeOf(BlipKind kind) => kind switch
    {
        BlipKind.Portal or BlipKind.LifeStone => 4f,
        BlipKind.Player or BlipKind.PlayerKiller or BlipKind.PlayerKillerLite or BlipKind.Admin => 3.5f,
        BlipKind.Npc or BlipKind.Vendor or BlipKind.Creature => 3f,
        _ => 2f,
    };
}
