using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.Combat;

public class RoundTargetingTests
{
    private const uint Self = 0x50000001;
    private static readonly Vector3 Here = new(100, 100, 0);

    private static WorldObject Being(uint guid, float x, float y, ObjectDescriptionFlags flags = ObjectDescriptionFlags.Attackable) => new(guid)
    {
        Type = ItemType.Creature, DescriptionFlags = flags,
        Position = new Position(0x00000001, new Vector3(x, y, 0), Quaternion.Identity),
    };

    private static RoundTargeting Keys() => new(TargetGroups.NpcOrEnemy);

    [Fact]
    public void Equals_goes_through_npcs_and_enemies_all_round_and_minus_goes_back()
    {
        // A monster ahead, an NPC behind, a monster to the side; another player, who is left out.
        var all = new[] { Being(1, 100, 105), Being(2, 100, 90, ObjectDescriptionFlags.Stuck), Being(3, 120, 100), Being(0x50000002, 101, 100) };
        var keys = Keys();
        uint? t = null;
        var forward = new List<uint>();
        for (int i = 0; i < 4; i++) forward.Add((t = keys.Next(all, Self, Here, 0, t))!.Value);
        Assert.Equal(new uint[] { 1, 2, 3, 1 }, forward);
        var back = new List<uint>();
        for (int i = 0; i < 3; i++) back.Add((t = keys.Previous(all, Self, Here, 0, t))!.Value);
        Assert.Equal(new uint[] { 3, 2, 1 }, back);
    }

    [Fact]
    public void The_order_holds_while_they_walk_about()
    {
        var keys = Keys();
        var first = keys.Next(new[] { Being(1, 100, 105), Being(2, 100, 110) }, Self, Here, 0, null);
        var second = keys.Next(new[] { Being(1, 100, 140), Being(2, 100, 102) }, Self, Here, 0, first);
        Assert.Equal((1u, 2u), (first!.Value, second!.Value));
        Assert.Equal(1u, keys.Previous(new[] { Being(1, 100, 102), Being(2, 100, 140) }, Self, Here, 0, second));
    }

    [Fact]
    public void When_the_target_dies_the_next_one_follows_and_a_click_starts_afresh()
    {
        var a = Being(1, 100, 105); var b = Being(2, 100, 110); var c = Being(3, 100, 115);
        var keys = Keys();
        var t = keys.Next(new[] { a, b, c }, Self, Here, 0, null);
        t = keys.Next(new[] { a, b, c }, Self, Here, 0, t);
        Assert.Equal(2u, t);
        Assert.Equal(3u, keys.Next(new[] { a, c }, Self, Here, 0, null)); // 2 died, nothing targeted
        Assert.Equal(3u, keys.Next(new[] { a, b, c }, Self, Here, 0, 2)); // clicked on 2
    }

    [Fact]
    public void With_nobody_about_there_is_no_target()
    {
        Assert.Null(Keys().Next([], Self, Here, 0, null));
        Assert.Null(Keys().Previous([], Self, Here, 0, 5));
    }
}
