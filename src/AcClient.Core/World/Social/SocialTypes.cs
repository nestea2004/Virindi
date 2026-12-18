namespace AcClient.Core.World.Social;

/// <summary>
/// The group chat channels of ChatChannel (0x0147, client and server). They are flags on the wire,
/// though a message names exactly one.
/// </summary>
public enum GroupChannel : uint
{
    Fellowship  = 0x00000800,
    Vassals     = 0x00001000,
    Patron      = 0x00002000,
    Monarch     = 0x00004000,
    CoVassals   = 0x01000000,
    Allegiance  = 0x02000000,
}

/// <summary>
/// TurbineChat room types (ChatType): which kind of room a TurbineChat message is for. The default
/// room ids equal these values (ACE's fixed ids); the allegiance and society rooms get their own ids
/// from SetTurbineChatChannels.
/// </summary>
public enum TurbineRoom : uint
{
    None = 0,
    Allegiance = 1,
    General = 2,
    Trade = 3,
    Lfg = 4,
    Roleplay = 5,
    Society = 6,
    SocietyCelestialHand = 7,
    SocietyEldrytchWeb = 8,
    SocietyRadiantBlood = 9,
    Olthoi = 10,
}

/// <summary>The room ids the server assigned at login (SetTurbineChatChannels, event 0x0295).</summary>
public sealed record TurbineChannels(
    uint Allegiance, uint General, uint Trade, uint Lfg, uint Roleplay, uint Olthoi,
    uint Society, uint SocietyCelestialHand, uint SocietyEldrytchWeb, uint SocietyRadiantBlood)
{
    /// <summary>ACE's fixed ids, used until the server says otherwise. No allegiance or society room.</summary>
    public static TurbineChannels Default { get; } = new(0, 2, 3, 4, 5, 10, 0, 7, 8, 9);

    /// <summary>The room id to send to for a kind of room; 0 when the player has no such room.</summary>
    public uint IdOf(TurbineRoom room) => room switch
    {
        TurbineRoom.Allegiance => Allegiance,
        TurbineRoom.General => General,
        TurbineRoom.Trade => Trade,
        TurbineRoom.Lfg => Lfg,
        TurbineRoom.Roleplay => Roleplay,
        TurbineRoom.Olthoi => Olthoi,
        TurbineRoom.Society => Society,
        TurbineRoom.SocietyCelestialHand => SocietyCelestialHand,
        TurbineRoom.SocietyEldrytchWeb => SocietyEldrytchWeb,
        TurbineRoom.SocietyRadiantBlood => SocietyRadiantBlood,
        _ => 0,
    };

    /// <summary>What a room id is, for labelling incoming lines.</summary>
    public TurbineRoom RoomOf(uint id)
    {
        if (id == 0) return TurbineRoom.None;
        if (id == General) return TurbineRoom.General;
        if (id == Trade) return TurbineRoom.Trade;
        if (id == Lfg) return TurbineRoom.Lfg;
        if (id == Roleplay) return TurbineRoom.Roleplay;
        if (id == Olthoi) return TurbineRoom.Olthoi;
        if (id == Allegiance) return TurbineRoom.Allegiance;
        if (id == Society || id == SocietyCelestialHand || id == SocietyEldrytchWeb || id == SocietyRadiantBlood) return TurbineRoom.Society;
        // ACE gives each allegiance its own room id above the fixed ones.
        return id > 10 || id == 1 ? TurbineRoom.Allegiance : TurbineRoom.None;
    }

    public static string NameOf(TurbineRoom room) => room switch
    {
        TurbineRoom.Allegiance => "Allegiance",
        TurbineRoom.General => "General",
        TurbineRoom.Trade => "Trade",
        TurbineRoom.Lfg => "LFG",
        TurbineRoom.Roleplay => "Roleplay",
        TurbineRoom.Olthoi => "Olthoi",
        TurbineRoom.Society or TurbineRoom.SocietyCelestialHand or TurbineRoom.SocietyEldrytchWeb
            or TurbineRoom.SocietyRadiantBlood => "Society",
        _ => "Chat",
    };
}

/// <summary>One member of a fellowship, with vitals as the server last reported them.</summary>
public sealed record Fellow(uint Guid, string Name, uint Level, Vital Health, Vital Stamina, Vital Mana, bool ShareLoot);

/// <summary>A snapshot of the player's fellowship. Members are kept in the order the server listed them.</summary>
public sealed record Fellowship(string Name, uint Leader, bool ShareXp, bool EvenShare, bool Open, bool Locked, IReadOnlyList<Fellow> Members)
{
    public Fellow? Find(uint guid) => Members.FirstOrDefault(m => m.Guid == guid);

    public Fellow? Find(string name) =>
        Members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A copy with <paramref name="fellow"/> added, or replacing the member with its guid.</summary>
    public Fellowship With(Fellow fellow)
    {
        var members = Members.ToList();
        int i = members.FindIndex(m => m.Guid == fellow.Guid);
        if (i >= 0) members[i] = fellow;
        else members.Add(fellow);
        return this with { Members = members };
    }

    public Fellowship Without(uint guid) => this with { Members = Members.Where(m => m.Guid != guid).ToList() };
}

/// <summary>What changed in a FriendsListUpdate (event 0x0021).</summary>
public enum FriendsUpdate : uint
{
    FullList = 0,
    Added = 1,
    Removed = 2,
    StatusChanged = 4,
}

public sealed record Friend(uint Guid, string Name, bool Online);
