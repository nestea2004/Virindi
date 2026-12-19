using AcClient.Core.Net;
using AcClient.Core.World.Housing;
using Xunit;

namespace AcClient.Core.Tests.World.Housing;

public class HouseStateTests
{
    private static PacketWriter Payments(PacketWriter w, params (int Count, int Paid, uint Wcid, string Name, string Plural)[] list)
    {
        w.Write(list.Length);
        foreach (var p in list) w.Write(p.Count).Write(p.Paid).Write(p.Wcid).WriteString16L(p.Name).WriteString16L(p.Plural);
        return w;
    }

    private static bool Apply(HouseState s, uint type, PacketWriter w)
    {
        var r = new PacketReader(w.ToArray());
        return s.Apply(type, ref r);
    }

    [Fact]
    public void A_house_sign_shows_its_profile()
    {
        var w = new PacketWriter().Write(0x7A000001u).Write(0x7B000002u).Write(0u).Write(1u)
            .Write(20).Write(-1).Write(-1).Write(-1).Write(0u).Write((uint)HouseType.Cottage).WriteString16L("");
        Payments(w, (50_000, 0, 273, "Pyreal", "Pyreals"), (1, 0, 20630, "Trade Note (250,000)", "Trade Notes (250,000)"));
        Payments(w, (2, 0, 7299, "Sturdy Iron Key", "Sturdy Iron Keys"));
        var s = new HouseState();
        HouseProfile? shown = null;
        s.ProfileShown += p => shown = p;
        Assert.True(Apply(s, HouseState.ProfileEvent, w));
        Assert.NotNull(shown);
        Assert.Equal(0x7A000001u, shown!.Slumlord);
        Assert.True(shown.ForSale);
        Assert.Equal(HouseType.Cottage, shown.Type);
        Assert.Equal(20, shown.MinLevel);
        Assert.Equal(2, shown.Buy.Count);
        Assert.Equal("Sturdy Iron Keys", shown.Rent[0].NameFor(2));
    }

    [Fact]
    public void House_data_then_no_house()
    {
        var w = new PacketWriter().Write(1797273779u).Write(1797878579u).Write((uint)HouseType.Villa).Write(0u);
        Payments(w, (1, 1, 273, "Pyreal", "Pyreals"));
        Payments(w, (2, 2, 7299, "Key", "Keys"), (10_000, 4_000, 273, "Pyreal", "Pyreals"));
        w.Write(0x01234567u).Write(1f).Write(2f).Write(3f); // the position, unread
        var s = new HouseState();
        int arrived = 0;
        s.DataArrived += () => arrived++;
        Assert.True(Apply(s, HouseState.DataEvent, w));
        Assert.Equal(1, arrived);
        Assert.Equal(HouseType.Villa, s.Data!.Type);
        Assert.False(s.Data.UpkeepPaid);
        Assert.Equal(6_000, s.Data.Rent[1].Remaining);
        Assert.True(Apply(s, HouseState.StatusEvent, new PacketWriter().Write(2u)));
        Assert.Null(s.Data);
        Assert.True(s.HasNoHouse);
        Assert.Equal(1, arrived); // no house: nothing to ask guests about
    }

    [Fact]
    public void The_guest_list_reads_the_access_record()
    {
        var w = new PacketWriter().Write(0x10000002u).Write(1u | 2u).Write(0x50000001u)
            .Write((ushort)2).Write((ushort)64)
            .Write(0x50000003u).Write(1u).WriteString16L("Zed")
            .Write(0x50000002u).Write(0u).WriteString16L("Amy")
            .Write(1).Write(0x50000009u);
        var s = new HouseState();
        Assert.True(Apply(s, HouseState.AccessEvent, w));
        var a = s.Access!;
        Assert.True(a.Open);
        Assert.True(a.AllegianceGuests);
        Assert.False(a.AllegianceStorage);
        Assert.Equal(["Amy", "Zed"], a.Guests.Select(g => g.Name));
        Assert.True(a.Guests[1].Storage);
        Assert.Equal([0x50000009u], a.Roommates);
    }

    [Fact]
    public void Other_events_are_left_alone_and_changes_ask_again()
    {
        var s = new HouseState();
        int stale = 0;
        s.Stale += () => stale++;
        Assert.False(Apply(s, 0x01FD, new PacketWriter()));
        Assert.True(Apply(s, HouseState.TransactionEvent, new PacketWriter().Write(2u)));
        Assert.Equal(1, stale);
    }

    [Fact]
    public void Payment_picks_the_largest_stacks_until_covered()
    {
        var costs = new[] { new HousePayment(50_000, 0, 273, "Pyreal", "Pyreals"), new HousePayment(2, 1, 7299, "Key", "Keys") };
        var carried = new (uint, uint, int, int)[] { (1, 273, 25_000, 0), (2, 273, 30_000, 0), (3, 273, 5, 0), (4, 7299, 1, 0), (5, 99, 1, 0) };
        var plan = HousePay.Plan(costs, carried);
        Assert.True(plan[0].Covered);
        Assert.Equal([2u, 1u], plan[0].Items);
        Assert.Equal([4u], plan[1].Items);
        Assert.Equal([2u, 1u, 4u], HousePay.Items(plan));

        var short_ = HousePay.Plan([new HousePayment(3, 0, 7299, "Key", "Keys")], carried);
        Assert.False(short_[0].Covered);
        Assert.Empty(HousePay.Items(short_));
    }

    [Fact]
    public void Trade_notes_count_towards_pyreals_after_the_coins()
    {
        var cost = new[] { new HousePayment(300_000, 0, 273, "Pyreal", "Pyreals") };
        var carried = new (uint, uint, int, int)[] { (1, 273, 40_000, 0), (7, 2627, 2, 500_000), (8, 2626, 1, 250_000) };
        var plan = HousePay.Plan(cost, carried);
        Assert.Equal(790_000, plan[0].Carried);
        Assert.True(plan[0].Covered);
        Assert.Equal([1u, 7u], plan[0].Items);
    }

    [Fact]
    public void Actions_carry_their_fields()
    {
        var buy = HouseMessages.Buy(1, 0x7A000001, [2u, 4u]).Payload.ToArray();
        // ...the action body ends with the slumlord, a count and the items.
        var tail = buy[^16..];
        Assert.Equal(0x7A000001u, BitConverter.ToUInt32(tail, 0));
        Assert.Equal(2u, BitConverter.ToUInt32(tail, 4));
        Assert.Equal(4u, BitConverter.ToUInt32(tail, 12));
        var guest = HouseMessages.SetStorage(1, "Amy", true).Payload.ToArray();
        Assert.Equal(1u, BitConverter.ToUInt32(guest, guest.Length - 4));
    }
}

public class HouseTextTests
{
    private static HouseProfile Sign(uint owner = 0, uint flags = 1, string name = "", int min = 0, int max = 0) =>
        new(1, 2, owner, flags, min, max, 0, 0, false, HouseType.Villa, name, [], []);

    [Fact]
    public void Headings_say_whose_it_is()
    {
        Assert.Equal("Villa, for sale", HouseText.Heading(Sign(), 5));
        Assert.Equal("Villa owned by Amy", HouseText.Heading(Sign(owner: 9, name: "Amy"), 5));
        Assert.Equal("Your villa", HouseText.Heading(Sign(owner: 5), 5));
        Assert.Equal("Villa (not for sale)", HouseText.Heading(Sign(flags: 0), 5));
    }

    [Fact]
    public void Requirements_and_costs()
    {
        Assert.Equal("Anyone may buy it.", HouseText.Requirements(Sign()));
        Assert.Equal("Level 50 or higher · Monarchs only", HouseText.Requirements(Sign(flags: 3, min: 50)));
        Assert.Equal("Level 20 to 49", HouseText.Requirements(Sign(min: 20, max: 49)));
        Assert.Equal("50,000 Pyreals", HouseText.Cost(new HousePayment(50_000, 0, 273, "Pyreal", "Pyreals")));
        Assert.Equal("4,000 of 10,000 Pyreals paid", HouseText.Cost(new HousePayment(10_000, 4_000, 273, "Pyreal", "Pyreals")));
        Assert.Equal("1 Key (paid)", HouseText.Cost(new HousePayment(1, 1, 7, "Key", "Keys")));
    }

    [Fact]
    public void Upkeep_lines()
    {
        var owed = new HouseData(1, 2, HouseType.Cottage, false, [], [new HousePayment(10_000, 4_000, 273, "Pyreal", "Pyreals"), new HousePayment(2, 2, 7, "Key", "Keys")]);
        Assert.Equal("Upkeep owed: 6,000 Pyreals", HouseText.Upkeep(owed));
        Assert.Equal("This house needs no upkeep.", HouseText.Upkeep(owed with { MaintenanceFree = true }));
        Assert.Equal("Upkeep is paid for this period.", HouseText.Upkeep(owed with { Rent = [] }));
        Assert.Equal("12/14/2026 6:42 PM", HouseText.Date(1797273779, TimeZoneInfo.Utc));
    }
}
