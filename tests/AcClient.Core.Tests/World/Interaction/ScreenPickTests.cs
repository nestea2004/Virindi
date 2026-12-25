using AcClient.Core.World.Interaction;
using Xunit;

namespace AcClient.Core.Tests.World.Interaction;

public class ScreenPickTests
{
    private static PickCandidate Body(uint guid, float x, float y, float w, float h) =>
        new(guid, PickShape.Body, x + w / 2, y + h / 2, (x, y, w, h));

    [Fact]
    public void A_big_monster_is_picked_anywhere_on_its_body()
    {
        // An Olthoi filling the view: its middle is 150 pixels from its claw.
        var olthoi = Body(1, 100, 100, 300, 300);
        Assert.Equal(1u, ScreenPick.Choose(120, 390, new[] { olthoi }));
    }

    [Fact]
    public void A_corpse_lying_flat_is_picked_across_its_length()
    {
        var corpse = Body(2, 200, 300, 160, 20);
        Assert.Equal(2u, ScreenPick.Choose(210, 305, new[] { corpse }));
        Assert.Equal(2u, ScreenPick.Choose(280, 322, new[] { corpse })); // just below it: the margin
    }

    [Fact]
    public void A_far_monster_has_a_box_of_at_least_the_minimum()
    {
        var tiny = Body(3, 500, 500, 6, 10);
        Assert.Equal(3u, ScreenPick.Choose(503 + 16, 505, new[] { tiny }));
        Assert.Null(ScreenPick.Choose(503 + 30, 505, new[] { tiny }));
    }

    [Fact]
    public void A_living_monster_beats_the_corpse_it_stands_on()
    {
        var corpse = Body(4, 100, 280, 200, 30);
        var monster = Body(5, 150, 150, 100, 150);
        Assert.Equal(5u, ScreenPick.Choose(200, 290, new[] { corpse, monster }, g => g == 4));
        Assert.Equal(4u, ScreenPick.Choose(110, 300, new[] { corpse, monster }, g => g == 4)); // off the monster
    }

    [Fact]
    public void A_monster_beats_a_door_behind_it()
    {
        var door = new PickCandidate(6, PickShape.Outline, 300, 300, (200, 100, 200, 400));
        var monster = Body(7, 280, 250, 60, 120);
        Assert.Equal(7u, ScreenPick.Choose(300, 260, new[] { door, monster }));
        Assert.Equal(6u, ScreenPick.Choose(220, 450, new[] { door, monster }));
    }

    [Fact]
    public void An_item_right_under_the_cursor_beats_a_monster_behind_it()
    {
        var monster = Body(8, 100, 100, 200, 200);
        var item = new PickCandidate(9, PickShape.Point, 150, 280, null);
        Assert.Equal(9u, ScreenPick.Choose(152, 282, new[] { monster, item }));
        Assert.Equal(8u, ScreenPick.Choose(200, 200, new[] { monster, item }));
    }

    private static PickCandidate Item(uint guid, float x, float y, float w, float h, float depth = 0) =>
        new(guid, PickShape.Point, x + w / 2, y - 60, (x, y, w, h), depth); // the middle given is well above it, as for a flat token

    [Fact]
    public void A_small_item_is_picked_anywhere_on_it_and_a_little_way_off()
    {
        var token = Item(10, 500, 300, 60, 20);
        foreach (var (x, y) in new[] { (501f, 301f), (559f, 319f), (530f, 310f), (530f, 335f), (580f, 310f) })
            Assert.Equal(10u, ScreenPick.Choose(x, y, new[] { token }));
        Assert.Null(ScreenPick.Choose(530, 250, new[] { token }));
        Assert.Null(ScreenPick.Choose(600, 310, new[] { token }));
    }

    [Fact]
    public void In_a_row_of_tokens_the_one_pointed_at_is_picked()
    {
        var row = Enumerable.Range(0, 4).Select(i => Item((uint)(20 + i), 700 + i * 65, 340, 58, 22)).ToArray();
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal((uint)(20 + i), ScreenPick.Choose(702 + i * 65, 342, row));
            Assert.Equal((uint)(20 + i), ScreenPick.Choose(756 + i * 65, 361, row));
        }
    }

    [Fact]
    public void An_item_behind_a_monster_does_not_take_its_click()
    {
        var monster = Body(8, 100, 100, 200, 200) with { Depth = 5 };
        Assert.Equal(8u, ScreenPick.Choose(150, 200, new[] { monster, Item(9, 140, 190, 40, 20, depth: 9) }));
        Assert.Equal(9u, ScreenPick.Choose(150, 200, new[] { monster, Item(9, 140, 190, 40, 20, depth: 4) }));
    }
}
