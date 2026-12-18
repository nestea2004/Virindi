using AcClient.Core.Net;

namespace AcClient.Core.Dat.Models;

/// <summary>Which faces of a polygon are drawn (ACE's CullMode).</summary>
public enum SidesType
{
    /// <summary>Single-sided (value 0, named "Landblock" by ACE).</summary>
    Single = 0,
    /// <summary>Double-sided, both faces share the positive surface and UVs.</summary>
    Both = 1,
    /// <summary>Double-sided with a separate negative surface and UVs.</summary>
    Separate = 2,
    /// <summary>Value 3; not present in the retail portal dat. Treated as single-sided.</summary>
    CounterClockwise = 3,
}

/// <summary>Polygon stippling flags; only NoPos / NoNeg affect the layout.</summary>
[Flags]
public enum StipplingType : byte
{
    None = 0,
    Positive = 0x1,
    Negative = 0x2,
    NoPos = 0x4,
    NoNeg = 0x8,
    NoUVs = 0x14,
}

/// <summary>A convex polygon of a GfxObj, indexing the vertex array by vertex key.</summary>
public sealed class Polygon
{
    public StipplingType Stippling { get; init; }
    public SidesType Sides { get; init; }
    /// <summary>Index into the GfxObj's surface list for the front face.</summary>
    public short PosSurface { get; init; }
    /// <summary>Index into the surface list for the back face (equals PosSurface when Sides is Both).</summary>
    public short NegSurface { get; init; }
    public short[] VertexIds { get; init; } = [];
    /// <summary>Per-point index into each vertex's UV list for the front face (empty if NoPos).</summary>
    public byte[] PosUVIndices { get; init; } = [];
    /// <summary>Per-point UV indices for the back face (same array as PosUVIndices when Sides is Both).</summary>
    public byte[] NegUVIndices { get; init; } = [];

    /// <summary>True when the back face is drawn.</summary>
    public bool HasNegativeSide => Sides == SidesType.Both || (Sides == SidesType.Separate && (Stippling & StipplingType.NoNeg) == 0);

    internal static Polygon Read(ref PacketReader r)
    {
        int numPts = r.ReadByte();
        var stippling = (StipplingType)r.ReadByte();
        var sides = (SidesType)r.ReadInt32();
        short pos = (short)r.ReadUInt16();
        short neg = (short)r.ReadUInt16();

        var ids = new short[numPts];
        for (int i = 0; i < numPts; i++) ids[i] = (short)r.ReadUInt16();

        byte[] posUv = (stippling & StipplingType.NoPos) == 0 ? r.ReadBytes(numPts).ToArray() : [];
        byte[] negUv = sides == SidesType.Separate && (stippling & StipplingType.NoNeg) == 0 ? r.ReadBytes(numPts).ToArray() : [];
        if (sides == SidesType.Both) { neg = pos; negUv = posUv; }

        return new Polygon
        {
            Stippling = stippling, Sides = sides, PosSurface = pos, NegSurface = neg,
            VertexIds = ids, PosUVIndices = posUv, NegUVIndices = negUv,
        };
    }
}
