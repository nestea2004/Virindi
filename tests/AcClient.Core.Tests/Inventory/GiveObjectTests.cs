using AcClient.Core.Messages;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Inventory;

public class GiveObjectTests
{
    [Fact]
    public void Give_sends_target_item_amount()
    {
        var m = InventoryMessages.GiveObject(5, 0x80001234, 0x50000ABC, 1);
        Assert.Equal(Opcode.GameAction, m.Opcode);
        var r = m.Reader();
        Assert.Equal(5u, r.ReadUInt32());
        Assert.Equal((uint)GameActionType.GiveObjectRequest, r.ReadUInt32());
        Assert.Equal(0x00CDu, (uint)GameActionType.GiveObjectRequest);
        Assert.Equal(0x80001234u, r.ReadUInt32());
        Assert.Equal(0x50000ABCu, r.ReadUInt32());
        Assert.Equal(1, r.ReadInt32());
        Assert.Equal(0, r.Remaining);
    }
}
