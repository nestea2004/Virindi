using AcClient.Core.Automation.Nav;
using Xunit;

namespace AcClient.Core.Tests.Automation;

/// <summary>Bots and plugins see portal space a moment past landing, so a once-a-tick check catches it.</summary>
public class PortalSpaceTests
{
    [Fact]
    public void Portal_space_lasts_a_moment_past_landing()
    {
        Assert.False(PortalSpace.SeenAsPortaling(false, 0, 10_000));          // never teleported
        Assert.True(PortalSpace.SeenAsPortaling(true, 0, 10_000));            // in the tunnel
        Assert.True(PortalSpace.SeenAsPortaling(false, 10_000, 10_000 + 200)); // just landed: still seen
        Assert.False(PortalSpace.SeenAsPortaling(false, 10_000, 10_000 + PortalSpace.Linger)); // then exited
    }
}
