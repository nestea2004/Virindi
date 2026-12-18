using AcClient.Core.World.Character;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

/// <summary>The number of side-pack slots comes from ContainersCapacity (7, 8 with the augmentation).</summary>
public class PackSlotTests
{
    [Fact]
    public void ContainersCapacityIsThePackSlotCount()
    {
        var stats = new CharacterStats();
        Assert.Null(stats.PackSlots);
        Assert.True(stats.SetPropertyInt(7, 7));
        Assert.Equal(7, stats.PackSlots);
        stats.SetPropertyInt(7, 8); // the augmentation's update
        Assert.Equal(8, stats.PackSlots);
    }
}
