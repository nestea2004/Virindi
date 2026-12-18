using System.Numerics;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Movement;

public class BodyObstacleTests
{
    private const float Radius = 0.48f, Height = 1.83f;

    private static BodyObstacle Body(float x, float y, float radius = 0.5f, float bottom = 0, float top = 1.8f) =>
        new(new Vector2(x, y), radius, bottom, top);

    private static Vector2 Clip(Vector2 from, Vector2 motion, params BodyObstacle[] bodies) =>
        BodyObstacles.Clip(from, motion, Radius, 0, Height, bodies);

    [Fact]
    public void A_body_walking_into_a_player_standing_still_never_moves_them()
    {
        // A creature overlapping the player from every side, half way in, right on top: no push at all.
        foreach (var body in new[] { Body(0.6f, 0), Body(-0.3f, 0.2f), Body(0, -0.9f, 1.5f), Body(0, 0), Body(0.05f, 0, 3f) })
            Assert.Equal(Vector2.Zero, Clip(Vector2.Zero, Vector2.Zero, body));
    }

    [Fact]
    public void A_crowd_overlapping_the_player_does_not_move_a_player_standing_still()
    {
        var crowd = Enumerable.Range(0, 8).Select(i => Body(MathF.Cos(i * MathF.PI / 4) * 0.6f, MathF.Sin(i * MathF.PI / 4) * 0.6f)).ToArray();
        Assert.Equal(Vector2.Zero, Clip(Vector2.Zero, Vector2.Zero, crowd));
    }

    [Fact]
    public void Running_into_a_body_stops_at_its_edge()
    {
        var moved = Clip(Vector2.Zero, new Vector2(0, 3), Body(0, 2));
        Assert.Equal(0, moved.X, 3);
        Assert.InRange(moved.Y, 2 - 0.98f - 0.02f, 2 - 0.98f); // touching, not inside
    }

    [Fact]
    public void A_glancing_move_slides_along_the_body()
    {
        var moved = Clip(Vector2.Zero, new Vector2(0, 3), Body(0.6f, 2));
        Assert.True(moved.Y > 1.0f, $"slid on past: {moved}");
        Assert.True(moved.X < 0, "deflected away from the body");
        Assert.True(moved.Length() <= 3.0001f);
        Assert.True(Vector2.Distance(moved, new Vector2(0.6f, 2)) >= 0.98f - 0.02f, "never ends inside");
    }

    [Fact]
    public void Moving_out_of_an_overlapping_body_is_free_and_moving_deeper_is_refused()
    {
        var body = Body(0.5f, 0); // overlapping, to the east
        Assert.Equal(new Vector2(-1, 0), Clip(Vector2.Zero, new Vector2(-1, 0), body));
        var deeper = Clip(Vector2.Zero, new Vector2(1, 0), body);
        Assert.True(deeper.X <= 0.0001f, $"went further in: {deeper}");
        // Sideways along it is still allowed.
        var sideways = Clip(Vector2.Zero, new Vector2(0.5f, 1), body);
        Assert.True(sideways.X <= 0.0001f);
        Assert.Equal(1, sideways.Y, 3);
    }

    [Fact]
    public void A_clipped_move_is_never_longer_than_the_players_own_move()
    {
        var random = new Random(7);
        for (int i = 0; i < 2000; i++)
        {
            var bodies = Enumerable.Range(0, random.Next(1, 6))
                .Select(_ => Body(random.NextSingle() * 4 - 2, random.NextSingle() * 4 - 2, 0.2f + random.NextSingle() * 2)).ToArray();
            var motion = new Vector2(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1) * random.NextSingle() * 0.5f;
            var moved = Clip(Vector2.Zero, motion, bodies);
            Assert.True(moved.Length() <= motion.Length() + 1e-4f, $"case {i}: {moved} from {motion}");
            Assert.True(Vector2.Dot(moved, motion) >= -1e-5f, $"case {i}: pushed back against the move");
        }
    }

    [Fact]
    public void Bodies_above_or_below_the_player_do_not_block()
    {
        var motion = new Vector2(0, 3);
        Assert.Equal(motion, Clip(Vector2.Zero, motion, Body(0, 2, bottom: 4, top: 6)));   // on a balcony overhead
        Assert.Equal(motion, Clip(Vector2.Zero, motion, Body(0, 2, bottom: -5, top: -3))); // in the room below
    }
}
