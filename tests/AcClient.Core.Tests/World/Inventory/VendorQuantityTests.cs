using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.World.Inventory;

public class VendorQuantityTests
{
    [Fact]
    public void A_vendors_stock_is_the_limit()
    {
        Assert.Equal(12, VendorQuantity.Max(12, "Mana Stone", 100));
        Assert.Equal(1, VendorQuantity.Max(0, "Mana Stone", null));
    }

    [Fact]
    public void A_vault_count_in_the_name_is_the_limit()
    {
        Assert.Equal(73, VendorQuantity.Max(-1, "Wrapped Bundle of Arrowshafts (73 in vault)", null));
        Assert.Equal(1250, VendorQuantity.Max(-1, "Pyreal Scarab (1,250 in vault)", 100));
    }

    [Fact]
    public void Otherwise_a_full_stack_or_a_hundred()
    {
        Assert.Equal(250, VendorQuantity.Max(-1, "Arrowhead", 250));
        Assert.Equal(VendorQuantity.Unlimited, VendorQuantity.Max(-1, "Robe (Yellow)", 1));
    }
}
