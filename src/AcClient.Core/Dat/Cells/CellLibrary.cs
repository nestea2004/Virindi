using System.Linq;
using AcClient.Core.Dat.Models;

namespace AcClient.Core.Dat.Cells;

/// <summary>An indoor cell together with its triangulated shape (null if the shape couldn't be built).</summary>
public sealed record LoadedCell(EnvCell Cell, ModelMesh? Mesh);

/// <summary>
/// Loads and caches the indoor cells of landblocks (building interiors and dungeons) and the
/// environments that shape them. Never throws on bad files: failures are left out (or null) and a
/// reason is recorded in <see cref="Failures"/>. Thread-safe.
/// </summary>
/// <remarks>
/// Meshes are in the cell's own space (AC axes, ModelMesh conventions); place them with
/// <see cref="EnvCell.Frame"/>. Static objects' frames are already landblock-local.
/// </remarks>
public sealed class CellLibrary
{
    private readonly Func<uint, byte[]?> _cell, _portal;
    private readonly Dictionary<uint, IReadOnlyList<LoadedCell>> _landblocks = new();
    private readonly Dictionary<uint, CellEnvironment?> _environments = new();
    private readonly Dictionary<(uint env, ushort structure, string surfaces), ModelMesh?> _meshes = new();
    private readonly Dictionary<uint, string> _failures = new();
    private readonly object _lock = new();

    public CellLibrary(DatCollection dats) : this(dats.Cell.Read, dats.Portal.Read) { }

    /// <summary>Uses any file sources (e.g. test fixtures) that return bytes by id, or null.</summary>
    public CellLibrary(Func<uint, byte[]?> cellRead, Func<uint, byte[]?> portalRead)
    {
        _cell = cellRead;
        _portal = portalRead;
    }

    /// <summary>Why each failed id (cell, environment or landblock info) could not be loaded.</summary>
    public IReadOnlyDictionary<uint, string> Failures { get { lock (_lock) return new Dictionary<uint, string>(_failures); } }

    public string? FailureReason(uint id) { lock (_lock) return _failures.GetValueOrDefault(id); }

    /// <summary>Every indoor cell of a landblock that could be read, in id order; empty when it has none.</summary>
    public IReadOnlyList<LoadedCell> GetCells(int lbX, int lbY)
    {
        uint key = (uint)(lbX << 8 | lbY);
        lock (_lock)
        {
            if (_landblocks.TryGetValue(key, out var cached)) return cached;
            var cells = new List<LoadedCell>();
            foreach (uint id in CellIds(lbX, lbY))
            {
                if (ReadCell(id) is not { } cell) continue;
                cells.Add(new LoadedCell(cell, MeshFor(cell)));
            }
            _landblocks[key] = cells;
            return cells;
        }
    }

    /// <summary>Every indoor cell of a landblock, without building meshes (for floor plans).</summary>
    public IReadOnlyList<EnvCell> ReadCells(int lbX, int lbY)
    {
        lock (_lock) return CellIds(lbX, lbY).Select(ReadCell).OfType<EnvCell>().ToList();
    }

    /// <summary>The parsed Environment (0x0D…), or null if missing or unparseable.</summary>
    public CellEnvironment? GetEnvironment(uint id)
    {
        lock (_lock)
        {
            if (_environments.TryGetValue(id, out var cached)) return cached;
            var env = Load(id, _portal, CellEnvironment.Parse);
            _environments[id] = env;
            return env;
        }
    }

    /// <summary>The structure (shape, physics polygons, cell BSP) a cell uses, or null if it can't be loaded.</summary>
    public CellStruct? GetStructure(EnvCell cell) =>
        GetEnvironment(cell.EnvironmentId)?.Structures.GetValueOrDefault(cell.CellStructure);

    /// <summary>The cell ids a landblock declares: NumCells from its LandblockInfo, counted from 0x0100.</summary>
    private IEnumerable<uint> CellIds(int lbX, int lbY)
    {
        uint infoId = LandblockInfo.FileId(lbX, lbY);
        var info = Load(infoId, _cell, LandblockInfo.Parse);
        uint count = Math.Min(info?.NumCells ?? 0, 0xFEFFu - EnvCell.FirstCell);
        uint baseId = (uint)(lbX << 24 | lbY << 16);
        for (uint i = 0; i < count; i++) yield return baseId | (EnvCell.FirstCell + i);
    }

    private EnvCell? ReadCell(uint id)
    {
        var cell = Load(id, _cell, EnvCell.Parse);
        if (cell is not null && cell.Id != id) { _failures[id] = $"file holds cell 0x{cell.Id:X8}"; return null; }
        return cell;
    }

    /// <summary>Triangulates a cell's structure with its own surfaces; cells sharing both share the mesh.</summary>
    private ModelMesh? MeshFor(EnvCell cell)
    {
        var key = (cell.EnvironmentId, cell.CellStructure, string.Join(',', cell.Surfaces));
        if (_meshes.TryGetValue(key, out var cached)) return cached;

        ModelMesh? mesh = null;
        if (GetEnvironment(cell.EnvironmentId) is not { } env)
            _failures[cell.Id] = $"environment 0x{cell.EnvironmentId:X8}: {FailureReason(cell.EnvironmentId)}";
        else if (!env.Structures.TryGetValue(cell.CellStructure, out var structure))
            _failures[cell.Id] = $"environment 0x{cell.EnvironmentId:X8} has no structure {cell.CellStructure}";
        else
        {
            // Portal polygons are the openings to other cells and outdoors. Doorways are marked
            // NoPos (invisible), and the mesh builder skips those; but some openings are drawn: the
            // Town Network's ceilings are portals into thin cap cells whose one polygon, the
            // portal back, is the visible ceiling. So portals are drawn exactly as marked.
            mesh = ModelMesh.Build(cell.EnvironmentId, cell.Surfaces, structure.Vertices, structure.Polygons.Values);
        }
        return _meshes[key] = mesh;
    }

    private T? Load<T>(uint id, Func<uint, byte[]?> read, Func<byte[], T> parse) where T : class
    {
        try
        {
            var data = read(id);
            if (data is null) { _failures[id] = "not in dat"; return null; }
            return parse(data);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            _failures[id] = $"{e.GetType().Name}: {e.Message}";
            return null;
        }
    }
}
