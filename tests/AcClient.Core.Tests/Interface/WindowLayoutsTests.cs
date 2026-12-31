using AcClient.Core.World.Interface;
using Xunit;

namespace AcClient.Core.Tests.Interface;

public class WindowLayoutsTests
{
    private const string Mine = "Coldeve|Mike";

    [Fact]
    public void A_place_comes_back_as_it_was_on_the_same_screen() =>
        Assert.Equal((1200f, 40f), new WindowPlace(1200, 40, 0, 0, 1600, 900).On(1600, 900, 300, 200));

    [Theory]
    [InlineData(10, 10)]        // at the left: as far from the left
    [InlineData(1290, 1610)]    // at the right: as far from the right
    [InlineData(650, 810)]      // in the middle: still in the middle
    public void On_a_wider_screen_it_keeps_its_side(float x, float expected) =>
        Assert.Equal(expected, new WindowPlace(x, 0, 0, 0, 1600, 900).On(1920, 900, 300, 200).X);

    [Fact]
    public void It_can_always_be_reached()
    {
        var (x, y) = new WindowPlace(5000, 5000, 0, 0, 1600, 900).On(1600, 900, 300, 200);
        Assert.Equal((1520f, 860f), (x, y));
        (x, y) = new WindowPlace(-5000, -5000, 0, 0, 1600, 900).On(1600, 900, 300, 200);
        Assert.Equal((-220f, 0f), (x, y));
    }

    [Fact]
    public void Each_character_has_its_own_and_a_named_one_goes_to_another()
    {
        var layouts = new WindowLayouts();
        layouts.Of(Mine)["Vendor"] = new(1, 2, 0, 0, 1600, 900);
        Assert.Empty(layouts.Of("Coldeve|Other"));
        layouts.SaveAs("Hunting", Mine);
        layouts.Of(Mine)["Vendor"] = new(9, 9, 0, 0, 1600, 900); // moving on doesn't change the saved one

        layouts = WindowLayouts.FromJson(layouts.ToJson())!;
        Assert.False(layouts.LoadInto("Coldeve|Other", "town"));
        Assert.True(layouts.LoadInto("Coldeve|Other", "hunting"));
        Assert.Equal(1, layouts.Of("Coldeve|Other")["Vendor"].X);
        Assert.Equal(9, layouts.Of(Mine)["Vendor"].X);
        layouts.SaveAs("HUNTING", Mine);
        Assert.Single(layouts.Named);
    }

    [Fact]
    public void A_damaged_file_is_told_apart() => Assert.Null(WindowLayouts.FromJson("{ \"Characters\": "));
}
