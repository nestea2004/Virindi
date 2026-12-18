using System.Numerics;

namespace AcClient.Core.World.Movement;

/// <summary>
/// Outdoor cell ids. A landblock is 192 m square and split into 8×8 cells of 24 m; outdoor cells
/// are numbered 1..64 column by column: index = cx * 8 + cy + 1. The full id is
/// (landblock x &lt;&lt; 24) | (landblock y &lt;&lt; 16) | index.
/// </summary>
public static class OutdoorCells
{
    public const float LandblockSize = 192f;
    public const float CellSize = 24f;

    /// <summary>The outdoor cell id holding a landblock-local x/y.</summary>
    public static uint CellId(int landblockX, int landblockY, float localX, float localY)
    {
        int cx = Math.Clamp((int)MathF.Floor(localX / CellSize), 0, 7);
        int cy = Math.Clamp((int)MathF.Floor(localY / CellSize), 0, 7);
        return ((uint)landblockX << 24) | ((uint)landblockY << 16) | (uint)(cx * 8 + cy + 1);
    }

    /// <summary>Turns a whole-world point (AC axes) into an outdoor position with the given rotation.</summary>
    public static Position FromGlobal(Vector3 global, Quaternion rotation)
    {
        int bx = Math.Clamp((int)MathF.Floor(global.X / LandblockSize), 0, 254);
        int by = Math.Clamp((int)MathF.Floor(global.Y / LandblockSize), 0, 254);
        var local = new Vector3(global.X - bx * LandblockSize, global.Y - by * LandblockSize, global.Z);
        return new Position(CellId(bx, by, local.X, local.Y), local, rotation);
    }

    /// <summary>The rotation AC uses for a heading (radians clockwise from north): a turn about z.</summary>
    public static Quaternion RotationFor(float heading) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -heading);
}
