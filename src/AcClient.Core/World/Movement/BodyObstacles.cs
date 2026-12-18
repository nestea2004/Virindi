using System.Numerics;

namespace AcClient.Core.World.Movement;

/// <summary>
/// An upright cylinder another body occupies (a creature, another player): its centre in the
/// horizontal plane and its vertical span, in whatever axes the caller uses for both.
/// </summary>
public readonly record struct BodyObstacle(Vector2 Centre, float Radius, float Bottom, float Top);

/// <summary>
/// Creatures and other players as obstacles, the way the retail client treats them: they stop
/// and deflect the player's own move, but never move the player. The server moves those bodies,
/// so one can walk into (or spawn on top of) the player; pushing the player out of them is what
/// shoved players through walls, off dungeon ledges and out of the world. Here a move is only ever
/// shortened or turned along the body's edge, so it is never longer than the player's own and a
/// player standing still stays exactly where they are. Walls and floors are resolved afterwards
/// by the world collision as for any other move.
/// </summary>
public static class BodyObstacles
{
    private const int MaxSlides = 3;
    /// <summary>Gap kept from a body on contact, so the next move doesn't start inside it.</summary>
    private const float Skin = 0.01f;

    /// <summary>
    /// The part of the horizontal <paramref name="motion"/> a body of <paramref name="radius"/>
    /// standing at <paramref name="from"/> (feet at <paramref name="feet"/>, <paramref name="height"/> tall)
    /// can make among <paramref name="obstacles"/>. Moving out of a body it already overlaps is free;
    /// moving further into one is refused (only the sideways part is kept).
    /// </summary>
    public static Vector2 Clip(Vector2 from, Vector2 motion, float radius, float feet, float height, IReadOnlyList<BodyObstacle> obstacles)
    {
        if (obstacles.Count == 0 || motion.LengthSquared() < 1e-12f) return motion;
        var position = from;
        var remaining = motion;
        for (int i = 0; i < MaxSlides && remaining.LengthSquared() > 1e-12f; i++)
        {
            float firstT = 1;
            Vector2? normal = null;
            foreach (var o in obstacles)
            {
                // Bodies above the head or below the feet (on a balcony, in the room below) don't count.
                if (o.Top <= feet + 0.05f || o.Bottom >= feet + height - 0.05f) continue;
                float reach = o.Radius + radius;
                var d = position - o.Centre;
                float dd = d.LengthSquared();
                if (dd < reach * reach)
                {
                    // Already overlapping: only a move deeper in is stopped.
                    if (dd < 1e-10f) continue; // dead centre: no way to tell in from out, let the player go
                    var n = d / MathF.Sqrt(dd);
                    if (Vector2.Dot(remaining, n) < 0) { firstT = 0; normal = n; }
                    continue;
                }
                // Moving circle against a still one: |d + remaining t| = reach.
                float a = remaining.LengthSquared();
                float b = 2 * Vector2.Dot(d, remaining);
                if (b >= 0) continue; // heading away
                float c = dd - reach * reach;
                float disc = b * b - 4 * a * c;
                if (disc < 0) continue;
                float t = (-b - MathF.Sqrt(disc)) / (2 * a);
                if (t < 0 || t >= firstT) continue;
                firstT = t;
                normal = Vector2.Normalize(d + remaining * t);
            }

            if (normal is not { } hit)
            {
                position += remaining;
                break;
            }
            float length = remaining.Length();
            float travel = MathF.Max(0, firstT - Skin / length);
            position += remaining * travel;
            var rest = remaining * (1 - travel);
            // Keep only the part along the body's edge.
            rest -= hit * MathF.Min(0, Vector2.Dot(rest, hit));
            if (Vector2.Dot(rest, motion) <= 0) break; // never back against the player's own move
            remaining = rest;
        }
        return position - from;
    }
}
