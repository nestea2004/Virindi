using AcClient.Core.Dat.Models;
using AcClient.Core.Net;

namespace AcClient.Core.Dat.Cells;

/// <summary>EnvCell header flags.</summary>
[Flags]
public enum EnvCellFlags : uint
{
    None = 0,
    /// <summary>The cell can be seen from outdoors (building interiors).</summary>
    SeenOutside = 0x1,
    HasStaticObjs = 0x2,
    HasWeenieObjs = 0x4,
    HasRestrictionObj = 0x8,
}

/// <summary>A connection from one cell's portal polygon to a neighbouring cell.</summary>
public readonly record struct CellPortal(ushort Flags, ushort PolygonId, ushort OtherCellId, ushort OtherPortalId)
{
    /// <summary>OtherCellId 0xFFFF means the portal leads outdoors.</summary>
    public bool LeadsOutside => OtherCellId == 0xFFFF;
}

/// <summary>A static object inside a cell: a model id (0x01 or 0x02) and its landblock-local frame.</summary>
public readonly record struct CellObject(uint ModelId, PartFrame Frame);

/// <summary>
/// One indoor cell (cell dat 0xXXYY0100 and up): a room or corridor piece. Its shape is a
/// <see cref="CellStruct"/> of an <see cref="CellEnvironment"/> (portal dat 0x0D…), placed at
/// <see cref="Frame"/> (landblock-local AC axes), and painted with <see cref="Surfaces"/>.
/// </summary>
public sealed class EnvCell
{
    /// <summary>The first indoor cell's low word; cells are numbered on from here.</summary>
    public const ushort FirstCell = 0x0100;

    public uint Id { get; private init; }
    public EnvCellFlags Flags { get; private init; }
    /// <summary>Surface ids (0x08…); the cell structure's polygons index into this list.</summary>
    public IReadOnlyList<uint> Surfaces { get; private init; } = [];
    /// <summary>Environment file id (0x0D…).</summary>
    public uint EnvironmentId { get; private init; }
    /// <summary>Key of the cell structure within the environment.</summary>
    public ushort CellStructure { get; private init; }
    /// <summary>Where the cell sits, relative to the landblock's south-west corner.</summary>
    public PartFrame Frame { get; private init; }
    public IReadOnlyList<CellPortal> Portals { get; private init; } = [];
    /// <summary>Low words of the cells that may be visible from this one.</summary>
    public IReadOnlyList<ushort> VisibleCells { get; private init; } = [];
    public IReadOnlyList<CellObject> StaticObjects { get; private init; } = [];
    public uint RestrictionObj { get; private init; }
    /// <summary>Bytes left unread after the known fields (0 for a well-formed file).</summary>
    internal int TrailingBytes { get; private init; }

    public bool SeenOutside => (Flags & EnvCellFlags.SeenOutside) != 0;

    /// <summary>Union this room's potential visibility into a landblock-local set. A missing
    /// visibility list is ambiguous, so the caller must draw the whole block in that case.</summary>
    public bool TryAddVisibleRooms(HashSet<ushort> rooms)
    {
        if (SeenOutside || VisibleCells.Count == 0) return false;
        rooms.Add((ushort)Id);
        rooms.UnionWith(VisibleCells);
        foreach (var portal in Portals)
        {
            if (portal.LeadsOutside) return false;
            rooms.Add(portal.OtherCellId);
        }
        return true;
    }

    /// <summary>Parses an EnvCell. Throws <see cref="InvalidDataException"/> or <see cref="EndOfStreamException"/> on bad data.</summary>
    public static EnvCell Parse(byte[] data)
    {
        var r = new PacketReader(data);
        uint id = r.ReadUInt32();
        var flags = (EnvCellFlags)r.ReadUInt32();
        r.ReadUInt32(); // the id again

        int numSurfaces = r.ReadByte();
        int numPortals = r.ReadByte();
        int numVisible = r.ReadUInt16();

        // Ids are stored as ushorts without their file-type byte.
        var surfaces = new uint[numSurfaces];
        for (int i = 0; i < numSurfaces; i++) surfaces[i] = 0x08000000u | r.ReadUInt16();
        uint environment = 0x0D000000u | r.ReadUInt16();
        ushort structure = r.ReadUInt16();
        var frame = r.ReadFrame();

        var portals = new CellPortal[numPortals];
        for (int i = 0; i < numPortals; i++)
            portals[i] = new CellPortal(r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16());

        var visible = new ushort[numVisible];
        for (int i = 0; i < numVisible; i++) visible[i] = r.ReadUInt16();

        var statics = new List<CellObject>();
        if ((flags & EnvCellFlags.HasStaticObjs) != 0)
        {
            int count = r.CheckedCount(r.ReadUInt32(), 4 + 28);
            for (int i = 0; i < count; i++) statics.Add(new CellObject(r.ReadUInt32(), r.ReadFrame()));
        }

        uint restriction = (flags & EnvCellFlags.HasRestrictionObj) != 0 ? r.ReadUInt32() : 0;

        return new EnvCell
        {
            Id = id, Flags = flags, Surfaces = surfaces, EnvironmentId = environment, CellStructure = structure,
            Frame = frame, Portals = portals, VisibleCells = visible, StaticObjects = statics,
            RestrictionObj = restriction, TrailingBytes = r.Remaining,
        };
    }
}
