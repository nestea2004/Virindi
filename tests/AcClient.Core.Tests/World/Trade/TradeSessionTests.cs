using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.World.Trade;
using Xunit;

namespace AcClient.Core.Tests.World.Trade;

public class TradeSessionTests
{
    private const uint Me = 0x50000001, Them = 0x50000002;
    private const uint Sword = 0x80001001, Gem = 0x80001002, Their = 0x80002001;

    private static TradeSession Opened(uint initiator = Me, uint partner = Them)
    {
        var t = new TradeSession();
        t.Apply(new TradeEvent(TradeEventKind.Registered, initiator, partner), Me);
        return t;
    }

    [Fact]
    public void A_trade_opens_with_the_other_character_whoever_started_it()
    {
        uint? opened = null;
        var t = new TradeSession();
        t.Opened += p => opened = p;
        t.Apply(new TradeEvent(TradeEventKind.Registered, Them, Me), Me);
        Assert.Equal(Them, t.Partner);
        Assert.Equal(Them, opened);
        Assert.Equal(Them, Opened(Me, Them).Partner);
    }

    [Fact]
    public void Items_go_to_their_side_and_adding_clears_both_acceptances()
    {
        var t = Opened();
        t.Apply(new TradeEvent(TradeEventKind.ItemAdded, 0, Sword, 1), Me);
        t.Apply(new TradeEvent(TradeEventKind.Accepted, Me), Me);
        t.Apply(new TradeEvent(TradeEventKind.Accepted, Them), Me);
        Assert.True(t.IAccepted && t.TheyAccepted);
        t.Apply(new TradeEvent(TradeEventKind.ItemAdded, 0, Their, 2), Me);
        Assert.Equal([Sword], t.Mine);
        Assert.Equal([Their], t.Theirs);
        Assert.False(t.IAccepted || t.TheyAccepted);
        Assert.True(t.IsOffered(Sword));
        Assert.False(t.IsOffered(Their));
    }

    [Fact]
    public void A_reset_empties_both_offers_and_a_close_ends_the_trade()
    {
        var t = Opened();
        t.Apply(new TradeEvent(TradeEventKind.ItemAdded, 0, Sword, 1), Me);
        t.Apply(new TradeEvent(TradeEventKind.ItemAdded, 0, Their, 2), Me);
        t.Apply(new TradeEvent(TradeEventKind.Reset, Them), Me);
        Assert.Empty(t.Mine);
        Assert.Empty(t.Theirs);
        Assert.True(t.IsOpen);
        bool closed = false;
        t.Closed += () => closed = true;
        t.Apply(new TradeEvent(TradeEventKind.ItemAdded, 0, Gem, 1), Me);
        t.Apply(new TradeEvent(TradeEventKind.Closed), Me);
        Assert.True(closed);
        Assert.False(t.IsOpen);
        Assert.False(t.IsOffered(Gem));
    }

    [Fact]
    public void A_refused_item_leaves_the_offer_and_is_remembered()
    {
        var t = Opened();
        t.Apply(new TradeEvent(TradeEventKind.ItemAdded, 0, Sword, 1), Me);
        t.Apply(new TradeEvent(TradeEventKind.Failed, 0x0547, Sword), Me);
        Assert.Empty(t.Mine);
        Assert.Equal((Sword, 0x0547u), t.LastFailure);
    }

    [Fact]
    public void Declining_takes_back_only_that_sides_acceptance()
    {
        var t = Opened();
        t.Apply(new TradeEvent(TradeEventKind.Accepted, Me), Me);
        t.Apply(new TradeEvent(TradeEventKind.Accepted, Them), Me);
        t.Apply(new TradeEvent(TradeEventKind.Declined, Them), Me);
        Assert.True(t.IAccepted);
        Assert.False(t.TheyAccepted);
    }

    [Fact]
    public void The_actions_carry_the_numbers_the_server_reads()
    {
        var open = TradeMessages.Open(7, Them).Payload;
        var add = TradeMessages.Add(8, Sword).Payload;
        // After the game-action header (opcode, sequence, action type): the guid, then the slot.
        Assert.Equal(Them, BitConverter.ToUInt32(open, open.Length - 4));
        Assert.Equal(TradeMessages.OpenAction, BitConverter.ToUInt32(open, open.Length - 8));
        Assert.Equal(Sword, BitConverter.ToUInt32(add, add.Length - 8));
        Assert.Equal(0u, BitConverter.ToUInt32(add, add.Length - 4));
    }
}
