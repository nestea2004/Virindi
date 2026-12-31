using System.Numerics;
using AcClient.Core.Dat.Scenery;

namespace AcClient.Core.Tests.Cells;

public class OpenGroundTests
{
    private const float Radius = 0.48f, Height = 1.83f;

    /// <summary>A tunnel along y whose roof the ground cuts for 10 m, entered at its south end by an upright opening.</summary>
    private static OpenGround Tunnel() => new(
        [new(10, 10, 0), new(14, 10, 0), new(14, 20, 0), new(10, 10, 0), new(14, 20, 0), new(10, 20, 0)],
        [[new(10, 10, -3), new(14, 10, -3), new(14, 10, 0.5f), new(10, 10, 0.5f)]]);

    [Fact]
    public void Ground_over_a_tunnel_holds_whoever_walks_across_it() =>
        Assert.True(Tunnel().Holds(new(9.8f, 15, 0), new(10.2f, 15, 0), Radius, Height));

    [Fact]
    public void At_the_way_in_the_rooms_count_before_and_after_a_step()
    {
        var open = Tunnel();
        Assert.False(open.Holds(new(12, 9.5f, -3), new(12, 9.6f, -3), Radius, Height));
        Assert.False(open.Holds(new(12, 8.9f, -3), new(12, 9.6f, -3), Radius, Height));
        Assert.False(open.Holds(new(12, 9.6f, -3), new(12, 8.9f, -3), Radius, Height));
    }

    [Fact]
    public void A_fast_step_right_through_the_way_in_is_seen() =>
        Assert.False(Tunnel().Holds(new(12, 8.6f, -3), new(12, 11.4f, -3), Radius, Height));

    [Fact]
    public void Away_from_the_missing_ground_nothing_changes() =>
        Assert.False(Tunnel().Holds(new(30, 15, 0), new(30.2f, 15, 0), Radius, Height));

    [Theory]
    [InlineData(12, 15, 0, 0, true)] // on it
    [InlineData(8.6f, 15, 0, 1.5f, true)]
    [InlineData(8.4f, 15, 0, 1.5f, false)]
    [InlineData(12, 15, 40, 0, true)] // level distance only
    public void Nearness_is_seen_from_above(float x, float y, float z, float reach, bool near) =>
        Assert.Equal(near, Tunnel().Near(new(x, y, z), reach));
}
