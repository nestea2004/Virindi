namespace AcClient.Core.World.Interaction;

/// <summary>How an object on screen can be clicked.</summary>
public enum PickShape
{
    /// <summary>On its drawn box or a little way off it, the nearest first (items, scenery); within a radius of its middle when the box is unknown.</summary>
    Point,
    /// <summary>Anywhere on its drawn outline: doors, portals, chests and the like (the smallest wins).</summary>
    Outline,
    /// <summary>Anywhere on its drawn body, with a margin: monsters and corpses, which win over everything else.</summary>
    Body,
}

/// <summary>One object as the cursor sees it: its drawn box on screen (if known) and its middle.</summary>
/// <param name="Rect">The drawn box: X, Y, width and height in screen pixels; null when it can't be told.</param>
/// <param name="Depth">How far from the camera it is, in metres.</param>
public readonly record struct PickCandidate(uint Guid, PickShape Shape, float MiddleX, float MiddleY, (float X, float Y, float W, float H)? Rect, float Depth = 0);

/// <summary>
/// Which object a click at a point on screen means. Engine-free: the world screen gives each
/// object's screen box and middle. Monsters and corpses are picked by their whole body (with a
/// margin, and never smaller than <see cref="MinBody"/> pixels), so a big monster close up or a
/// corpse lying flat is easy to click; when bodies overlap, the one whose middle is nearest the
/// cursor for its size wins, and a living monster beats a corpse under it.
/// </summary>
public static class ScreenPick
{
    public const float PointRadius = 40f;
    /// <summary>How far off a small thing's drawn box a click still finds it, in pixels.</summary>
    public const float PointMargin = 24f;
    /// <summary>An item this much further off than a monster's middle, in metres, is behind it.</summary>
    private const float Behind = 0.75f;
    public const float BodyMargin = 10f;
    public const float MinBody = 36f;

    public static uint? Choose(float x, float y, IEnumerable<PickCandidate> candidates, Func<uint, bool>? isCorpse = null)
    {
        PickCandidate? body = null, corpse = null, outline = null, point = null;
        float bodyScore = float.MaxValue, corpseScore = float.MaxValue, outlineArea = float.MaxValue, pointScore = float.MaxValue;
        foreach (var c in candidates)
        {
            switch (c.Shape)
            {
                case PickShape.Body:
                {
                    var box = BodyBox(c);
                    if (!Contains(box, x, y)) break;
                    float half = MathF.Max(1f, MathF.Sqrt(box.W * box.W + box.H * box.H) / 2);
                    float score = Distance(c.MiddleX, c.MiddleY, x, y) / half;
                    // A living monster anywhere under the cursor beats any corpse (it stands over its kills).
                    if (isCorpse?.Invoke(c.Guid) == true) { if (score < corpseScore) { corpseScore = score; corpse = c; } }
                    else if (score < bodyScore) { bodyScore = score; body = c; }
                    break;
                }
                case PickShape.Outline when c.Rect is { } r && Contains(Grow(r, 4), x, y):
                {
                    float area = MathF.Max(1f, r.W * r.H);
                    if (area < outlineArea) { outlineArea = area; outline = c; }
                    break;
                }
                default:
                {
                    float middle = Distance(MiddleOf(c), x, y);
                    float off = c.Rect is { } drawn ? OffBox(drawn, x, y) : middle;
                    if (off >= (c.Rect is null ? PointRadius : PointMargin)) break;
                    // Being on or near it counts most, then how near its middle: among a row of tokens, the one pointed at.
                    float score = off * 2 + middle;
                    if (score < pointScore) { pointScore = score; point = c; }
                    break;
                }
            }
        }
        body ??= corpse;
        // A monster or corpse under the cursor wins, unless something small sits right at the cursor.
        if (body is { } b && !(point is { } p && Beats(p, BodyBox(b), PointRadius / 4, x, y) && p.Depth <= b.Depth + Behind)) return b.Guid;
        // Someone right under the cursor (people, items) beats a large shape behind them; otherwise the shape wins.
        if (outline is { } o && !(point is { } q && Beats(q, o.Rect!.Value, PointRadius / 2, x, y))) return o.Guid;
        return point?.Guid ?? body?.Guid;
    }

    /// <summary>Whether the cursor is right on a small thing in front of a bigger one: inside its drawn box, or near its middle when that is unknown.</summary>
    private static bool Beats(PickCandidate small, (float X, float Y, float W, float H) big, float reach, float x, float y) =>
        small.Rect is { } r
            ? r.W * r.H < big.W * big.H && (Contains(r, x, y) || Distance(MiddleOf(small), x, y) <= reach)
            : Distance(MiddleOf(small), x, y) <= reach;

    private static (float X, float Y) MiddleOf(PickCandidate c) =>
        c.Rect is { } r ? (r.X + r.W / 2, r.Y + r.H / 2) : (c.MiddleX, c.MiddleY);

    /// <summary>How far a spot is outside a box, in pixels; 0 inside it.</summary>
    private static float OffBox((float X, float Y, float W, float H) r, float x, float y) =>
        Distance((Math.Clamp(x, r.X, r.X + r.W), Math.Clamp(y, r.Y, r.Y + r.H)), x, y);

    /// <summary>A body's clickable box: its drawn box grown by the margin, at least <see cref="MinBody"/> each way; round its middle when the box is unknown.</summary>
    public static (float X, float Y, float W, float H) BodyBox(PickCandidate c)
    {
        var r = c.Rect ?? (c.MiddleX, c.MiddleY, 0f, 0f);
        r = Grow(r, BodyMargin);
        if (r.W < MinBody) r = (r.X - (MinBody - r.W) / 2, r.Y, MinBody, r.H);
        if (r.H < MinBody) r = (r.X, r.Y - (MinBody - r.H) / 2, r.W, MinBody);
        return r;
    }

    private static (float X, float Y, float W, float H) Grow((float X, float Y, float W, float H) r, float by) =>
        (r.X - by, r.Y - by, r.W + 2 * by, r.H + 2 * by);

    private static bool Contains((float X, float Y, float W, float H) r, float x, float y) =>
        x >= r.X && x <= r.X + r.W && y >= r.Y && y <= r.Y + r.H;

    private static float Distance((float X, float Y) a, float x, float y) => Distance(a.X, a.Y, x, y);

    private static float Distance(float ax, float ay, float bx, float by) => MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
}
