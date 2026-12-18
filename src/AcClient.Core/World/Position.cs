using System.Numerics;

namespace AcClient.Core.World;

/// <summary>
/// An AC position: a cell id (landblock in the top 16 bits) plus a frame local to that
/// landblock. AC is z-up with x east and y north; a landblock is 192 units square.
/// </summary>
public readonly record struct Position(uint Cell, Vector3 Local, Quaternion Rotation)
{
    public int LandblockX => (int)(Cell >> 24);
    public int LandblockY => (int)((Cell >> 16) & 0xFF);
    public bool IsIndoors => (Cell & 0xFFFF) >= 0x100;

    /// <summary>Position on the whole-world grid, in AC axes (x east, y north, z up).</summary>
    public Vector3 Global => new(LandblockX * 192f + Local.X, LandblockY * 192f + Local.Y, Local.Z);

    /// <summary>Heading in radians, 0 = north, increasing clockwise, as the compass reads it.</summary>
    public float Heading
    {
        get
        {
            var forward = Vector3.Transform(Vector3.UnitY, Rotation);
            return MathF.Atan2(forward.X, forward.Y);
        }
    }

    public override string ToString() => $"0x{Cell:X8} [{Local.X:0.0} {Local.Y:0.0} {Local.Z:0.0}]";
}
