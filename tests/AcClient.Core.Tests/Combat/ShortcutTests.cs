using AcClient.Core.Messages;
using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

/// <summary>The quick bar's model and the AddShortCut / RemoveShortCut game actions.</summary>
public class ShortcutTests
{
    [Fact]
    public void SetClearAndFind()
    {
        var bar = new Shortcuts();
        bar.Reset(new[] { new Shortcuts.Entry(2, 0x80000001, 0, 0), new Shortcuts.Entry(40, 0x80000002, 0, 0) }); // 40: out of range, ignored
        Assert.Single(bar.All);
        Assert.Equal(2, bar.IndexOf(0x80000001));
        bar.Set(new Shortcuts.Entry(17, 0x80000003, 0, 0));
        Assert.Equal(0x80000003u, bar[17]!.Value.ObjectId);
        Assert.True(bar.Clear(2));
        Assert.False(bar.Clear(2));
        Assert.Equal(-1, bar.IndexOf(0x80000001));
    }

    [Fact]
    public void MessagesCarryIndexObjectAndSpell()
    {
        var r = ClientMessages.AddShortcut(5, 3, 0x80001234).Reader();
        Assert.Equal(5u, r.ReadUInt32());
        Assert.Equal((uint)GameActionType.AddShortCut, r.ReadUInt32());
        Assert.Equal(3u, r.ReadUInt32());
        Assert.Equal(0x80001234u, r.ReadUInt32());
        Assert.Equal(0, r.ReadUInt16()); // spell
        Assert.Equal(0, r.ReadUInt16()); // layer
        Assert.Equal(0, r.Remaining);
        var remove = ClientMessages.RemoveShortcut(6, 3).Reader();
        Assert.Equal(6u, remove.ReadUInt32());
        Assert.Equal((uint)GameActionType.RemoveShortCut, remove.ReadUInt32());
        Assert.Equal(3u, remove.ReadUInt32());
    }
}
