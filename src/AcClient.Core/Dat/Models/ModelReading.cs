using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Models;

/// <summary>Dat-format primitives shared by the model readers.</summary>
internal static class ModelReading
{
    /// <summary>
    /// AC's compressed count (used by "smart arrays"): 1 byte below 0x80, 2 bytes below 0x4000,
    /// otherwise 4 bytes (two high bytes then a ushort low word).
    /// </summary>
    public static uint ReadCompressedUInt32(ref this PacketReader r)
    {
        byte b0 = r.ReadByte();
        if ((b0 & 0x80) == 0) return b0;
        byte b1 = r.ReadByte();
        if ((b0 & 0x40) == 0) return (uint)(((b0 & 0x7F) << 8) | b1);
        ushort low = r.ReadUInt16();
        return ((uint)(((b0 & 0x3F) << 8) | b1) << 16) | low;
    }

    public static Vector3 ReadVector3(ref this PacketReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    /// <summary>A frame: origin, then a quaternion stored W, X, Y, Z.</summary>
    public static PartFrame ReadFrame(ref this PacketReader r)
    {
        var origin = r.ReadVector3();
        float w = r.ReadSingle(), x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        return new PartFrame(origin, new Quaternion(x, y, z, w));
    }

    /// <summary>Reads a count and fails fast if it obviously cannot fit in what's left.</summary>
    public static int CheckedCount(ref this PacketReader r, uint count, int minBytesEach)
    {
        if (count > int.MaxValue || (long)count * minBytesEach > r.Remaining)
            throw new InvalidDataException($"Count {count} at offset {r.Position} exceeds the remaining {r.Remaining} bytes.");
        return (int)count;
    }
}

/// <summary>A position and orientation in AC space (x east, y north, z up).</summary>
public readonly record struct PartFrame(Vector3 Origin, Quaternion Orientation)
{
    public static PartFrame Identity => new(Vector3.Zero, Quaternion.Identity);

    /// <summary>Row-vector (System.Numerics) matrix: scale, then rotate, then translate.</summary>
    public Matrix4x4 ToMatrix(Vector3 scale)
    {
        var q = Orientation.LengthSquared() > 1e-8f ? Quaternion.Normalize(Orientation) : Quaternion.Identity;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(Origin);
    }
}
