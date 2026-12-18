using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

/// <summary>Pack and focus moves shown before the server answers: confirmed, or put back when refused.</summary>
public class PredictedMoveTests
{
    private const uint Player = 0x50000001, PackA = 0x80000010, PackB = 0x80000011, Focus = 0x80000012;

    private static PlayerInventory ThreeSideItems()
    {
        var inv = new PlayerInventory { PlayerGuid = Player };
        inv.Track(new WorldObject(Player) { Name = "Me" });
        inv.Track(new WorldObject(PackA) { Name = "A", Type = ItemType.Container, ContainerId = Player });
        inv.Track(new WorldObject(PackB) { Name = "B", Type = ItemType.Container, ContainerId = Player });
        inv.Track(new WorldObject(Focus) { Name = "F", Type = ItemType.Misc, ContainerId = Player });
        inv.Load(new InventoryList([new(PackA, ContainerType.Container), new(PackB, ContainerType.Container), new(Focus, ContainerType.Foci)], []));
        return inv;
    }

    private static uint[] Order(PlayerInventory inv) => inv.SidePacks.Select(p => p.Guid).ToArray();

    [Fact]
    public void ShowsTheMoveAtOnceAndKeepsItWhenConfirmed()
    {
        var inv = ThreeSideItems();
        inv.PredictMove(Focus, Player, 0, ContainerType.Foci);
        Assert.Equal(new[] { Focus, PackA, PackB }, Order(inv));
        inv.PutInContainer(Focus, Player, 0, ContainerType.Foci); // the server agrees
        inv.NotifyRefused();                                      // a later, unrelated refusal changes nothing
        Assert.Equal(new[] { Focus, PackA, PackB }, Order(inv));
    }

    [Fact]
    public void PutsItBackWhenRefused()
    {
        var inv = ThreeSideItems();
        inv.PredictMove(PackA, Player, 2, ContainerType.Container);
        Assert.Equal(new[] { PackB, Focus, PackA }, Order(inv));
        inv.NotifyRefused();
        Assert.Equal(new[] { PackA, PackB, Focus }, Order(inv));
    }
}
