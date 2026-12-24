using AcClient.Core.Automation;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation;

/// <summary>Plugins "use" equipment to wield it, as in the retail client: where the wield goes.</summary>
public class RetailUseTests
{
    [Fact]
    public void A_ring_goes_on_a_free_finger_and_a_wand_in_its_own_slot()
    {
        var fingers = EquipMask.FingerWearLeft | EquipMask.FingerWearRight;
        Assert.Equal(EquipMask.FingerWearLeft, GameClientBotHost.WieldLocation(fingers, EquipMask.None));
        Assert.Equal(EquipMask.FingerWearRight, GameClientBotHost.WieldLocation(fingers, EquipMask.FingerWearLeft));
        Assert.Equal(EquipMask.FingerWearLeft, GameClientBotHost.WieldLocation(fingers, fingers));
        Assert.Equal(EquipMask.Held, GameClientBotHost.WieldLocation(EquipMask.Held, EquipMask.MeleeWeapon));
    }
}
