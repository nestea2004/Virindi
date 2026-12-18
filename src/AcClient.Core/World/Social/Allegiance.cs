using AcClient.Core.Net;

namespace AcClient.Core.World.Social;

/// <summary>One person in an allegiance as AllegianceUpdate describes them.</summary>
public sealed record AllegianceMember(
    uint Guid, string Name, uint Level, uint Rank, byte Gender, byte Heritage,
    uint Loyalty, uint Leadership, bool Online, uint XpCached, uint XpTithed);

/// <summary>
/// The player's place in an allegiance (AllegianceUpdate, event 0x0020): its name, the player's
/// rank, the monarch, the player's patron and direct vassals, and the member counts.
/// <see cref="None"/> when the player is not sworn to anyone and has no vassals.
/// </summary>
public sealed record Allegiance(
    string Name, uint Rank, uint TotalMembers, uint Followers,
    AllegianceMember? Monarch, AllegianceMember? Patron, AllegianceMember? Self, IReadOnlyList<AllegianceMember> Vassals)
{
    public const uint UpdateEvent = 0x0020;

    public static Allegiance None { get; } = new("", 0, 0, 0, null, null, null, Array.Empty<AllegianceMember>());

    public bool IsMember => Monarch is not null;

    public bool IsMonarch => Monarch is not null && Self is not null && Monarch.Guid == Self.Guid;

    /// <summary>
    /// True when the monarch has named the allegiance. ACE sends the monarch's own name when no
    /// name is set, so a name equal to the monarch's does not count.
    /// </summary>
    public bool HasName => Name != "" && !string.Equals(Name, Monarch?.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the event body. ACE writes the monarch on its own, then (parent guid, member) records:
    /// the patron (parent = monarch), the player (parent = patron), then the player's vassals
    /// (parent = player). <paramref name="player"/> picks the player out when they are the monarch.
    /// </summary>
    public static Allegiance Read(ref PacketReader r, uint player)
    {
        uint rank = r.ReadUInt32();
        uint totalMembers = r.ReadUInt32(), followers = r.ReadUInt32();
        int records = r.ReadUInt16();
        r.ReadUInt16(); // version
        int officers = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        for (int i = 0; i < officers; i++) { r.ReadUInt32(); r.ReadUInt32(); }
        int titles = r.ReadInt32();
        for (int i = 0; i < titles; i++) r.ReadString16L();
        for (int i = 0; i < 4; i++) r.ReadUInt32(); // broadcast times and counts
        r.ReadString16L(); // message of the day
        r.ReadString16L(); // set by
        r.ReadUInt32(); // chat room
        r.ReadUInt32(); // bind point: cell, position, rotation
        for (int i = 0; i < 7; i++) r.ReadSingle();
        string name = r.ReadString16L();
        r.ReadUInt32(); r.ReadUInt32(); r.ReadInt32(); // name set time, locked, approved vassal
        if (records == 0) return None with { Rank = rank };

        var monarch = ReadMember(ref r);
        var list = new List<(uint Parent, AllegianceMember Member)>();
        for (int i = 1; i < records; i++)
        {
            uint parent = r.ReadUInt32();
            list.Add((parent, ReadMember(ref r)));
        }
        AllegianceMember? self = monarch.Guid == player ? monarch : list.FirstOrDefault(m => m.Member.Guid == player).Member;
        AllegianceMember? patron = null;
        if (self is not null && self != monarch)
        {
            uint parentOfSelf = list.First(m => m.Member.Guid == self.Guid).Parent;
            patron = parentOfSelf == monarch.Guid ? monarch : list.FirstOrDefault(m => m.Member.Guid == parentOfSelf).Member;
        }
        var vassals = self is null ? new List<AllegianceMember>() : list.Where(m => m.Parent == self.Guid && m.Member.Guid != self.Guid).Select(m => m.Member).ToList();
        return new Allegiance(name, rank, totalMembers, followers, monarch, patron, self, vassals);
    }

    /// <summary>AllegianceData: guid, cached and tithed xp, flags, gender, heritage, rank, [level], loyalty, leadership, [times], name.</summary>
    private static AllegianceMember ReadMember(ref PacketReader r)
    {
        uint guid = r.ReadUInt32();
        uint cached = r.ReadUInt32(), tithed = r.ReadUInt32();
        uint flags = r.ReadUInt32();
        byte gender = r.ReadByte(), heritage = r.ReadByte();
        uint rank = r.ReadUInt16();
        uint level = (flags & 0x8) != 0 ? r.ReadUInt32() : 0;
        uint loyalty = r.ReadUInt16(), leadership = r.ReadUInt16();
        if ((flags & 0x4) != 0) { r.ReadUInt32(); r.ReadUInt32(); }
        else r.ReadUInt64();
        string name = r.ReadString16L();
        return new AllegianceMember(guid, name, level, rank, gender, heritage, loyalty, leadership, (flags & 0x1) != 0, cached, tithed);
    }
}

/// <summary>
/// The player's collected character titles (CharacterTitle, event 0x0029, at login) and the one
/// shown with their name. UpdateTitle (0x002B) adds one and may make it the shown one.
/// </summary>
public sealed record TitleList(uint Display, IReadOnlyList<uint> Owned)
{
    public const uint ListEvent = 0x0029;
    public const uint UpdateEvent = 0x002B;

    public static TitleList None { get; } = new(0, Array.Empty<uint>());

    /// <summary>CharacterTitle: a 1, the shown title, a count, then the title ids.</summary>
    public static TitleList Read(ref PacketReader r)
    {
        r.ReadUInt32();
        uint display = r.ReadUInt32();
        int count = r.ReadInt32();
        var owned = new List<uint>(count);
        for (int i = 0; i < count; i++) owned.Add(r.ReadUInt32());
        return new TitleList(display, owned);
    }

    /// <summary>UpdateTitle: the title, then whether it is now shown.</summary>
    public TitleList With(ref PacketReader r)
    {
        uint title = r.ReadUInt32();
        bool show = r.ReadUInt32() != 0;
        var owned = Owned.Contains(title) ? Owned : [.. Owned, title];
        return new TitleList(show ? title : Display, owned);
    }
}
