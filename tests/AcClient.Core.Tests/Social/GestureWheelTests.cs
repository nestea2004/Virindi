using AcClient.Core.World.Social;
using Xunit;

namespace AcClient.Core.Tests.Social;

public class GestureWheelTests
{
    [Fact]
    public void EveryGestureIsOnTheWheelOnce()
    {
        var shown = GestureWheel.Pages.SelectMany(p => p.Choices).Select(c => c.Motion).ToList();
        Assert.Equal(shown.Count, shown.Distinct().Count());
        Assert.Equal(GameCommands.Gestures.Values.Distinct().Order(), shown.Order());
    }

    [Theory]
    [InlineData(0, -100, 0)]    // up: the first slice
    [InlineData(-5, -100, 0)]   // and a little to the left of it
    [InlineData(100, 0, 2)]     // right
    [InlineData(0, 100, 4)]     // down
    [InlineData(-100, 0, 6)]    // left
    [InlineData(-70, -70, 7)]
    public void SlicesRunClockwiseFromTheTop(float x, float y, int slice) =>
        Assert.Equal(slice, GestureWheel.SliceAt(x, y, 8, 40));

    [Fact]
    public void TheHubAndBeyondTheRimAreNoSlice()
    {
        Assert.Null(GestureWheel.SliceAt(0, 0, 8, 0));
        Assert.Null(GestureWheel.SliceAt(10, 10, 8, 40));
        Assert.Null(GestureWheel.SliceAt(0, 300, 8, 40, 200));
        Assert.Equal(4, GestureWheel.SliceAt(0, 300, 8, 40));
        Assert.Null(GestureWheel.SliceAt(0, 100, 0, 40));
    }

    [Fact]
    public void TheMiddleOfASliceIsThatSlice()
    {
        foreach (var page in GestureWheel.Pages)
            for (int i = 0; i < page.Choices.Count; i++)
            {
                var (x, y) = GestureWheel.Direction(i, page.Choices.Count);
                Assert.Equal(i, GestureWheel.SliceAt(x * 100, y * 100, page.Choices.Count, 40));
            }
    }

    [Fact]
    public void PagesGoRound()
    {
        Assert.Equal(GestureWheel.Pages.Count - 1, GestureWheel.Turn(0, -1));
        Assert.Equal(0, GestureWheel.Turn(GestureWheel.Pages.Count - 1, 1));
    }
}
