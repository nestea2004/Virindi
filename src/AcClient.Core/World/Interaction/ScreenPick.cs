namespace AcClient.Core.World.Interaction;

/// <summary>How an object on screen can be clicked.</summary>
public enum PickShape
{
    /// <summary>Within a radius of its middle (items, NPCs, scenery).</summary>
    Point,
    /// <summary>Anywhere on its drawn outline: doors, portals, chests and the like (the smallest wins).</summary>
    Outline,
    /// <summary>Anywhere on its drawn body, with a margin: monsters and corpses, which win over everything else.</summary>
    Body,
}

/// <summary>One object as the cursor sees it: its drawn box on screen (if known) and its middle.</summary>
/// <param name="Rect">The drawn box: X, Y, width and height in screen pixels; null when it can't be told.</param>
public readonly record struct PickCandidate(uint Guid, PickShape Shape, float MiddleX, float MiddleY, (float X, float Y, float W, float H)? Rect);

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
    public const float BodyMargin = 10f;
    public const float MinBody = 36f;

    public static uint? Choose(float x, float y, IEnumerable<PickCandidate> candidates, Func<uint, bool>? isCorpse = null)
    {
        PickCandidate? body = null, corpse = null, outline = null, point = null;
        float bodyScore = float.MaxValue, corpseScore = float.MaxValue, outlineArea = float.MaxValue, pointDistance = PointRadius;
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
                    float d = Distance(c.MiddleX, c.MiddleY, x, y);
                    if (d < pointDistance) { pointDistance = d; point = c; }
                    break;
                }
            }
        }
        body ??= corpse;
        // A monster or corpse under the cursor wins, unless something small sits right at the cursor.
        if (body is { } b && (point is null || pointDistance > PointRadius / 4)) return b.Guid;
        // Someone right under the cursor (people, items) beats a large shape behind them; otherwise the shape wins.
        if (outline is { } o && (point is null || pointDistance > PointRadius / 2)) return o.Guid;
        return point?.Guid ?? body?.Guid;
    }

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

    private static float Distance(float ax, float ay, float bx, float by) => MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
}
