using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Map;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// Distances and headings between AC positions (LifeTank's acLoc / clsNav.GetHeadingToWP).
/// LifeTank turned the landblock id and offsets into metres on one world grid; so does this,
/// through <see cref="Position.Global"/> (landblock x/y times 192 plus the local offset), so a
/// heading or distance across landblock edges comes out right. Indoor cells keep their
/// landblock's frame: inside one building or dungeon the same sum is consistent.
/// Headings are radians clockwise from north (0 north, pi/2 east), as <see cref="ISteering"/> takes them.
/// </summary>
public static class NavGeometry
{
    /// <summary>Horizontal distance in metres (LifeTank's Get2DRange).</summary>
    public static float Distance2D(Position a, Position b)
    {
        var d = Delta(a, b);
        return d.Length();
    }

    /// <summary>The heading to face at <paramref name="from"/> to look at <paramref name="to"/>.</summary>
    public static float HeadingTo(Position from, Position to)
    {
        var d = Delta(from, to);
        if (d.LengthSquared() < 1e-8f) return 0;
        return Normalize(MathF.Atan2(d.X, d.Y));
    }

    /// <summary>The signed turn (-pi..pi, positive clockwise / right) from <paramref name="heading"/> to <paramref name="wanted"/>.</summary>
    public static float TurnBetween(float heading, float wanted) => Wrap(wanted - heading);

    /// <summary>An angle wrapped into -pi..pi.</summary>
    public static float Wrap(float a) => MathF.Atan2(MathF.Sin(a), MathF.Cos(a));

    /// <summary>An angle wrapped into 0..2pi.</summary>
    public static float Normalize(float a)
    {
        a %= MathF.Tau;
        return a < 0 ? a + MathF.Tau : a;
    }

    /// <summary>Degrees (0..360, clockwise from north) for display.</summary>
    public static float Degrees(float heading) => Normalize(heading) * 180f / MathF.PI;

    /// <summary>The map coordinates text ("42.1N, 33.6E") of a position, as /loc shows it.</summary>
    public static string Coords(Position p) => MapCoordinates.FromGlobal(p.Global).ToString() + (p.IsIndoors ? " (in)" : "");

    /// <summary>A heading turned into a unit step (x east, y north).</summary>
    public static Vector2 Step(float heading) => new(MathF.Sin(heading), MathF.Cos(heading));

    /// <summary>
    /// <paramref name="start"/> moved <paramref name="distance"/> metres along <paramref name="heading"/>,
    /// carried into the neighbouring landblock when it crosses an edge (outdoor cells only).
    /// </summary>
    public static Position Move(Position start, float heading, float distance) => Offset(start, Step(heading) * distance);

    /// <summary><paramref name="start"/> shifted by <paramref name="d"/> metres (x east, y north), re-based onto the right landblock outdoors.</summary>
    public static Position Offset(Position start, Vector2 d)
    {
        var local = start.Local + new Vector3(d.X, d.Y, 0);
        if (start.IsIndoors) return start with { Local = local };
        int bx = start.LandblockX, by = start.LandblockY;
        while (local.X < 0 && bx > 0) { local.X += 192; bx--; }
        while (local.X >= 192 && bx < 0xFE) { local.X -= 192; bx++; }
        while (local.Y < 0 && by > 0) { local.Y += 192; by--; }
        while (local.Y >= 192 && by < 0xFE) { local.Y -= 192; by++; }
        int cx = Math.Clamp((int)(local.X / 24), 0, 7), cy = Math.Clamp((int)(local.Y / 24), 0, 7);
        uint cell = ((uint)bx << 24) | ((uint)by << 16) | (uint)(cx * 8 + cy + 1);
        return start with { Cell = cell, Local = local };
    }

    private static Vector2 Delta(Position a, Position b)
    {
        var ga = a.Global;
        var gb = b.Global;
        return new Vector2(gb.X - ga.X, gb.Y - ga.Y);
    }
}
