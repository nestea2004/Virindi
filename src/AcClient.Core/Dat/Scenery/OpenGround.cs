using System.Numerics;

namespace AcClient.Core.Dat.Scenery;

/// <summary>
/// The ground of a landblock that rooms take away in the open (<see cref="GroundHoles.Bare"/>), and the ways
/// into those rooms. To whoever walks there outdoors it is ordinary ground, and the rooms below, whose walls
/// and ceilings may stick out of it unseen, aren't there; only at a way in do the rooms count.
/// All in landblock-local AC axes, positions at the feet.
/// </summary>
public sealed class OpenGround
{
    /// <summary>The rooms stop counting this far (m, level) round the missing ground: their shells reach past it.</summary>
    public const float Around = 1.5f;

    private readonly Vector3[] _ground;
    private readonly List<Vector3[]> _waysIn;
    private readonly Vector2 _low = new(float.MaxValue), _high = new(float.MinValue);

    /// <param name="ground">The missing ground's triangles, three corners each.</param>
    /// <param name="waysIn">Outlines of the openings between the rooms and the outdoors.</param>
    public OpenGround(IEnumerable<Vector3> ground, IEnumerable<Vector3[]> waysIn)
    {
        _ground = ground.ToArray();
        _waysIn = waysIn.Where(w => w.Length >= 3).ToList();
        foreach (var v in _ground) (_low, _high) = (Vector2.Min(_low, new(v.X, v.Y)), Vector2.Max(_high, new(v.X, v.Y)));
    }

    /// <summary>Corners of the triangles, three each.</summary>
    public IReadOnlyList<Vector3> Triangles => _ground;

    /// <summary>Whether missing ground lies within <paramref name="reach"/> metres of a point, seen from above.</summary>
    public bool Near(Vector3 feet, float reach)
    {
        if (feet.X < _low.X - reach || feet.Y < _low.Y - reach || feet.X > _high.X + reach || feet.Y > _high.Y + reach) return false;
        static Vector3 Flat(Vector3 v) => v with { Z = 0 };
        var p = Flat(feet);
        for (int i = 0; i + 2 < _ground.Length; i += 3)
            if (Distance(p, Flat(_ground[i]), Flat(_ground[i + 1]), Flat(_ground[i + 2])) <= reach) return true;
        return false;
    }

    /// <summary>Whether an upright body touches a way in, or comes within <paramref name="margin"/> metres of it.</summary>
    public bool AtWayIn(Vector3 feet, float radius, float height, float margin = 0.15f)
    {
        float low = MathF.Min(radius, height / 2), high = MathF.Max(height - radius, low);
        int steps = Math.Max(1, (int)MathF.Ceiling((high - low) / 0.25f));
        foreach (var way in _waysIn)
            for (int s = 0; s <= steps; s++)
            {
                var p = feet + new Vector3(0, 0, low + (high - low) * s / steps);
                for (int i = 1; i + 1 < way.Length; i++)
                    if (Distance(p, way[0], way[i], way[i + 1]) <= radius + margin) return true;
            }
        return false;
    }

    /// <summary>
    /// Whether a step made outdoors goes over ordinary ground here: near the missing ground and not at a way in,
    /// at the start, the end or between.
    /// </summary>
    public bool Holds(Vector3 from, Vector3 to, float radius, float height)
    {
        if (!Near(from, Around) && !Near(to, Around)) return false;
        int steps = Math.Clamp((int)MathF.Ceiling((to - from).Length() / MathF.Max(radius, 0.1f)), 1, 16);
        for (int i = 0; i <= steps; i++)
            if (AtWayIn(Vector3.Lerp(from, to, (float)i / steps), radius, height)) return false;
        return true;
    }

    /// <summary>From a point to a triangle.</summary>
    private static float Distance(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var n = Vector3.Cross(b - a, c - a);
        if (n.LengthSquared() > 1e-10f
            && Vector3.Dot(Vector3.Cross(b - a, p - a), n) >= 0
            && Vector3.Dot(Vector3.Cross(c - b, p - b), n) >= 0
            && Vector3.Dot(Vector3.Cross(a - c, p - c), n) >= 0)
            return MathF.Abs(Vector3.Dot(p - a, n)) / n.Length();
        return MathF.Min(ToEdge(p, a, b), MathF.Min(ToEdge(p, b, c), ToEdge(p, c, a)));
    }

    private static float ToEdge(Vector3 p, Vector3 a, Vector3 b)
    {
        var along = b - a;
        float length = along.LengthSquared();
        float t = length > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, along) / length, 0, 1) : 0;
        return (p - a - along * t).Length();
    }
}
