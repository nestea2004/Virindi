using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Models;

/// <summary>GfxObj header flags (ACE GfxObjFlags).</summary>
[Flags]
public enum GfxObjFlags : uint
{
    None = 0,
    HasPhysics = 0x1,
    HasDrawing = 0x2,
    Unknown4 = 0x4,
    HasDIDDegrade = 0x8,
}

/// <summary>A vertex of a GfxObj: position, normal and any number of UV sets.</summary>
public readonly record struct ModelVertex(Vector3 Position, Vector3 Normal, Vector2[] UVs);

/// <summary>
/// A single rigid model (portal file 0x01xxxxxx): surfaces, a vertex array and polygons.
/// Physics polygons are kept (for collision); both BSP trees are read past.
/// </summary>
public sealed class GfxObj
{
    public uint Id { get; private init; }
    public GfxObjFlags Flags { get; private init; }
    /// <summary>Surface file ids (0x08xxxxxx); polygons index into this list.</summary>
    public IReadOnlyList<uint> Surfaces { get; private init; } = [];
    /// <summary>Vertices keyed by their id, as referenced by <see cref="Polygon.VertexIds"/>.</summary>
    public IReadOnlyDictionary<ushort, ModelVertex> Vertices { get; private init; } = new Dictionary<ushort, ModelVertex>();
    /// <summary>Collision polygons keyed by polygon id (empty unless HasPhysics); they index <see cref="Vertices"/>.</summary>
    public IReadOnlyDictionary<ushort, Polygon> PhysicsPolygons { get; private init; } = new Dictionary<ushort, Polygon>();
    public int PhysicsPolygonCount => PhysicsPolygons.Count;
    public Vector3 SortCenter { get; private init; }
    /// <summary>Drawing polygons keyed by polygon id.</summary>
    public IReadOnlyDictionary<ushort, Polygon> Polygons { get; private init; } = new Dictionary<ushort, Polygon>();
    /// <summary>Degrade (LOD) table id, or 0.</summary>
    public uint DIDDegrade { get; private init; }
    /// <summary>Bytes left unread after the known fields (0 for a well-formed file).</summary>
    internal int TrailingBytes { get; private init; }

    /// <summary>Parses a GfxObj file. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static GfxObj Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        var flags = (GfxObjFlags)r.ReadUInt32();

        int surfaceCount = r.CheckedCount(r.ReadCompressedUInt32(), 4);
        var surfaces = new uint[surfaceCount];
        for (int i = 0; i < surfaceCount; i++) surfaces[i] = r.ReadUInt32();

        var vertices = ReadVertexArray(ref r);

        var physicsPolys = new Dictionary<ushort, Polygon>();
        if ((flags & GfxObjFlags.HasPhysics) != 0)
        {
            physicsPolys = ReadPolygons(ref r);
            BspTree.Skip(ref r, BspType.Physics);
        }

        var sortCenter = r.ReadVector3();

        var polygons = new Dictionary<ushort, Polygon>();
        if ((flags & GfxObjFlags.HasDrawing) != 0)
        {
            polygons = ReadPolygons(ref r);
            BspTree.Skip(ref r, BspType.Drawing);
        }

        uint degrade = (flags & GfxObjFlags.HasDIDDegrade) != 0 ? r.ReadUInt32() : 0;

        return new GfxObj
        {
            Id = id, Flags = flags, Surfaces = surfaces, Vertices = vertices,
            PhysicsPolygons = physicsPolys, SortCenter = sortCenter, Polygons = polygons, DIDDegrade = degrade,
            TrailingBytes = r.Remaining,
        };
    }

    /// <summary>CVertexArray: int vertex type (always 1), uint count, then (ushort key, SWVertex) each.</summary>
    private static Dictionary<ushort, ModelVertex> ReadVertexArray(ref PacketReader r)
    {
        int vertexType = r.ReadInt32();
        if (vertexType != 1) throw new InvalidDataException($"Unsupported vertex type {vertexType}.");
        int count = r.CheckedCount(r.ReadUInt32(), 2 + 2 + 24);
        var vertices = new Dictionary<ushort, ModelVertex>(count);
        for (int i = 0; i < count; i++)
        {
            ushort key = r.ReadUInt16();
            int uvCount = r.ReadUInt16();
            var position = r.ReadVector3();
            var normal = r.ReadVector3();
            var uvs = new Vector2[uvCount];
            for (int u = 0; u < uvCount; u++) uvs[u] = new Vector2(r.ReadSingle(), r.ReadSingle());
            vertices[key] = new ModelVertex(position, normal, uvs);
        }
        return vertices;
    }

    /// <summary>Smart array of (ushort key, Polygon).</summary>
    private static Dictionary<ushort, Polygon> ReadPolygons(ref PacketReader r)
    {
        int count = r.CheckedCount(r.ReadCompressedUInt32(), 2 + 12);
        var polygons = new Dictionary<ushort, Polygon>(count);
        for (int i = 0; i < count; i++)
        {
            ushort key = r.ReadUInt16();
            polygons[key] = Polygon.Read(ref r);
        }
        return polygons;
    }
}
