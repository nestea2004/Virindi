using System.Numerics;
using AcClient.Core.Dat.Cells;

namespace AcClient.Core.Dat.Physics;

/// <summary>
/// Says which indoor cell (building room or dungeon piece) a point is in, so the client can report
/// the right cell id to the server. Uses each cell's BSP volume (the client's point_in_cell),
/// checking the current cell first, then its portal neighbours, then every cell of the landblock
/// whose bounds hold the point. Thread-safe only as far as <see cref="CellLibrary"/> is; drive it from one thread.
/// </summary>
public sealed class CellLocator
{
    /// <summary>How far above the feet the point tested against cell volumes sits (metres).</summary>
    public const float ProbeHeight = 0.25f;
    private const float BoundsSlack = 0.5f;

    private readonly CellLibrary _cells;
    private readonly Dictionary<uint, Block> _blocks = new();

    public CellLocator(CellLibrary cells) => _cells = cells;

    /// <summary>
    /// The indoor cell id (0xXXYY01nn and up) holding feet position <paramref name="local"/>, or 0 when
    /// the player is outdoors. <paramref name="currentCell"/> is the cell last reported (outdoor or indoor);
    /// <paramref name="local"/> is relative to the south-west corner of <paramref name="currentCell"/>'s landblock.
    /// In a dungeon (current cell has no way outside) a point found in no cell keeps the current cell.
    /// </summary>
    public uint Locate(uint currentCell, Vector3 local)
    {
        int lbX = (int)(currentCell >> 24), lbY = (int)((currentCell >> 16) & 0xFF);
        var block = BlockFor(lbX, lbY);
        if (block.Cells.Count == 0) return 0;
        var p = local + new Vector3(0, 0, ProbeHeight);

        if ((currentCell & 0xFFFF) >= EnvCell.FirstCell && block.Cells.TryGetValue(currentCell, out var current))
        {
            if (current.Contains(p)) return currentCell;
            foreach (var portal in current.Cell.Portals)
            {
                if (portal.LeadsOutside) continue;
                uint other = (currentCell & 0xFFFF0000) | portal.OtherCellId;
                if (block.Cells.TryGetValue(other, out var next) && next.Contains(p)) return other;
            }
            if (Scan(block, p, entryOnly: false) is { } found) return found;
            // Lost between cells: stay put unless this cell opens onto the outdoors.
            return current.OpensOutside ? 0 : currentCell;
        }
        return Scan(block, p, entryOnly: true) ?? 0;
    }

    /// <summary>Any indoor cell of the landblock holding feet position <paramref name="local"/> (landblock-local), or 0.</summary>
    public uint Find(int lbX, int lbY, Vector3 local) =>
        Scan(BlockFor(lbX, lbY), local + new Vector3(0, 0, ProbeHeight), entryOnly: false) ?? 0;

    /// <summary>True when the landblock-local point is inside that cell's volume.</summary>
    public bool Contains(uint cellId, Vector3 landblockLocal) =>
        BlockFor((int)(cellId >> 24), (int)((cellId >> 16) & 0xFF)).Cells.TryGetValue(cellId, out var c) && c.Contains(landblockLocal);

    private static uint? Scan(Block block, Vector3 p, bool entryOnly)
    {
        foreach (var (id, cell) in block.Cells)
        {
            if (entryOnly && !cell.OpensOutside) continue;
            if (cell.Contains(p)) return id;
        }
        return null;
    }

    private Block BlockFor(int lbX, int lbY)
    {
        uint key = (uint)(lbX << 8 | lbY);
        if (_blocks.TryGetValue(key, out var block)) return block;
        var cells = new Dictionary<uint, Located>();
        foreach (var loaded in _cells.GetCells(lbX, lbY))
            if (_cells.GetStructure(loaded.Cell) is { CellBsp: not null } structure)
                cells[loaded.Cell.Id] = new Located(loaded.Cell, structure);
        return _blocks[key] = new Block(cells);
    }

    private sealed record Block(Dictionary<uint, Located> Cells);

    /// <summary>A cell with its inverse frame and landblock-local bounds, for quick rejection.</summary>
    private sealed class Located
    {
        private readonly CellStruct _structure;
        private readonly Vector3 _origin, _min, _max;
        private readonly Quaternion _inverse;

        public Located(EnvCell cell, CellStruct structure)
        {
            Cell = cell;
            _structure = structure;
            _origin = cell.Frame.Origin;
            var q = cell.Frame.Orientation.LengthSquared() > 1e-8f ? Quaternion.Normalize(cell.Frame.Orientation) : Quaternion.Identity;
            _inverse = Quaternion.Conjugate(q);
            OpensOutside = cell.Portals.Any(p => p.LeadsOutside);

            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var v in structure.Vertices.Values)
            {
                var w = Vector3.Transform(v.Position, q) + _origin;
                min = Vector3.Min(min, w);
                max = Vector3.Max(max, w);
            }
            _min = min - new Vector3(BoundsSlack);
            _max = max + new Vector3(BoundsSlack);
        }

        public EnvCell Cell { get; }
        public bool OpensOutside { get; }

        public bool Contains(Vector3 p)
        {
            if (p.X < _min.X || p.Y < _min.Y || p.Z < _min.Z || p.X > _max.X || p.Y > _max.Y || p.Z > _max.Z) return false;
            return _structure.PointInCell(Vector3.Transform(p - _origin, _inverse));
        }
    }
}
