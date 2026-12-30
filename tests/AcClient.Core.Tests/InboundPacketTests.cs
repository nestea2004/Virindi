using AcClient.Core.Crypto;
using AcClient.Core.Net;

namespace AcClient.Core.Tests;

/// <summary>Packets that arrive late, twice or never: their order, what is asked for again, and their checksum keys.</summary>
public class InboundPacketTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Fragment[] Piece(uint n) => [new Fragment { Sequence = n, Id = n, Count = 1, Index = 0, Queue = 9, Data = [] }];
    private static uint[] Ready(InboundOrder order) => order.TakeReady().Select(f => f.Sequence).ToArray();
    private static bool Arrive(InboundOrder order, uint n, double seconds = 0) => order.Accept(n, Piece(n), Start.AddSeconds(seconds));

    [Fact]
    public void Packets_wait_for_the_ones_before_them()
    {
        var order = new InboundOrder();
        Assert.True(Arrive(order, 2));
        Assert.True(Arrive(order, 5));
        Assert.True(Arrive(order, 4));
        Assert.Equal([2u], Ready(order));
        Assert.Equal(2u, order.Contiguous);

        Assert.True(Arrive(order, 3));
        Assert.Equal([3u, 4u, 5u], Ready(order));
        Assert.Equal(5u, order.Contiguous);
        Assert.Equal(0, order.Held);
    }

    [Fact]
    public void The_first_two_packets_may_swap_places()
    {
        var order = new InboundOrder();
        Assert.True(Arrive(order, 3));
        Assert.Empty(Ready(order));
        Assert.True(Arrive(order, 2));
        Assert.Equal([2u, 3u], Ready(order));
    }

    [Fact]
    public void A_server_that_numbers_from_elsewhere_is_followed()
    {
        var order = new InboundOrder();
        Assert.True(Arrive(order, 50_000));
        Assert.Equal([50_000u], Ready(order));
    }

    [Fact]
    public void Copies_and_impossible_numbers_are_refused()
    {
        var order = new InboundOrder();
        Arrive(order, 2);
        Arrive(order, 4);
        Assert.False(Arrive(order, 2));
        Assert.False(Arrive(order, 4));
        Assert.False(Arrive(order, 3 + InboundOrder.MaxAhead));
        Assert.Equal(1, order.Held);
    }

    [Fact]
    public void Missing_packets_are_asked_for_after_a_moment_and_then_every_second()
    {
        var order = new InboundOrder();
        Arrive(order, 2);
        Arrive(order, 5);
        Arrive(order, 7);
        Assert.Empty(order.ToRequest(Start.AddSeconds(0.1)));
        Assert.Equal([3u, 4u, 6u], order.ToRequest(Start.AddSeconds(0.3)));
        Assert.Empty(order.ToRequest(Start.AddSeconds(0.9)));
        Arrive(order, 3, 1);
        Assert.Equal([4u, 6u], order.ToRequest(Start.AddSeconds(1.4)));
        Arrive(order, 4, 1.5);
        Arrive(order, 6, 1.5);
        Assert.Empty(order.ToRequest(Start.AddSeconds(9)));
    }

    [Fact]
    public void Packets_the_server_no_longer_has_are_passed_over()
    {
        var order = new InboundOrder();
        Arrive(order, 2);
        Arrive(order, 6);
        Assert.Equal(1, order.Lost([4u], Start));
        Assert.Equal([2u], Ready(order));
        // Already here, already lost, or never announced: nothing to give up.
        Assert.Equal(0, order.Lost([2u, 4u, 6u, 900u], Start));

        Assert.Equal(2, order.Lost([3u, 5u], Start));
        Assert.Equal([6u], Ready(order));
        Assert.Equal(6u, order.Contiguous);
        Assert.Empty(order.ToRequest(Start.AddSeconds(5)));
    }

    [Fact]
    public void A_gap_nobody_answers_for_ends()
    {
        var order = new InboundOrder();
        Arrive(order, 2);
        Arrive(order, 5);
        Arrive(order, 8, 9);
        Assert.Equal(0u, order.GiveUp(Start.AddSeconds(9.9)));
        Assert.Equal(2u, order.GiveUp(Start.AddSeconds(10)));
        Assert.Equal([2u, 5u], Ready(order));
        // The next gap gets its own time.
        Assert.Equal(0u, order.GiveUp(Start.AddSeconds(19)));
        Assert.Equal(2u, order.GiveUp(Start.AddSeconds(20)));
        Assert.Equal([8u], Ready(order));
        Assert.False(Arrive(order, 3, 21));
    }

    [Fact]
    public void Keys_are_taken_once_and_in_any_order()
    {
        var stream = new Isaac(99);
        uint a = stream.Next(), b = stream.Next(), c = stream.Next();
        var keys = new InboundKeys(99);
        Assert.True(keys.Use(b));
        Assert.True(keys.Use(a));
        Assert.False(keys.Use(b));
        Assert.True(keys.Use(c));
        Assert.False(keys.Use(0x12345678));
    }

    [Fact]
    public void Lost_packets_do_not_use_up_the_key_window()
    {
        var stream = new Isaac(99);
        var keys = new InboundKeys(99);
        for (int i = 0; i < 5000; i++)
        {
            uint key = stream.Next();
            if (i % 3 != 0) Assert.True(keys.Use(key), $"packet {i}");
        }
        for (int i = 1; i < InboundKeys.Ahead; i++) stream.Next(); // a long burst lost
        Assert.True(keys.Use(stream.Next()));
    }
}
