using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Movement;

public class AutorunTests
{
    [Fact]
    public void The_key_starts_and_stops_it()
    {
        var run = new Autorun();
        Assert.Equal(0, run.Step(false, 0));
        Assert.Equal(1, run.Step(true, 0));
        Assert.Equal(1, run.Step(false, 0));
        Assert.Equal(0, run.Step(true, 0));
        Assert.Equal(0, run.Step(false, 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Forward_or_back_takes_over(int key)
    {
        var run = new Autorun();
        run.Step(true, 0);
        Assert.Equal(key, run.Step(false, key));
        Assert.Equal(0, run.Step(false, 0));
    }

    [Fact]
    public void Started_with_forward_held_it_goes_on_when_the_key_is_let_go()
    {
        var run = new Autorun();
        run.Step(false, 1);
        run.Step(true, 1);
        Assert.Equal(1, run.Step(false, 1));
        Assert.Equal(1, run.Step(false, 0));
        run.Step(false, 1);
        Assert.False(run.On);
    }
}
