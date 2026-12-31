using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using Xunit;

namespace AcClient.Core.Tests.Combat;

public class TabTargetingTests
{
    private const uint Self = 0x50000001;
    private static readonly Vector3 Here = new(100, 100, 0); // landblock 0,0; facing north

    private static WorldObject Mob(uint guid, float x, float y, bool attackable = true) => new(guid)
    {
        Type = ItemType.Creature,
        DescriptionFlags = attackable ? ObjectDescriptionFlags.Attackable : 0,
        Position = new Position(0x00000001, new Vector3(x, y, 0), Quaternion.Identity),
    };

    [Fact]
    public void Nearest_picks_the_closest_enemy_even_behind_you()
    {
        var objects = new[] { Mob(0x80000001, 100, 120), Mob(0x80000002, 100, 95), Mob(0x80000003, 100, 103, attackable: false) };
        Assert.Equal(0x80000002u, new TabTargeting().Nearest(objects, Self, Here, 0));
    }

    [Fact]
    public void Auto_target_takes_the_closest_living_enemy_in_sight()
    {
        var pet = Mob(1, 100, 101);
        pet.Details.PetOwner = Self;
        var objects = new[] { pet, Mob(2, 100, 103), Mob(3, 100, 96), Mob(4, 100, 110), Mob(5, 100, 102, attackable: false) };
        Assert.Equal(2u, TabTargeting.Closest(objects, Self, Here, _ => false, _ => true));
        Assert.Equal(3u, TabTargeting.Closest(objects, Self, Here, g => g == 2, _ => true)); // 2 just died
        Assert.Equal(4u, TabTargeting.Closest(objects, Self, Here, g => g == 2, o => o.Guid != 3)); // 3 is behind a wall
        Assert.Null(TabTargeting.Closest(objects, Self, Here, _ => false, _ => false));
    }

    [Fact]
    public void Nothing_in_range_targets_nothing()
    {
        var objects = new[] { Mob(0x80000001, 100, 100 + TabTargeting.Range + 1) };
        Assert.Null(new TabTargeting().Nearest(objects, Self, Here, 0));
        Assert.Null(new TabTargeting().Next(objects, Self, Here, 0, null));
    }

    [Fact]
    public void Tab_prefers_enemies_in_front_and_cycles_through_all_of_them()
    {
        // In front (north) at 5, 10 and 20 m; one behind at 2 m.
        var objects = new[] { Mob(1, 100, 110), Mob(2, 100, 105), Mob(3, 100, 120), Mob(4, 100, 98) };
        var tab = new TabTargeting();
        uint? t = null;
        var order = new List<uint>();
        for (int i = 0; i < 4; i++) { t = tab.Next(objects, Self, Here, 0, t); order.Add(t!.Value); }
        Assert.Equal(new uint[] { 2, 1, 3, 2 }, order); // nearest first, the one behind skipped, then round again
    }

    [Fact]
    public void Tab_visits_everyone_even_when_distances_change()
    {
        var a = Mob(1, 100, 105); var b = Mob(2, 100, 110); var c = Mob(3, 100, 115);
        var objects = new[] { a, b, c };
        var tab = new TabTargeting();
        uint? t = tab.Next(objects, Self, Here, 0, null); // a
        a.Position = new Position(1, new Vector3(100, 112, 0), Quaternion.Identity); // a walks past b
        t = tab.Next(objects, Self, Here, 0, t);
        Assert.Equal(2u, t); // b, not back to a
        t = tab.Next(objects, Self, Here, 0, t);
        Assert.Equal(3u, t); // then c, though a is nearer now
    }

    [Fact]
    public void Tab_falls_back_to_enemies_behind_when_none_are_in_front()
    {
        var objects = new[] { Mob(1, 100, 90) };
        Assert.Equal(1u, new TabTargeting().Next(objects, Self, Here, 0, null));
    }

    [Fact]
    public void A_clicked_target_starts_a_new_round_from_it()
    {
        var objects = new[] { Mob(1, 100, 105), Mob(2, 100, 110) };
        var tab = new TabTargeting();
        Assert.Equal(1u, tab.Next(objects, Self, Here, 0, 2)); // clicked 2; Tab goes to the other
    }

    [Fact]
    public void Shift_tab_goes_back()
    {
        var objects = new[] { Mob(1, 100, 105), Mob(2, 100, 110), Mob(3, 100, 115) };
        var tab = new TabTargeting();
        uint? t = null;
        for (int i = 0; i < 3; i++) t = tab.Next(objects, Self, Here, 0, t);
        Assert.Equal(3u, t);
        t = tab.Previous(objects, Self, Here, 0, t);
        Assert.Equal(2u, t);
        t = tab.Previous(objects, Self, Here, 0, t);
        Assert.Equal(1u, t);
    }

    private static WorldObject Thing(uint guid, float x, float y, ItemType type, ObjectDescriptionFlags flags) => new(guid)
    {
        Type = type,
        DescriptionFlags = flags,
        Position = new Position(0x00000001, new Vector3(x, y, 0), Quaternion.Identity),
    };

    [Fact]
    public void Each_group_cycles_only_its_own_kind()
    {
        var objects = new[]
        {
            Mob(1, 100, 104),                                                                          // enemy
            Thing(2, 100, 105, ItemType.Creature, ObjectDescriptionFlags.Player),                      // player
            Thing(3, 100, 106, ItemType.Creature, 0),                                                  // NPC
            Thing(4, 100, 107, ItemType.Creature, ObjectDescriptionFlags.Vendor),                      // vendor: an NPC
            Thing(5, 100, 108, ItemType.MeleeWeapon, 0),                                                  // loose item
            Thing(6, 100, 103, ItemType.Misc, ObjectDescriptionFlags.Stuck),                           // a statue: not an item to cycle
            Thing(7, 100, 109, ItemType.Container, ObjectDescriptionFlags.Corpse),                     // corpse
            Thing(Self, 100, 100, ItemType.Creature, ObjectDescriptionFlags.Player),                   // you
        };
        Assert.Equal(1u, new TabTargeting(TargetGroups.Enemy).Nearest(objects, Self, Here, 0));
        Assert.Equal(2u, new TabTargeting(TargetGroups.Player).Nearest(objects, Self, Here, 0));
        Assert.Equal(5u, new TabTargeting(TargetGroups.Item).Nearest(objects, Self, Here, 0));
        Assert.Equal(7u, new TabTargeting(TargetGroups.Corpse).Nearest(objects, Self, Here, 0));

        var npcs = new TabTargeting(TargetGroups.Npc);
        Assert.Equal(3u, npcs.Nearest(objects, Self, Here, 0));
        Assert.Equal(4u, npcs.Next(objects, Self, Here, 0, 3));
        Assert.Equal(3u, npcs.Next(objects, Self, Here, 0, 4)); // round again
        Assert.Equal(4u, npcs.Previous(objects, Self, Here, 0, 3));
    }
}
