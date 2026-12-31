using AcClient.Core.Net;

namespace AcClient.Core.World.Social;

/// <summary>One person in an allegiance as AllegianceUpdate describes them.</summary>
public sealed record AllegianceMember(
    uint Guid, string Name, uint Level, uint Rank, byte Gender, byte Heritage,
    uint Loyalty, uint Leadership, bool Online, uint XpCached, uint XpTithed)
{
    /// <summary>The server's own count of the experience passed up, where it is past the message's and the server sent it.</summary>
    public long? WholeXpTithed { get; init; }

    /// <summary>
    /// The experience passed up, "4,294,967,295+" at the most the message holds: servers count on past
    /// it, and only some send that. <paramref name="whole"/>: the server's own count, where known.
    /// </summary>
    public string PassedUp(long? whole = null) => (whole ??= WholeXpTithed) > XpTithed ? $"{whole:N0}" : Count(XpTithed);

    /// <summary>Experience the patron has yet to receive, marked the same.</summary>
    public string Waiting => Count(XpCached);

    private static string Count(uint xp) => xp == uint.MaxValue ? $"{xp:N0}+" : $"{xp:N0}";
}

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

    /// <summary>AllegianceLoginNotification (0x027A): uint player guid, uint 1 logged in / 0 logged out.</summary>
    public const uint LoginNotificationEvent = 0x027A;

    /// <summary>AllegianceInfoResponse: the answer to "@allegiance info name" (<see cref="ReadInfo"/>).</summary>
    public const uint InfoResponseEvent = 0x027C;

    public static Allegiance None { get; } = new("", 0, 0, 0, null, null, null, Array.Empty<AllegianceMember>());

    /// <summary>The message of the day, and who set it ("" when none).</summary>
    public string Motd { get; init; } = "";
    public string MotdSetBy { get; init; } = "";
    /// <summary>Officers by guid: their level, 1 to 3.</summary>
    public IReadOnlyDictionary<uint, uint> Officers { get; init; } = new Dictionary<uint, uint>();
    /// <summary>The monarch's own names for the three officer levels, where set.</summary>
    public IReadOnlyList<string> OfficerTitles { get; init; } = Array.Empty<string>();
    /// <summary>True when the allegiance takes no new vassals (but the approved one).</summary>
    public bool Locked { get; init; }
    /// <summary>The cell of the allegiance hometown, 0 when the monarch hasn't set one.</summary>
    public uint HometownCell { get; init; }

    /// <summary>AC's names for the officer levels, used when the monarch hasn't named them.</summary>
    public static readonly string[] DefaultOfficerTitles = ["Speaker", "Seneschal", "Castellan"];

    /// <summary>The title of officer level <paramref name="level"/> (1 to 3).</summary>
    public string OfficerTitle(uint level)
    {
        if (level is < 1 or > 3) return "Officer";
        int i = (int)level - 1;
        return i < OfficerTitles.Count && OfficerTitles[i].Trim() is { Length: > 0 } custom ? custom : DefaultOfficerTitles[i];
    }

    /// <summary>The officer level of <paramref name="guid"/>, 0 when not an officer.</summary>
    public uint OfficerLevel(uint guid) => Officers.TryGetValue(guid, out uint level) ? level : 0;

    public bool IsMember => Monarch is not null;

    public bool IsMonarch => Monarch is not null && Self is not null && Monarch.Guid == Self.Guid;

    /// <summary>
    /// True when the monarch has named the allegiance. ACE sends the monarch's own name when no
    /// name is set, so a name equal to the monarch's does not count.
    /// </summary>
    public bool HasName => Name != "" && !string.Equals(Name, Monarch?.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every member the update describes, once each: monarch, patron, the player, then the vassals.
    /// ACE's update covers only these, not the whole tree, so "online" counts are of these.
    /// </summary>
    public IReadOnlyList<AllegianceMember> Known
    {
        get
        {
            var list = new List<AllegianceMember>();
            foreach (var m in new[] { Monarch, Patron, Self }.Concat(Vassals))
                if (m is not null && list.All(k => k.Guid != m.Guid)) list.Add(m);
            return list;
        }
    }

    /// <summary>How many of <see cref="Known"/> are logged in (the player counts when they are in the list).</summary>
    public int OnlineCount => Known.Count(m => m.Online);

    /// <summary>
    /// The allegiance with <paramref name="guid"/>'s online state set (a login notification), or
    /// this one when nobody it knows has that guid.
    /// </summary>
    public Allegiance WithOnline(uint guid, bool online)
    {
        AllegianceMember? Set(AllegianceMember? m) => m is not null && m.Guid == guid ? m with { Online = online } : m;
        if (Known.All(m => m.Guid != guid)) return this;
        return this with
        {
            Monarch = Set(Monarch), Patron = Set(Patron), Self = Set(Self),
            Vassals = Vassals.Select(v => Set(v)!).ToList(),
        };
    }

    /// <summary>
    /// The allegiance with the vassals' whole counts of experience passed up filled in, by guid. Only where
    /// the update's own count is at its limit: otherwise it is the newer one (swearing starts it over).
    /// </summary>
    public Allegiance WithWholeXp(IReadOnlyDictionary<uint, long> counts) => counts.Count == 0 ? this : this with
    {
        Vassals = Vassals.Select(v => v.XpTithed == uint.MaxValue && counts.TryGetValue(v.Guid, out long whole) ? v with { WholeXpTithed = whole } : v).ToList(),
    };

    /// <summary>The member with <paramref name="guid"/> and how they stand to the player ("monarch", "patron", "vassal"), or null.</summary>
    public (AllegianceMember Member, string Role)? Find(uint guid)
    {
        if (Patron is { } p && p.Guid == guid) return (p, Monarch?.Guid == guid ? "patron and monarch" : "patron");
        if (Monarch is { } m && m.Guid == guid) return (m, "monarch");
        if (Vassals.FirstOrDefault(v => v.Guid == guid) is { } v) return (v, "vassal");
        if (Self is { } s && s.Guid == guid) return (s, "self");
        return null;
    }

    /// <summary>
    /// Reads the event body. ACE writes the monarch on its own, then (parent guid, member) records:
    /// the patron (parent = monarch), the player (parent = patron), then the player's vassals
    /// (parent = player). <paramref name="player"/> picks the player out when they are the monarch.
    /// </summary>
    public static Allegiance Read(ref PacketReader r, uint player)
    {
        uint rank = r.ReadUInt32();
        return ReadProfile(ref r, player) with { Rank = rank };
    }

    /// <summary>
    /// Reads the answer to "@allegiance info name" (AllegianceInfoResponse): the member asked about, then
    /// the allegiance round them, laid out as in the update but for the rank.
    /// </summary>
    public static Allegiance ReadInfo(ref PacketReader r) => ReadProfile(ref r, r.ReadUInt32());

    private static Allegiance ReadProfile(ref PacketReader r, uint player)
    {
        uint totalMembers = r.ReadUInt32(), followers = r.ReadUInt32();
        int records = r.ReadUInt16();
        r.ReadUInt16(); // version
        int officerCount = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var officers = new Dictionary<uint, uint>();
        for (int i = 0; i < officerCount; i++) { uint guid = r.ReadUInt32(); officers[guid] = r.ReadUInt32(); }
        int titleCount = r.ReadInt32();
        var titles = new List<string>();
        for (int i = 0; i < titleCount; i++) titles.Add(r.ReadString16L());
        for (int i = 0; i < 4; i++) r.ReadUInt32(); // broadcast times and counts
        string motd = r.ReadString16L();
        string motdSetBy = r.ReadString16L();
        r.ReadUInt32(); // chat room
        uint hometown = r.ReadUInt32(); // bind point: cell, position, rotation
        for (int i = 0; i < 7; i++) r.ReadSingle();
        string name = r.ReadString16L();
        r.ReadUInt32(); // name set time
        bool locked = r.ReadUInt32() != 0;
        r.ReadInt32(); // approved vassal
        var extra = (Motd: motd, SetBy: motdSetBy, Officers: officers, Titles: titles, Locked: locked, Hometown: hometown);
        if (records == 0) return None with { Motd = motd, MotdSetBy = motdSetBy, Officers = officers, OfficerTitles = titles, Locked = locked, HometownCell = hometown };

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
        return new Allegiance(name, 0, totalMembers, followers, monarch, patron, self, vassals)
        {
            Motd = extra.Motd, MotdSetBy = extra.SetBy, Officers = extra.Officers, OfficerTitles = extra.Titles,
            Locked = extra.Locked, HometownCell = extra.Hometown,
        };
    }

    /// <summary>What "@allegiance info name" shows of the member asked about.</summary>
    public string Describe()
    {
        if (Self is not { } who) return "The server knows nothing about that member.";
        static string Name(AllegianceMember m) => m.Name + (m.Online ? " (online)" : "");
        var lines = new List<string>
        {
            $"Allegiance information for {Name(who)}:",
            $"  Level {who.Level}, rank {who.Rank}, loyalty {who.Loyalty}, leadership {who.Leadership}",
        };
        if (IsMonarch) lines.Add("  Monarch of the allegiance");
        else if (Monarch is { } monarch) lines.Add($"  Monarch: {Name(monarch)}");
        if (Patron is { } patron) lines.Add($"  Patron: {Name(patron)}");
        lines.Add(Vassals.Count == 0 ? "  No vassals" : $"  Vassals ({Vassals.Count}): " + string.Join(", ", Vassals.Select(Name)));
        return string.Join("\n", lines);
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
