using System.Numerics;

namespace AcClient.Core.Dat.Scenery;

/// <summary>A client-generated scenery object (tree, bush, rock...) in landblock-local AC axes.</summary>
/// <param name="ModelId">GfxObj (0x01) or Setup (0x02).</param>
/// <param name="Origin">Position relative to the landblock's south-west corner; z is the ground height.</param>
/// <param name="Scale">Uniform scale to apply to the model.</param>
public readonly record struct SceneryObject(uint ModelId, Vector3 Origin, Quaternion Orientation, float Scale);

/// <summary>
/// Recreates the scenery the retail client grows on outdoor terrain. Each terrain vertex's
/// terrain type and 5-bit scenery index pick a scene type from the Region; pseudo-random
/// functions of the vertex's global cell coordinates then choose a scene and, for each of its
/// objects, whether it appears and its displacement, heading and scale. Objects on roads, on
/// unsuitable slopes, in cells holding a building, or poking out of the landblock are dropped,
/// as are weenie objects (the server spawns those).
/// </summary>
public sealed class SceneryGenerator
{
    private const double ToUnit = 2.3283064e-10; // 2^-32, as the client writes it
    private const float RoadWidth = 5f;
    private const int Side = Landblock.VerticesPerSide;
    private const int CellsPerSide = Side - 1;

    private readonly DatCollection _dats;
    private readonly SceneryRegion _region;
    private readonly Dictionary<uint, Scene?> _scenes = new();
    private readonly Dictionary<uint, ModelBounds> _bounds = new();

    public SceneryGenerator(DatCollection dats)
    {
        _dats = dats;
        _region = SceneryRegion.Parse(dats.Portal.Read(Region.FileId)
            ?? throw new InvalidDataException("client_portal.dat has no Region."));
    }

    /// <summary>The scene tables read from the Region.</summary>
    public SceneryRegion Tables => _region;

    /// <summary>The scenery of one landblock; empty if the landblock does not exist. Thread-safe.</summary>
    public IReadOnlyList<SceneryObject> Generate(int landblockX, int landblockY)
    {
        var block = _dats.GetLandblock(landblockX, landblockY);
        if (block is null) return [];

        var buildingCells = BuildingCells(landblockX, landblockY);
        var result = new List<SceneryObject>();
        uint blockCellX = (uint)landblockX * CellsPerSide, blockCellY = (uint)landblockY * CellsPerSide;

        for (int vx = 0; vx < Side; vx++)
        for (int vy = 0; vy < Side; vy++)
        {
            ushort word = block.Terrain[vx * Side + vy];
            var scenes = _region.ScenesFor((word >> 2) & 0x1F, word >> 11);
            if (scenes.Count == 0) continue;

            uint gx = blockCellX + (uint)vx, gy = blockCellY + (uint)vy;
            uint pick = unchecked(gy * (712977289u * gx + 1813693831u) - 1109124029u * gx + 2139937281u);
            int sceneIndex = (int)(scenes.Count * (pick * ToUnit));
            if (sceneIndex >= scenes.Count) sceneIndex = 0;
            if (GetScene(scenes[sceneIndex]) is not { } scene) continue;

            for (uint j = 0; j < scene.Objects.Count; j++)
            {
                var desc = scene.Objects[(int)j];
                if (desc.WeenieObject != 0) continue;
                if (Random(gx, gy, j, 23399) >= desc.Frequency) continue;

                var offset = Displace(desc, gx, gy, j);
                float lx = vx * Landblock.CellSize + offset.X;
                float ly = vy * Landblock.CellSize + offset.Y;
                if (lx < 0 || ly < 0 || lx >= Landblock.Size || ly >= Landblock.Size) continue;
                if (OnRoad(block, lx, ly)) continue;
                if (buildingCells.Contains((int)(lx / Landblock.CellSize) * CellsPerSide + (int)(ly / Landblock.CellSize))) continue;

                var (height, normal) = TerrainGeometry.Sample(block, _dats.Region, lx, ly);
                if (normal.Z < desc.MinSlope || normal.Z > desc.MaxSlope) continue;

                var origin = new Vector3(lx, ly, height);
                var orientation = desc.Align != 0
                    ? Heading(desc.BaseOrientation, HeadingOf(-normal))
                    : desc.MaxRotation > 0
                        ? Heading(desc.BaseOrientation, (float)(Random(gx, gy, j, 63127) * desc.MaxRotation))
                        : desc.BaseOrientation;
                if (!GetBounds(desc.ObjectId).WithinBlock(origin, orientation)) continue;

                result.Add(new SceneryObject(desc.ObjectId, origin, orientation, Scale(desc, gx, gy, j)));
            }
        }
        return result;
    }

    /// <summary>
    /// The ground height (metres) at a landblock-local point, using AC's per-cell triangle split.
    /// Returns 0 for a missing landblock.
    /// </summary>
    public float GroundHeight(int lbX, int lbY, float localX, float localY) =>
        _dats.GetLandblock(lbX, lbY) is { } block ? TerrainGeometry.Height(block, _dats.Region, localX, localY) : 0f;

    /// <summary>The per-object pseudo-random number in [0, 1) the client derives with a given salt.</summary>
    private static double Random(uint gx, uint gy, uint j, uint salt) =>
        unchecked(1813693831u * gy - (j + salt) * (1360117743u * gy * gx + 1888038839u) - 1109124029u * gx) * ToUnit;

    /// <summary>The object's offset from its vertex: random displacement, then one of four quarter turns.</summary>
    private static Vector3 Displace(SceneObjectDesc desc, uint gx, uint gy, uint j)
    {
        var loc = desc.BaseOrigin;
        float x = desc.DisplaceX <= 0 ? loc.X : (float)(Random(gx, gy, j, 45773) * desc.DisplaceX + loc.X);
        float y = desc.DisplaceY <= 0 ? loc.Y : (float)(Random(gx, gy, j, 72719) * desc.DisplaceY + loc.Y);

        double quadrant = unchecked(1813693831u * gy - gx * (1870387557u * gy + 1109124029u) - 402451965u) * ToUnit;
        if (quadrant >= 0.75) return new Vector3(y, -x, loc.Z);
        if (quadrant >= 0.5) return new Vector3(-x, -y, loc.Z);
        if (quadrant >= 0.25) return new Vector3(-y, x, loc.Z);
        return new Vector3(x, y, loc.Z);
    }

    private static float Scale(SceneObjectDesc desc, uint gx, uint gy, uint j) =>
        desc.MinScale == desc.MaxScale
            ? desc.MaxScale
            : (float)(Math.Pow(desc.MaxScale / desc.MinScale, Random(gx, gy, j, 32593)) * desc.MinScale);

    /// <summary>
    /// The client's AFrame::set_heading: a compass heading (degrees clockwise from north) keeping
    /// the base orientation's tilt term, rebuilt as a fresh rotation.
    /// </summary>
    private static Quaternion Heading(Quaternion baseOrientation, float degrees)
    {
        var m = Matrix4x4.CreateFromQuaternion(baseOrientation);
        float rads = degrees * MathF.PI / 180f;
        var heading = new Vector3(MathF.Sin(rads), MathF.Cos(rads), m.M23 + m.M13);
        if (heading.LengthSquared() < 1e-8f) return baseOrientation;
        heading = Vector3.Normalize(heading);

        float zDeg = 450f - MathF.Atan2(heading.Y, heading.X) * 180f / MathF.PI;
        float zRot = -(zDeg % 360f) * MathF.PI / 180f;
        float xRot = MathF.Asin(heading.Z);
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(xRot, 0, zRot));
    }

    /// <summary>Compass heading of a vector's horizontal part, in degrees (0 when vertical).</summary>
    private static float HeadingOf(Vector3 v)
    {
        var flat = new Vector2(v.X, v.Y);
        if (flat.LengthSquared() < 1e-8f) return 0f;
        flat = Vector2.Normalize(flat);
        return (450f - MathF.Atan2(flat.Y, flat.X) * 180f / MathF.PI) % 360f;
    }

    /// <summary>
    /// The client's road test: within <see cref="RoadWidth"/> of the edge or corner a road vertex
    /// claims in this cell.
    /// </summary>
    private static bool OnRoad(Landblock block, float lx, float ly)
    {
        const float tile = Landblock.CellSize, rMin = RoadWidth, rMax = tile - RoadWidth;
        int x = (int)(lx / tile), y = (int)(ly / tile);
        bool r0 = block.IsRoadAt(x, y), r1 = block.IsRoadAt(x, y + 1);
        bool r2 = block.IsRoadAt(x + 1, y), r3 = block.IsRoadAt(x + 1, y + 1);
        if (!r0 && !r1 && !r2 && !r3) return false;

        float dx = lx - x * tile, dy = ly - y * tile;
        return (r0, r1, r2, r3) switch
        {
            (true, true, true, true) => true,
            (true, true, true, false) => dx < rMin || dy < rMin,
            (true, true, false, true) => dx < rMin || dy > rMax,
            (true, true, false, false) => dx < rMin,
            (true, false, true, true) => dx > rMax || dy < rMin,
            (true, false, true, false) => dy < rMin,
            (true, false, false, true) => Math.Abs(dx - dy) < rMin,
            (true, false, false, false) => dx + dy < rMin,
            (false, true, true, true) => dx > rMax || dy > rMax,
            (false, true, true, false) => Math.Abs(dx + dy - tile) < rMin,
            (false, true, false, true) => dy > rMax,
            (false, true, false, false) => tile + dx - dy < rMin,
            (false, false, true, true) => dx > rMax,
            (false, false, true, false) => tile - dx + dy < rMin,
            (false, false, false, true) => tile * 2f - dx - dy < rMin,
            _ => false,
        };
    }

    /// <summary>Cells (x * 8 + y) holding a building's origin; the client grows no scenery there.</summary>
    private HashSet<int> BuildingCells(int landblockX, int landblockY)
    {
        var cells = new HashSet<int>();
        if (_dats.GetLandblockInfo(landblockX, landblockY) is not { } info) return cells;
        foreach (var building in info.Buildings)
        {
            int cx = (int)MathF.Floor(building.Origin.X / Landblock.CellSize);
            int cy = (int)MathF.Floor(building.Origin.Y / Landblock.CellSize);
            if (cx is >= 0 and < CellsPerSide && cy is >= 0 and < CellsPerSide) cells.Add(cx * CellsPerSide + cy);
        }
        return cells;
    }

    private Scene? GetScene(uint id)
    {
        lock (_scenes)
        {
            if (_scenes.TryGetValue(id, out var cached)) return cached;
            Scene? scene = null;
            try { if (_dats.Portal.Read(id) is { } data) scene = Scene.Parse(data); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { }
            _scenes[id] = scene;
            return scene;
        }
    }

    private ModelBounds GetBounds(uint modelId)
    {
        lock (_bounds)
        {
            if (!_bounds.TryGetValue(modelId, out var bounds))
                _bounds[modelId] = bounds = ModelBounds.Load(_dats.Portal, modelId);
            return bounds;
        }
    }
}
