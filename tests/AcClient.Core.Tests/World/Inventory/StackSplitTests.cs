using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.World.Inventory;

public class StackSplitTests
{
    [Fact]
    public void A_hundred_offers_all_but_one_half_and_the_usual_amounts()
    {
        Assert.Equal([99, 50, 25, 15, 10, 5, 2, 1], StackSplit.Presets(100));
    }

    [Fact]
    public void Small_stacks_offer_only_amounts_that_leave_one_behind()
    {
        Assert.Equal([11, 10, 6, 5, 2, 1], StackSplit.Presets(12));
        Assert.Equal([1], StackSplit.Presets(2));
        Assert.Empty(StackSplit.Presets(1));
    }

    [Fact]
    public void The_first_amount_is_half_and_choices_stay_within_the_stack()
    {
        Assert.Equal(50, StackSplit.Default(100));
        Assert.Equal(1, StackSplit.Default(1));
        Assert.Equal(100, StackSplit.Clamp(250, 100));
        Assert.Equal(1, StackSplit.Clamp(0, 100));
    }
}
