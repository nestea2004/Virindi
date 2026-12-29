using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.Dat.Models;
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

    public CellBuilder(DatCollection dats, ModelCache models, TextureCache textures)
    {
        _dats = dats;
        _cells = new CellLibrary(dats);
        _models = models;
        _textures = textures;
    }

    /// <summary>The underlying loader (cell data, failure reasons).</summary>
    public CellLibrary Library => _cells;

    /// <summary>Collision shapes for cells and everything else (one cache per builder, shared with <see cref="Terrain"/>).</summary>
    public CollisionCache Collision => _collision ??= new CollisionCache(_dats);

    /// <summary>Adds every indoor cell of the landblock, and the objects in them, to a static body. Returns the cells added.</summary>
    public int AddCollision(StaticBody3D body, int lbX, int lbY)
    {
        int added = 0;
        foreach (var (cell, _) in _cells.GetCells(lbX, lbY))
        {
            if (_cells.GetStructure(cell) is { } structure
                && Collision.AddCell(body, structure, PlacementOf(cell.Frame), $"Cell {cell.Id & 0xFFFF:X4}"))
                added++;
            foreach (var placed in cell.StaticObjects)
                Collision.AddObject(body, placed.ModelId, PlacementOf(placed.Frame));
        }
        return added;
    }

    private static Transform3D PlacementOf(PartFrame frame)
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

    /// <summary>The empty node interiors go under, or null when the landblock has no cells; <see cref="Fill"/> adds them.</summary>
    public Node3D? CreateRoot(int lbX, int lbY)
    {
        if (_cells.GetCells(lbX, lbY).Count == 0) return null;
        // Building floors sit exactly at ground level in the dats, so the landscape z-fought with them
        // (grass flickering through the floor). Lift the interiors a hair: invisible, and it always wins.
        return new Node3D { Name = "Cells", Position = new Vector3(0, FloorLift, 0) };
    }

    /// <summary>Adds the landblock's cells to <paramref name="root"/> one at a time, yielding after each (to spread the work over frames).</summary>
    public IEnumerable<bool> Fill(Node3D root, int lbX, int lbY)
    {
        foreach (var (cell, model) in _cells.GetCells(lbX, lbY))
        {
            if (model is not null && MeshFor(model) is { } mesh)
                root.AddChild(Place(new MeshInstance3D { Mesh = mesh, Layers = 1 | DungeonLight.RoomLayer, Name = $"Cell {cell.Id & 0xFFFF:X4}" }, cell.Frame));

            // Static objects' frames are landblock-local, not relative to the cell.
            foreach (var placed in cell.StaticObjects)
            {
                // Rooms with a view outside have the day's light too, so their lamps matter most at night.
                if (placed.ModelId >> 24 == 0x02 && _models.Library.GetSetup(placed.ModelId) is { Lights.Count: > 0 } lamp)
                {
                    var holder = Place(new Node3D { Name = "Lights" }, placed.Frame);
                    foreach (var light in lamp.Lights) holder.AddChild(cell.SeenOutside ? DungeonLight.MakeTown(light, indoors: true) : DungeonLight.Make(light));
                    root.AddChild(holder);
                }
                if (_models.Get(placed.ModelId) is not { } objMesh) continue;
                root.AddChild(Place(new MeshInstance3D { Mesh = objMesh, Layers = 1 | DungeonLight.RoomLayer }, placed.Frame));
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
        foreach (var sub in model.Submeshes)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            // AC front faces are counter-clockwise; Godot's are clockwise, so emit c, b, a.
            for (int i = 0; i + 2 < sub.Indices.Count; i += 3)
            {
                // Cell vertex normals are corner averages: light flat faces flat (see CellNormals).
                bool flat = CellNormals.UseFaceNormal(sub, i, out var face);
                for (int k = 2; k >= 0; k--)
                {
                    int v = sub.Indices[i + k];
                    st.SetNormal(ToGodot(flat ? face : SysVector3.Normalize(sub.Normals[v])));
                    st.SetUV(new Vector2(sub.UVs[v].X, sub.UVs[v].Y));
                    st.AddVertex(ToGodot(sub.Positions[v]));
                }
            }
            st.SetMaterial(_textures.Surface(sub.SurfaceId));
            st.Commit(mesh);
        }
        return _meshes[model] = mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    private static Vector3 ToGodot(SysVector3 v) => new(v.X, v.Z, -v.Y);
}
