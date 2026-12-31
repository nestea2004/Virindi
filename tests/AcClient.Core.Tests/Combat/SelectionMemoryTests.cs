using System.Numerics;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

public class SelectionMemoryTests
{
    private static readonly Vector3 Here = new(100, 100, 0);

    private static WorldObject Mob(uint guid, string name, float y) => new(guid)
    {
        Name = name,
        Type = ItemType.Creature,
        Position = new Position(0x00000001, new Vector3(100, y, 0), Quaternion.Identity),
    };

    [Fact]
    public void Previous_goes_back_and_forth()
    {
        var memory = new SelectionMemory();
        Assert.Null(memory.Previous);
        memory.Selected(1);
        memory.Selected(1);
        Assert.Null(memory.Previous);
        memory.Selected(2);
        Assert.Equal(1u, memory.Previous);
        memory.Selected(1);
        Assert.Equal(2u, memory.Previous);
        memory.Selected(null);
        Assert.Equal(1u, memory.Previous); // clearing the selection doesn't lose it
    }

    [Fact]
    public void The_last_attacker_is_the_nearest_of_that_name()
    {
        var memory = new SelectionMemory();
        var objects = new[] { Mob(1, "Drudge Skulker", 120), Mob(2, "Drudge Skulker", 104), Mob(3, "Mite Scion", 101) };
        Assert.Null(memory.FindLastAttacker(objects, null, Here));
        memory.Note(new CombatNotice(CombatNoticeKind.YouHit, "Mite Scion"));
        Assert.Null(memory.LastAttacker); // you attacked it, not the other way round
        memory.Note(new CombatNotice(CombatNoticeKind.YouEvaded, "Drudge Skulker"));
        Assert.Equal(2u, memory.FindLastAttacker(objects, null, Here));
        memory.Note(new ChatLine(ChatMessageType.Magic, "", "Mite Scion scorches you for 47 points with Flame Arc VII."));
        Assert.Equal(3u, memory.FindLastAttacker(objects, null, Here));
        Assert.Null(memory.FindLastAttacker(objects[..2], null, Here)); // it is gone
    }
}
