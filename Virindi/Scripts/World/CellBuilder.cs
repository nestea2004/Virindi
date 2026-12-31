using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Scenery;
using Godot;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>
/// Builds the indoor cells of a landblock (building interiors, dungeons) as Godot nodes: one
/// MeshInstance3D per cell at its frame, plus each cell's static objects. Everything is
/// landblock-local, in the same space as <see cref="Terrain"/>'s per-landblock node.
/// <see cref="AddCollision"/> adds the cells' walls and floors (and their static objects) to a body.
/// </summary>
public sealed class CellBuilder
{
    private readonly CellLibrary _cells;
    private readonly ModelCache _models;
    private readonly TextureCache _textures;
    private readonly Dictionary<ModelMesh, ArrayMesh?> _meshes = new(ReferenceEqualityComparer.Instance);
    private readonly DatCollection _dats;
    private CollisionCache? _collision;
    private readonly InteriorLod _lod;

    public CellBuilder(DatCollection dats, ModelCache models, TextureCache textures)
    {
        _dats = dats;
        _cells = new CellLibrary(dats);
        _models = models;
        _textures = textures;
        _lod = new InteriorLod(models, textures.Library, textures.Surface);
    }

    /// <summary>The underlying loader (cell data, failure reasons).</summary>
    public CellLibrary Library => _cells;

    /// <summary>Collision shapes for cells and everything else (one cache per builder, shared with <see cref="Terrain"/>).</summary>
    public CollisionCache Collision => _collision ??= new CollisionCache(_dats);

    /// <summary>
    /// Adds every indoor cell of the landblock to a static body (<see cref="CollisionCache.NewRoomBody"/>), and the
    /// objects in them to another. Returns the cells added.
    /// </summary>
    public int AddCollision(StaticBody3D rooms, StaticBody3D objects, int lbX, int lbY)
    {
        int added = 0;
        foreach (var (cell, _) in _cells.GetCells(lbX, lbY))
        {
            if (_cells.GetStructure(cell) is { } structure
                && Collision.AddCell(rooms, structure, PlacementOf(cell.Frame), $"Cell {cell.Id & 0xFFFF:X4}"))
                added++;
            foreach (var placed in cell.StaticObjects)
                Collision.AddObject(objects, placed.ModelId, PlacementOf(placed.Frame));
        }
        return added;
    }

    internal static Transform3D PlacementOf(PartFrame frame)
    {
        var o = frame.Origin;
        var q = frame.Orientation;
        var rotation = q.LengthSquared() > 1e-8f ? new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized() : Quaternion.Identity;
        return new Transform3D(new Basis(rotation), new Vector3(o.X, o.Z, -o.Y));
    }

    /// <summary>How far (m) interiors are drawn above where the dats put them.</summary>
    public const float FloorLift = 0.04f;

    /// <summary>A node holding every indoor cell of the landblock, or null when it has none.</summary>
    public Node3D? Build(int lbX, int lbY)
    {
        if (CreateRoot(lbX, lbY) is not { } root) return null;
        foreach (var _ in Fill(root, lbX, lbY)) { }
        return root;
    }

    /// <summary>The empty node interiors go under, or null when the landblock has no cells; <see cref="Fill"/> adds them.
    /// With <paramref name="culling"/>, rooms out of sight are hidden.</summary>
    public Node3D? CreateRoot(int lbX, int lbY, RoomCulling? culling = null, bool dungeon = false)
    {
        var cells = _cells.GetCells(lbX, lbY);
        if (cells.Count == 0) return null;
        var info = _dats.GetLandblockInfo(lbX, lbY);
        // A room that couldn't be read may be the way to others: hide none then.
        if (cells.Count != info?.NumCells) culling = null;
        // A dungeon with no way outdoors at all, even on flat sea-level terrain.
        dungeon = dungeon && info is { Buildings.Count: 0 }
            && !cells.Any(c => c.Cell.SeenOutside || c.Cell.Portals.Any(p => p.LeadsOutside));
        // Building floors sit exactly at ground level in the dats, so the landscape z-fought with them
        // (grass flickering through the floor). Lift the interiors a hair: invisible, and it always wins.
        Node3D root = culling is not null ? new RoomBlock(culling, dungeon, cells.Select(c => c.Cell).ToList(), _cells.GetStructure,
            info!.Buildings.Select(b => _models.Get(b.ModelId) is { } shell ? PlacementOf(new PartFrame(b.Origin, b.Orientation)) * shell.GetAabb() : default).Where(b => b.HasSurface()),
            p => Underground(lbX, lbY, p)) : new Node3D();
        root.Name = "Cells";
        root.Position = new Vector3(0, FloorLift, 0);
        return root;
    }

    /// <summary>Whether a point (AC axes, from the landblock's corner; it may be past its edges) is under the landscape. Off the map counts as under.</summary>
    private bool Underground(int lbX, int lbY, SysVector3 p)
    {
        int bx = lbX + (int)MathF.Floor(p.X / Landblock.Size), by = lbY + (int)MathF.Floor(p.Y / Landblock.Size);
        return _dats.GetLandblock(bx, by) is not { } land
            || p.Z < TerrainGeometry.Height(land, _dats.Region, p.X - (bx - lbX) * Landblock.Size, p.Y - (by - lbY) * Landblock.Size);
    }

    /// <summary>Adds the landblock's cells to <paramref name="root"/> one at a time, yielding after each (to spread the work over frames).</summary>
    public IEnumerable<bool> Fill(Node3D root, int lbX, int lbY, bool useLod = false)
    {
        foreach (var (cell, model) in _cells.GetCells(lbX, lbY))
        {
            var mesh = model is null ? null : MeshFor(model);
            var block = root as RoomBlock;
            Node3D visuals = block?.AddRoom(cell) ?? root;
            var distant = useLod && model is not null ? _lod.Build(cell, model) : null;
            if (distant is not null)
            {
                visuals.AddChild(distant);
                visuals = distant;
            }
            if (mesh is not null)
            {
                var shell = Place(new MeshInstance3D { Mesh = mesh, Layers = 1 | DungeonLight.RoomLayer, Name = $"Cell {cell.Id & 0xFFFF:X4}" }, cell.Frame);
                visuals.AddChild(shell);
                if (distant is not null) shell.VisibilityParent = "..";
            }

            // Static objects' frames are landblock-local, not relative to the cell.
            foreach (var placed in cell.StaticObjects)
            {
                // Rooms with a view outside have the day's light too, so their lamps matter most at night.
                if (placed.ModelId >> 24 == 0x02 && _models.Library.GetSetup(placed.ModelId) is { Lights.Count: > 0 } lamp)
                {
                    var holder = Place(new Node3D { Name = "Lights" }, placed.Frame);
                    foreach (var light in lamp.Lights) holder.AddChild(LampShadows.Mark(cell.SeenOutside ? DungeonLight.MakeTown(light, indoors: true) : DungeonLight.Make(light)));
                    root.AddChild(holder);
                }
                if (_models.GetFurnishing(placed.ModelId) is not { } objMesh) continue;
                var item = Place(new MeshInstance3D { Mesh = objMesh, Layers = 1 | DungeonLight.RoomLayer }, placed.Frame);
                if (block?.TakeLoose(cell, item, item.Transform * objMesh.GetAabb()) == true)
                {
                    if (distant is not null) item.VisibilityRangeEnd = distant.VisibilityRangeBegin;
                    continue;
                }
                visuals.AddChild(item);
                if (distant is not null) item.VisibilityParent = "..";
            }
            yield return true;
        }
    }

    /// <summary>Sets a node's transform from an AC frame (x east, y north, z up) in Godot axes.</summary>
    private static T Place<T>(T node, PartFrame frame) where T : Node3D
    {
        var o = frame.Origin;
        var q = frame.Orientation;
        node.Position = new Vector3(o.X, o.Z, -o.Y);
        node.Quaternion = q.LengthSquared() > 1e-8f ? new Quaternion(q.X, q.Z, -q.Y, q.W).Normalized() : Quaternion.Identity;
        return node;
    }

    /// <summary>One ArrayMesh per distinct cell shape, a surface per AC surface id.</summary>
    public ArrayMesh? MeshFor(ModelMesh model)
    {
        if (_meshes.TryGetValue(model, out var cached)) return cached;
        var mesh = new ArrayMesh();
        // Cell vertex normals are corner averages: flat faces are lit flat.
        foreach (var surface in MeshSurface.Of(model, faces: true)) surface.AddTo(mesh, _textures.Surface(surface.SurfaceId));
        return _meshes[model] = mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    private static Vector3 ToGodot(SysVector3 v) => new(v.X, v.Z, -v.Y);
}
