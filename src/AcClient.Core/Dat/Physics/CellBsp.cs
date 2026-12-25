using System.Numerics;
using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Physics;

/// <summary>
/// The "cell" BSP of an indoor cell structure: a tree of splitting planes whose front half-spaces
/// intersect to the cell's volume. Used to tell whether a point is inside the cell, as the client's
/// CellStruct::point_in_cell does (only the front branch is ever followed; behind any plane is outside).
/// </summary>
public sealed class CellBsp
{
    /// <summary>Points this close behind a plane still count as on it (ACE PhysicsGlobals.EPSILON).</summary>
    public const float Epsilon = 0.0002f;
    private const int MaxDepth = 256;

    // Null plane for a leaf (always inside).
    private readonly Vector3 _normal;
    private readonly float _d;
    private readonly bool _isLeaf;
    private readonly CellBsp? _front;

    private CellBsp(Vector3 normal, float d, bool isLeaf, CellBsp? front)
    {
        _normal = normal;
        _d = d;
        _isLeaf = isLeaf;
        _front = front;
    }

    /// <summary>True when a point in the cell's own space lies inside (or on the boundary of) the cell.</summary>
    public bool Contains(Vector3 point)
    {
        for (var node = this; ; node = node._front)
        {
            if (node._isLeaf) return true;
            if (Vector3.Dot(point, node._normal) + node._d < -Epsilon) return false;
            if (node._front is null) return true;
        }
    }

    /// <summary>The planes that bound the volume, facing in: the cell is what lies in front of them all.</summary>
    public IEnumerable<Plane> Sides()
    {
        for (var node = this; node is { _isLeaf: false }; node = node._front) yield return new Plane(node._normal, node._d);
    }

    /// <summary>Reads a cell-type BSP tree (no spheres or polygon lists). Throws <see cref="InvalidDataException"/> on bad tags.</summary>
    internal static CellBsp Read(ref PacketReader r) => ReadNode(ref r, 0);

    private static CellBsp ReadNode(ref PacketReader r, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("BSP tree is implausibly deep.");
        string tag = Tag(r.ReadUInt32());
        if (tag == "LEAF")
        {
            r.Skip(4); // leaf index
            return new CellBsp(default, 0, true, null);
        }

        var normal = r.ReadVector3();
        float d = r.ReadSingle();
        CellBsp? front = null;
        switch (tag)
        {
            case "PORT": case "BPIN": case "BPnN":
                front = ReadNode(ref r, depth + 1);
                ReadNode(ref r, depth + 1); // the back child is never consulted
                break;
            case "BPnn": case "BPIn": front = ReadNode(ref r, depth + 1); break;
            case "BpIN": case "BpnN": ReadNode(ref r, depth + 1); break;
            case ['B', ..]: break;
            default: throw new InvalidDataException($"Unknown BSP node tag '{tag}'.");
        }
        return new CellBsp(normal, d, false, front);
    }

    private static string Tag(uint value) => string.Create(4, value, static (s, v) =>
    {
        for (int i = 0; i < 4; i++) s[i] = (char)((v >> (24 - 8 * i)) & 0xFF);
    });
}
