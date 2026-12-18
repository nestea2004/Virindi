using AcClient.Core.Net;

namespace AcClient.Core.Dat.Models;

/// <summary>Which BSP layout a tree uses; each stores progressively less per node.</summary>
internal enum BspType { Drawing, Physics, Cell }

/// <summary>
/// Skips over a serialized BSP tree. Renderers only need the polygons, so the tree is
/// validated structurally (known node tags) but not kept.
/// </summary>
internal static class BspTree
{
    private const int MaxDepth = 256;

    public static void Skip(ref PacketReader r, BspType type) => SkipNode(ref r, type, 0);

    private static void SkipNode(ref PacketReader r, BspType type, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("BSP tree is implausibly deep.");

        // The tag is four ASCII characters stored reversed, i.e. a little-endian uint 'LEAF'.
        string tag = Tag(r.ReadUInt32());
        switch (tag)
        {
            case "LEAF":
                r.Skip(4); // leaf index
                if (type == BspType.Physics)
                {
                    r.Skip(4 + 16); // solid flag, bounding sphere
                    SkipUShorts(ref r);
                }
                return;

            case "PORT":
                r.Skip(16); // splitting plane
                SkipNode(ref r, type, depth + 1);
                SkipNode(ref r, type, depth + 1);
                if (type == BspType.Drawing)
                {
                    r.Skip(16); // sphere
                    uint polys = r.ReadUInt32(), portals = r.ReadUInt32();
                    r.Skip(r.CheckedCount(polys, 2) * 2);
                    r.Skip(r.CheckedCount(portals, 4) * 4); // (short polygon, short portal) pairs
                }
                return;
        }

        r.Skip(16); // splitting plane: normal + distance
        switch (tag)
        {
            case "BPnn": case "BPIn": SkipNode(ref r, type, depth + 1); break;
            case "BpIN": case "BpnN": SkipNode(ref r, type, depth + 1); break;
            case "BPIN": case "BPnN": SkipNode(ref r, type, depth + 1); SkipNode(ref r, type, depth + 1); break;
            // Other 'B' tags (BpIn, BPOL, ...) have no children, as in ACE's default case.
            case ['B', ..]: break;
            default: throw new InvalidDataException($"Unknown BSP node tag '{tag}' at offset {r.Position - 20}.");
        }
        if (type == BspType.Cell) return;
        r.Skip(16); // bounding sphere
        if (type == BspType.Physics) return;
        SkipUShorts(ref r);
    }

    private static void SkipUShorts(ref PacketReader r) => r.Skip(r.CheckedCount(r.ReadUInt32(), 2) * 2);

    private static string Tag(uint value) => string.Create(4, value, static (s, v) =>
    {
        for (int i = 0; i < 4; i++) s[i] = (char)((v >> (24 - 8 * i)) & 0xFF);
    });
}
