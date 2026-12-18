using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.World.Inventory;

public class BurdenReadingTests
{
    [Theory]
    [InlineData(0.87, BurdenLevel.Fine)]
    [InlineData(1.00, BurdenLevel.Fine)]
    [InlineData(1.01, BurdenLevel.Slowed)]
    [InlineData(2.00, BurdenLevel.Immobile)]
    [InlineData(3.00, BurdenLevel.Full)]
    public void Each_share_says_what_it_means(double fraction, BurdenLevel level) => Assert.Equal(level, BurdenReading.Level(fraction));

    [Fact]
    public void The_text_gives_the_share_the_change_and_the_meaning()
    {
        Assert.Equal("Burden 87% (+4%)", BurdenReading.Text(0.87, 0.83));
        Assert.Equal("Burden 101% (+2%): slowed", BurdenReading.Text(1.01, 0.99));
        Assert.Equal("Burden 95% (-10%)", BurdenReading.Text(0.95, 1.05));
        Assert.Equal("Burden 50%", BurdenReading.Text(0.50, null));
        Assert.Equal("Burden 50%", BurdenReading.Text(0.50, 0.504));
    }
}
