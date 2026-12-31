using System.Numerics;
using AcClient.Core.Net;

namespace AcClient.Core.Dat;

/// <summary>A model placed in a landblock: its id (0x01 GfxObj or 0x02 Setup) and where it stands.</summary>
public readonly record struct PlacedModel(uint ModelId, Vector3 Origin, Quaternion Orientation);

/// <summary>
/// The fixed contents of a landblock (cell dat 0xXXYYFFFE): static objects such as rocks, wells
/// and signposts, and building shells. Positions are relative to the landblock's south-west corner,
/// in AC axes (x east, y north, z up, z absolute).
/// </summary>
public sealed class LandblockInfo
{
    public static uint FileId(int x, int y) => (uint)(x << 24 | y << 16 | 0xFFFE);

    public uint NumCells { get; private init; }
    public IReadOnlyList<PlacedModel> Objects { get; private init; } = [];
    public IReadOnlyList<PlacedModel> Buildings { get; private init; } = [];
    /// <summary>
    /// Low words of the indoor cells that can be seen from outside through the buildings' doors and
    /// windows: what each opening leads to, and what the dats say shows from there.
    /// </summary>
    public IReadOnlySet<ushort> SeenFromOutside { get; private init; } = new HashSet<ushort>();

    /// <summary>
    /// Outdoor cells only some may enter (a mansion's grounds): the cell's id, and the guid of the
    /// house that says who.
    /// </summary>
    public IReadOnlyDictionary<uint, uint> Restrictions { get; private init; } = new Dictionary<uint, uint>();

    /// <summary>Parses what it can; a damaged building list still leaves the static objects.</summary>
    public static LandblockInfo Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // id
        uint numCells = r.ReadUInt32();

        var objects = new List<PlacedModel>();
        uint count = r.ReadUInt32();
        for (int i = 0; i < count; i++) objects.Add(ReadPlaced(ref r));

        var buildings = new List<PlacedModel>();
        var seen = new HashSet<ushort>();
        var restrictions = new Dictionary<uint, uint>();
        try
        {
            int numBuildings = r.ReadUInt16();
            int packMask = r.ReadUInt16();
            for (int i = 0; i < numBuildings; i++)
            {
                buildings.Add(ReadPlaced(ref r));
                r.ReadUInt32(); // number of leaves
                uint portals = r.ReadUInt32();
                for (int p = 0; p < portals; p++)
                {
                    r.ReadUInt16(); // flags
                    seen.Add(r.ReadUInt16()); // other cell
                    r.ReadUInt16(); // other portal
                    int stabs = r.ReadUInt16();
                    for (int s = 0; s < stabs; s++) seen.Add(r.ReadUInt16());
                    r.Align();
                }
            }
            if ((packMask & 1) != 0)
            {
                int restricted = r.ReadUInt16();
                r.ReadUInt16(); // bucket count
                for (int i = 0; i < restricted; i++)
                {
                    uint cell = r.ReadUInt32();
                    restrictions[cell] = r.ReadUInt32();
                }
            }
        }
        catch (EndOfStreamException)
        {
            // Keep the buildings read so far.
        }

        return new LandblockInfo { NumCells = numCells, Objects = objects, Buildings = buildings, SeenFromOutside = seen, Restrictions = restrictions };
    }

    private static PlacedModel ReadPlaced(ref PacketReader r)
    {
        uint id = r.ReadUInt32();
        var origin = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        float w = r.ReadSingle(), x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        return new PlacedModel(id, origin, new Quaternion(x, y, z, w));
    }
}
