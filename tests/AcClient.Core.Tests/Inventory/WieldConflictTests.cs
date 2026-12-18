using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

/// <summary>What comes off before a wield: one thing in hand, two-handers take the shield's place.</summary>
public class WieldConflictTests
{
    private static readonly WorldObject Sword = new(1) { Name = "Sword" }, Shield = new(2) { Name = "Shield" },
        Ring = new(3) { Name = "Ring" }, Orb = new(4) { Name = "Orb" };

    private static readonly (EquipMask, WorldObject)[] Worn =
        [(EquipMask.MeleeWeapon, Sword), (EquipMask.Shield, Shield), (EquipMask.FingerWearLeft, Ring)];

    [Fact]
    public void ACasterReplacesTheWeaponButKeepsTheShield() =>
        Assert.Equal(new[] { Sword }, WieldConflicts.For(Orb.Guid, EquipMask.Held, Worn));

    [Fact]
    public void ATwoHanderTakesTheShieldToo() =>
        Assert.Equal(new[] { Sword, Shield }, WieldConflicts.For(9, EquipMask.TwoHanded, Worn));

    [Fact]
    public void OtherSlotsOnlyClearThemselves()
    {
        Assert.Equal(new[] { Ring }, WieldConflicts.For(9, EquipMask.FingerWearLeft, Worn));
        Assert.Empty(WieldConflicts.For(9, EquipMask.FingerWearRight, Worn));
        Assert.Empty(WieldConflicts.For(Sword.Guid, EquipMask.MeleeWeapon, Worn)); // already wielded
    }
}
