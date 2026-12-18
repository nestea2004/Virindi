using System.Numerics;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Physics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Cells;

/// <summary>
/// The shape of an indoor cell: a vertex array and drawing polygons (whose surface indices
/// refer to the owning <see cref="EnvCell"/>'s surface list), plus the ids of the polygons that
/// are portals to neighbouring cells, the collision (physics) polygons and the cell BSP that
/// says which points are inside. The physics and drawing BSP trees are read past.
/// </summary>
public sealed class CellStruct
{
    public IReadOnlyDictionary<ushort, ModelVertex> Vertices { get; private init; } = new Dictionary<ushort, ModelVertex>();
    /// <summary>Drawing polygons keyed by polygon id.</summary>
    public IReadOnlyDictionary<ushort, Polygon> Polygons { get; private init; } = new Dictionary<ushort, Polygon>();
    /// <summary>Ids of the polygons that are portals (openings to other cells).</summary>
    public IReadOnlyList<ushort> PortalPolygons { get; private init; } = [];
    /// <summary>Collision polygons keyed by polygon id, in cell space; they index <see cref="Vertices"/>.</summary>
    public IReadOnlyDictionary<ushort, Polygon> PhysicsPolygons { get; private init; } = new Dictionary<ushort, Polygon>();
    public int PhysicsPolygonCount => PhysicsPolygons.Count;
    /// <summary>The cell's volume as a BSP (see <see cref="PointInCell"/>).</summary>
    public CellBsp? CellBsp { get; private init; }

    /// <summary>True when a point in the cell's own space is inside the cell (client CellStruct::point_in_cell).</summary>
    public bool PointInCell(System.Numerics.Vector3 cellLocal) => CellBsp?.Contains(cellLocal) ?? false;

    internal static CellStruct Read(ref PacketReader r)
    {
        uint numPolygons = r.ReadUInt32();
        uint numPhysics = r.ReadUInt32();
        uint numPortals = r.ReadUInt32();

        var vertices = ReadVertexArray(ref r);
        var polygons = ReadPolygons(ref r, numPolygons);

        var portals = new ushort[r.CheckedCount(numPortals, 2)];
        for (int i = 0; i < portals.Length; i++) portals[i] = r.ReadUInt16();
        r.Align();

        var cellBsp = CellBsp.Read(ref r);
        var physics = ReadPolygons(ref r, numPhysics);
        BspTree.Skip(ref r, BspType.Physics);
        if (r.ReadUInt32() != 0) BspTree.Skip(ref r, BspType.Drawing);
        r.Align();

        return new CellStruct { Vertices = vertices, Polygons = polygons, PortalPolygons = portals, PhysicsPolygons = physics, CellBsp = cellBsp };
    }

    /// <summary>CVertexArray, as in GfxObj: int type (1), uint count, then (ushort key, vertex) each.</summary>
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

    /// <summary>A plain-count list of (ushort key, Polygon).</summary>
    private static Dictionary<ushort, Polygon> ReadPolygons(ref PacketReader r, uint count)
    {
        int n = r.CheckedCount(count, 2 + 12);
        var polygons = new Dictionary<ushort, Polygon>(n);
        for (int i = 0; i < n; i++)
        {
            ushort key = r.ReadUInt16();
            polygons[key] = Polygon.Read(ref r);
        }
        return polygons;
    }
}
