using AcClient.Core.Dat.Cells;
using Godot;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>
/// The rooms of one landblock, each in a node of its own that <see cref="RoomCulling"/> hides while no
/// opening shows it. Never touches physics or lights.
/// </summary>
public partial class RoomBlock : Node3D
{
    private sealed class Room(Node3D visuals)
    {
        public readonly Node3D Visuals = visuals;
        public bool Shown = true;
    }

    private readonly RoomCulling _culling;
    private readonly bool _sealed; // a dungeon with no way outdoors
    private readonly RoomPortals _portals;
    private readonly Func<SysVector3, bool> _underground;
    private readonly List<Room> _rooms = new();
    private readonly Aabb?[] _bounds;
    // Things in reach of more rooms than their own (the dats list some under the room next door): drawn while any of those is.
    private readonly List<(Node3D Thing, int[] Rooms)> _reaching = new();
    private readonly List<int> _inside = new();
    private readonly HashSet<int> _kept = new();

    /// <summary>Ground lying over some of the rooms: drawn for an eye outdoors, a lid over the way for one inside.</summary>
    internal Node3D? GroundOver { get; set; }

    internal RoomBlock(RoomCulling culling, bool isSealed, IReadOnlyList<EnvCell> cells, Func<EnvCell, CellStruct?> shapeOf, IEnumerable<Aabb> buildings, Func<SysVector3, bool> underground)
    {
        _culling = culling;
        _sealed = isSealed;
        _underground = underground;
        _bounds = cells.Select(c =>
        {
            if (shapeOf(c) is not { Vertices.Count: > 0 } shape) return (Aabb?)null;
            var at = CellBuilder.PlacementOf(c.Frame);
            var points = shape.Vertices.Values.Select(v => at * new Vector3(v.Position.X, v.Position.Z, -v.Position.Y)).ToList();
            return points.Aggregate(new Aabb(points[0], Vector3.Zero), (box, point) => box.Expand(point)).Grow(0.1f);
        }).ToArray();
        _portals = new RoomPortals(cells, shapeOf, buildings.Select(b =>
        {
            var (a, c) = (ToAc(b.Position), ToAc(b.End)); // north is the other way round
            return (SysVector3.Min(a, c), SysVector3.Max(a, c));
        }).ToList());
    }

    public override void _EnterTree() => _culling.Add(this);
    public override void _ExitTree() => _culling.Remove(this);

    /// <summary>The node a room's shell and furniture go under. Rooms come in the order of the constructor's cells.</summary>
    internal Node3D AddRoom(EnvCell cell)
    {
        var group = new Node3D { Name = $"Room {cell.Id & 0xffff:X4}" };
        AddChild(group);
        _rooms.Add(new Room(group));
        return group;
    }

    /// <summary>Takes a thing in reach of more rooms than the one just added; false when it is only in that one (whose node holds it then).</summary>
    internal bool TakeLoose(EnvCell cell, Node3D thing, Aabb box)
    {
        int own = _rooms.Count - 1;
        bool within = _bounds[own] is { } room && room.Grow(0.5f).Encloses(box);
        var near = Enumerable.Range(0, _bounds.Length).Where(i => i == own || _bounds[i]?.Intersects(box) == true).ToArray();
        if (within && near.Length == 1) return false;
        AddChild(thing);
        // Reaching out of a room seen from outdoors, it may show from there without any: always drawn.
        if (within || !cell.SeenOutside) _reaching.Add((thing, near));
        return true;
    }

    /// <summary>The rooms the eye is in, into <see cref="_inside"/>. True when there is one.</summary>
    internal bool FindEye(Vector3 eye) => _portals.RoomsOfEye(ToAc(ToLocal(eye)), _inside);

    /// <summary>Shows what the camera can see. Returns the part of the screen showing outdoors from the rooms the eye is in.</summary>
    internal ScreenRect Look(Camera3D camera, Vector3 eye, ScreenRect outdoors)
    {
        // In a dungeon but in none of its rooms (the orbiting camera, in a wall or a gap): walls don't hide
        // what is behind them from there, so everything is drawn.
        bool all = _sealed && _inside.Count == 0;
        if (GroundOver is { } ground && ground.Visible != (_inside.Count == 0)) ground.Visible = _inside.Count == 0;
        var at = ToAc(ToLocal(eye));
        var sky = all ? ScreenRect.None : _portals.Look(at, ClipOf(camera), _inside, _sealed ? ScreenRect.None : outdoors,
            underground: _inside.Count == 0 && _underground(at));
        // Bounced light comes off the walls next door too: it would change with every turn of the camera.
        _kept.Clear();
        if (!_sealed && camera.GetWorld3D().Environment?.SdfgiEnabled == true)
            foreach (int room in _inside)
                if (!_kept.Contains(room)) _kept.UnionWith(_portals.HouseOf(room));
        Apply(all);
        return sky;
    }

    internal void ShowAll() => Apply(all: true);

    private void Apply(bool all)
    {
        bool changed = false;
        for (int i = 0; i < _rooms.Count; i++)
        {
            var room = _rooms[i];
            bool show = all || _portals.Shows(i) || _kept.Contains(i);
            if (room.Shown == show) continue;
            room.Visuals.Visible = room.Shown = show;
            changed = true;
        }
        if (!changed) return;
        foreach (var (thing, rooms) in _reaching)
        {
            bool show = Array.Exists(rooms, i => _rooms[i].Shown);
            if (thing.Visible != show) thing.Visible = show;
        }
    }

    private static SysVector3 ToAc(Vector3 v) => new(v.X, -v.Z, v.Y);

    /// <summary>From this block's own space in AC axes to clip space, for row vectors.</summary>
    private System.Numerics.Matrix4x4 ClipOf(Camera3D camera)
    {
        var m = camera.GetCameraProjection() * new Projection(camera.GetCameraTransform().AffineInverse() * GlobalTransform);
        var y = -m.Z; // AC north is Godot's -Z, and AC up its Y
        var z = m.Y;
        return new(m.X.X, m.X.Y, m.X.Z, m.X.W, y.X, y.Y, y.Z, y.W, z.X, z.Y, z.Z, z.W, m.W.X, m.W.Y, m.W.Z, m.W.W);
    }
}

/// <summary>
/// Each time the camera moves, hides the rooms it can't see through any opening. It goes by the camera and
/// not the player, who may be on the other side of a doorway.
/// </summary>
public partial class RoomCulling : Node
{
    private readonly List<RoomBlock> _blocks = new();
    private (Transform3D At, Projection Lens)? _last;

    /// <summary>Dev: draws every room, to compare.</summary>
    internal bool ShowAll { get => _showAll; set { _showAll = value; _last = null; } }
    private bool _showAll;

    public RoomCulling()
    {
        Name = "RoomCulling";
        ProcessPriority = 10; // after the orbit camera
    }

    internal void Add(RoomBlock block) { _blocks.Add(block); _last = null; }
    internal void Remove(RoomBlock block) => _blocks.Remove(block);

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera) return;
        var now = (camera.GetCameraTransform(), camera.GetCameraProjection());
        if (_last == now) return;
        _last = now;
        ulong from = Time.GetTicksUsec();
        LookRound(camera, now.Item1.Origin);
        Spent += Time.GetTicksUsec() - from;
        Looks++;
    }

    /// <summary>Dev: microseconds spent looking, and how often.</summary>
    internal ulong Spent { get; private set; }
    internal int Looks { get; private set; }

    internal void ResetTiming() => (Spent, Looks) = (0, 0);

    private void LookRound(Camera3D camera, Vector3 eye)
    {
        if (_showAll)
        {
            foreach (var block in _blocks) block.ShowAll();
            return;
        }
        // From inside a room, outdoors (and the other houses) only shows through its openings.
        var outdoors = ScreenRect.None;
        bool inside = false;
        foreach (var block in _blocks)
            if (block.FindEye(eye))
            {
                inside = true;
                outdoors = outdoors.With(block.Look(camera, eye, ScreenRect.None));
            }
        if (!inside) outdoors = ScreenRect.Whole;
        foreach (var block in _blocks) block.Look(camera, eye, outdoors);
    }
}
