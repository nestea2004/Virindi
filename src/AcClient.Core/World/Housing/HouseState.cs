using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Housing;

/// <summary>ACE's HouseType.</summary>
public enum HouseType : uint { Undefined = 0, Cottage = 1, Villa = 2, Mansion = 3, Apartment = 4 }

/// <summary>One item a house costs (to buy, or as upkeep): how many, how many are paid, of what.</summary>
public sealed record HousePayment(int Count, int Paid, uint WeenieClassId, string Name, string PluralName)
{
    public int Remaining => Math.Max(0, Count - Paid);
    public string NameFor(int n) => n == 1 || PluralName == "" ? Name : PluralName;
}

/// <summary>A house's sign (covenant crystal or slumlord), as shown when you use it: owner, limits, price and upkeep.</summary>
public sealed record HouseProfile(
    uint Slumlord, uint DwellingId, uint OwnerId, uint Flags, int MinLevel, int MaxLevel, int MinAllegianceRank,
    int MaxAllegianceRank, bool MaintenanceFree, HouseType Type, string OwnerName,
    IReadOnlyList<HousePayment> Buy, IReadOnlyList<HousePayment> Rent)
{
    /// <summary>The house can be bought (HouseBitfield.Active).</summary>
    public bool ForSale => OwnerId == 0 && (Flags & 1) != 0;
    /// <summary>Only a monarch may buy it (HouseBitfield.RequiresMonarch).</summary>
    public bool RequiresMonarch => (Flags & 2) != 0;
}

/// <summary>The character's own house (the answer to a house query): when bought, when upkeep is due, what it costs.</summary>
public sealed record HouseData(uint BuyTime, uint RentTime, HouseType Type, bool MaintenanceFree,
    IReadOnlyList<HousePayment> Buy, IReadOnlyList<HousePayment> Rent)
{
    public bool UpkeepPaid => MaintenanceFree || Rent.All(p => p.Remaining == 0);
}

/// <summary>A guest on the house's list; <see cref="Storage"/> also opens its chests.</summary>
public sealed record HouseGuest(uint Guid, string Name, bool Storage);

/// <summary>Who may come in (the house access record): open or not, allegiance access, the guest list.</summary>
public sealed record HouseAccess(uint Flags, uint MonarchId, IReadOnlyList<HouseGuest> Guests, IReadOnlyList<uint> Roommates)
{
    public bool Open => (Flags & 1) != 0;
    public bool AllegianceGuests => (Flags & 2) != 0;
    public bool AllegianceStorage => (Flags & 4) != 0;
}

/// <summary>
/// Housing as the server describes it (ACE's events): the last house sign used, the character's
/// own house, and its guest list. <see cref="Apply"/> takes game events; everything else is ignored.
/// </summary>
public sealed class HouseState
{
    public const uint ProfileEvent = 0x021D, DataEvent = 0x0225, StatusEvent = 0x0226, RentTimeEvent = 0x0227,
        RentPaymentEvent = 0x0228, AccessEvent = 0x0257, TransactionEvent = 0x0259, AvailableEvent = 0x0271;

    /// <summary>The last house sign used; null before any.</summary>
    public HouseProfile? Profile { get; private set; }
    /// <summary>The character's own house; null when unknown or none (see <see cref="HasNoHouse"/>).</summary>
    public HouseData? Data { get; private set; }
    /// <summary>The server said the character owns no house.</summary>
    public bool HasNoHouse { get; private set; }
    /// <summary>The house's guest list; null until the server sends it.</summary>
    public HouseAccess? Access { get; private set; }

    /// <summary>The houses for sale by type, as last answered (<see cref="HouseMessages.ListForSale"/>).</summary>
    public IReadOnlyDictionary<HouseType, HouseListings> ForSale => _forSale;
    private readonly Dictionary<HouseType, HouseListings> _forSale = new();

    /// <summary>Raised when a list of houses for sale arrives.</summary>
    public event Action<HouseType>? ForSaleListed;
    /// <summary>Raised after any change to the character's house or the sign shown.</summary>
    public event Action? Changed;
    /// <summary>Raised when a house sign is used (show its window).</summary>
    public event Action<HouseProfile>? ProfileShown;
    /// <summary>Raised when the server describes the character's own house: only now may its guest list be asked for.</summary>
    public event Action? DataArrived;
    /// <summary>Raised when the house changed hands or its upkeep changed: ask again (<see cref="HouseMessages.Query"/>).</summary>
    public event Action? Stale;

    /// <summary>Applies one game event; false when it isn't about housing.</summary>
    public bool Apply(uint eventType, ref PacketReader r)
    {
        switch (eventType)
        {
            case ProfileEvent:
                Profile = ReadProfile(ref r);
                Changed?.Invoke();
                ProfileShown?.Invoke(Profile);
                return true;
            case DataEvent:
                Data = ReadData(ref r);
                HasNoHouse = false;
                Changed?.Invoke();
                DataArrived?.Invoke();
                return true;
            case StatusEvent:
                // ACE sends this when there is no house to describe (no house, or just evicted).
                r.ReadUInt32();
                Data = null;
                Access = null;
                HasNoHouse = true;
                Changed?.Invoke();
                return true;
            case AccessEvent:
                Access = ReadAccess(ref r);
                Changed?.Invoke();
                return true;
            case AvailableEvent:
                var listed = ReadListings(ref r);
                _forSale[listed.Type] = listed;
                ForSaleListed?.Invoke(listed.Type);
                return true;
            case RentTimeEvent or RentPaymentEvent or TransactionEvent:
                Stale?.Invoke();
                return true;
            default:
                return false;
        }
    }

    public static HouseListings ReadListings(ref PacketReader r)
    {
        var type = (HouseType)r.ReadUInt32();
        int n = r.ReadInt32();
        var cells = new List<uint>();
        for (int i = 0; i < n; i++) cells.Add(r.ReadUInt32());
        return new HouseListings(type, cells, r.ReadInt32());
    }

    public static HouseProfile ReadProfile(ref PacketReader r)
    {
        uint slumlord = r.ReadUInt32(), dwelling = r.ReadUInt32(), owner = r.ReadUInt32(), flags = r.ReadUInt32();
        int minLevel = r.ReadInt32(), maxLevel = r.ReadInt32(), minRank = r.ReadInt32(), maxRank = r.ReadInt32();
        bool free = r.ReadUInt32() != 0;
        var type = (HouseType)r.ReadUInt32();
        string ownerName = r.ReadString16L();
        var buy = ReadPayments(ref r);
        var rent = ReadPayments(ref r);
        return new HouseProfile(slumlord, dwelling, owner, flags, minLevel, maxLevel, minRank, maxRank, free, type, ownerName, buy, rent);
    }

    public static HouseData ReadData(ref PacketReader r)
    {
        uint buyTime = r.ReadUInt32(), rentTime = r.ReadUInt32();
        var type = (HouseType)r.ReadUInt32();
        bool free = r.ReadUInt32() != 0;
        var buy = ReadPayments(ref r);
        var rent = ReadPayments(ref r);
        // A position follows (the house's place); not needed here.
        return new HouseData(buyTime, rentTime, type, free, buy, rent);
    }

    public static HouseAccess ReadAccess(ref PacketReader r)
    {
        r.ReadUInt32(); // version
        uint flags = r.ReadUInt32(), monarch = r.ReadUInt32();
        int guests = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var list = new List<HouseGuest>(guests);
        for (int i = 0; i < guests; i++)
        {
            uint guid = r.ReadUInt32();
            bool storage = r.ReadUInt32() != 0;
            list.Add(new HouseGuest(guid, r.ReadString16L(), storage));
        }
        int mates = r.ReadInt32();
        var roommates = new List<uint>(Math.Max(0, mates));
        for (int i = 0; i < mates; i++) roommates.Add(r.ReadUInt32());
        return new HouseAccess(flags, monarch, list.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList(), roommates);
    }

    private static List<HousePayment> ReadPayments(ref PacketReader r)
    {
        int n = r.ReadInt32();
        var list = new List<HousePayment>(Math.Max(0, n));
        for (int i = 0; i < n; i++)
        {
            int count = r.ReadInt32(), paid = r.ReadInt32();
            uint wcid = r.ReadUInt32();
            string name = r.ReadString16L();
            list.Add(new HousePayment(count, paid, wcid, name, r.ReadString16L()));
        }
        return list;
    }
}

/// <summary>The housing actions (ACE's GameActionType numbers and fields).</summary>
public static class HouseMessages
{
    public const uint BuyAction = 0x021C, QueryAction = 0x021E, AbandonAction = 0x021F, RentAction = 0x0221,
        AddGuestAction = 0x0245, RemoveGuestAction = 0x0246, OpenAction = 0x0247, StorageAction = 0x0249,
        BootAction = 0x024A, RemoveAllStorageAction = 0x024C, GuestListAction = 0x024D, AddAllStorageAction = 0x025C,
        RemoveAllGuestsAction = 0x025E, BootAllAction = 0x025F, RecallAction = 0x0262, HooksAction = 0x0266,
        AllegianceGuestsAction = 0x0267, AllegianceStorageAction = 0x0268, MansionRecallAction = 0x0278,
        ListForSaleAction = 0x0270;

    /// <summary>Asks for the character's house (a HouseData answer, or a status when there is none).</summary>
    public static GameMessage Query(uint seq) => Action(seq, QueryAction);
    /// <summary>Asks for the guest list (an access record answer).</summary>
    public static GameMessage GuestList(uint seq) => Action(seq, GuestListAction);
    /// <summary>Buys the house at a sign, paying with these items.</summary>
    public static GameMessage Buy(uint seq, uint slumlord, IReadOnlyList<uint> items) => Action(seq, BuyAction, w => Items(w.Write(slumlord), items));
    /// <summary>Pays upkeep at your house's sign with these items.</summary>
    public static GameMessage Rent(uint seq, uint slumlord, IReadOnlyList<uint> items) => Action(seq, RentAction, w => Items(w.Write(slumlord), items));
    /// <summary>Asks which houses of a type are for sale (a <see cref="HouseListings"/> answer).</summary>
    public static GameMessage ListForSale(uint seq, HouseType type) => Action(seq, ListForSaleAction, w => w.Write((uint)type));
    public static GameMessage Abandon(uint seq) => Action(seq, AbandonAction);
    public static GameMessage AddGuest(uint seq, string name) => Action(seq, AddGuestAction, w => w.WriteString16L(name));
    public static GameMessage RemoveGuest(uint seq, string name) => Action(seq, RemoveGuestAction, w => w.WriteString16L(name));
    public static GameMessage SetOpen(uint seq, bool open) => Action(seq, OpenAction, w => w.Write(open ? 1u : 0u));
    public static GameMessage SetStorage(uint seq, string name, bool storage) => Action(seq, StorageAction, w => w.WriteString16L(name).Write(storage ? 1u : 0u));
    public static GameMessage Boot(uint seq, string name) => Action(seq, BootAction, w => w.WriteString16L(name));
    public static GameMessage BootEveryone(uint seq) => Action(seq, BootAllAction);
    public static GameMessage RemoveAllGuests(uint seq) => Action(seq, RemoveAllGuestsAction);
    public static GameMessage AddAllStorage(uint seq) => Action(seq, AddAllStorageAction);
    public static GameMessage RemoveAllStorage(uint seq) => Action(seq, RemoveAllStorageAction);
    public static GameMessage SetHooksVisible(uint seq, bool visible) => Action(seq, HooksAction, w => w.Write(visible ? 1u : 0u));
    public static GameMessage SetAllegianceGuests(uint seq, bool add) => Action(seq, AllegianceGuestsAction, w => w.Write(add ? 1u : 0u));
    public static GameMessage SetAllegianceStorage(uint seq, bool add) => Action(seq, AllegianceStorageAction, w => w.Write(add ? 1u : 0u));
    public static GameMessage Recall(uint seq) => Action(seq, RecallAction);
    public static GameMessage MansionRecall(uint seq) => Action(seq, MansionRecallAction);

    private static void Items(PacketWriter w, IReadOnlyList<uint> items)
    {
        w.Write((uint)items.Count);
        foreach (uint i in items) w.Write(i);
    }

    private static GameMessage Action(uint seq, uint type, Action<PacketWriter>? body = null) =>
        ClientMessages.GameAction(seq, (GameActionType)type, body);
}

/// <summary>Picks the carried items that pay a house's price or upkeep.</summary>
public static class HousePay
{
    /// <summary>One cost and what pays it: how many are carried, and the items picked (whole stacks).</summary>
    public sealed record Line(HousePayment Payment, int Carried, IReadOnlyList<uint> Items)
    {
        public bool Covered => Carried >= Payment.Remaining;
    }

    /// <summary>The pyreal coin's class id: pyreal costs may also be paid with trade notes (ACE counts their value).</summary>
    public const uint Pyreal = 273;

    /// <summary>
    /// For each cost still owed, the carried items that pay it, largest first, until the amount is
    /// reached: items of that class, and for pyreals the coins and then trade notes. ACE takes only
    /// what is owed from the stacks handed over (the rest stays yours). <paramref name="carried"/> is
    /// (guid, class id, stack size, note value) for everything carried; note value is the trade
    /// note stack's worth in pyreals, 0 for anything else.
    /// </summary>
    public static IReadOnlyList<Line> Plan(IEnumerable<HousePayment> costs, IEnumerable<(uint Guid, uint Wcid, int Stack, int NoteValue)> carried)
    {
        var have = carried.ToList();
        var lines = new List<Line>();
        foreach (var cost in costs)
        {
            if (cost.Remaining == 0) { lines.Add(new Line(cost, 0, [])); continue; }
            var matching = have.Where(h => h.Wcid == cost.WeenieClassId && h.NoteValue == 0)
                .Select(h => (h.Guid, Worth: h.Stack)).OrderByDescending(h => h.Worth).ToList();
            if (cost.WeenieClassId == Pyreal)
                matching.AddRange(have.Where(h => h.NoteValue > 0).Select(h => (h.Guid, Worth: h.NoteValue)).OrderByDescending(h => h.Worth));
            int total = matching.Sum(m => m.Worth), picked = 0;
            var items = new List<uint>();
            foreach (var m in matching)
            {
                if (picked >= cost.Remaining) break;
                items.Add(m.Guid);
                picked += m.Worth;
            }
            lines.Add(new Line(cost, total, items));
        }
        return lines;
    }

    /// <summary>Every item to hand over (empty when nothing is owed or something is short).</summary>
    public static IReadOnlyList<uint> Items(IReadOnlyList<Line> plan) =>
        plan.All(l => l.Covered) ? plan.SelectMany(l => l.Items).Distinct().ToList() : [];
}
