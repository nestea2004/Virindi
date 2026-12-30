using AcClient.Core.Dat.Cells;
using Godot;

namespace Virindi.World;

/// <summary>Only for self-contained dungeon blocks. Use the camera, since an orbiting
/// camera may be across a doorway from the player. This never touches physics or lights.</summary>
public partial class DungeonRooms : Node3D
{
    private sealed class Room(EnvCell cell, Node3D visuals, Aabb bounds)
    {
        public readonly EnvCell Cell = cell;
        public readonly Node3D Visuals = visuals;
        public readonly Aabb Bounds = bounds;
        public bool NearCamera;
        public bool Shown = true;
    }

    private readonly List<Room> _rooms = new();
    private readonly HashSet<ushort> _visible = new();
    private Vector3? _last;

    public DungeonRooms() => ProcessPriority = 10; // after the orbit camera

    internal Node3D AddRoom(EnvCell cell, MeshInstance3D shell)
    {
        var group = new Node3D { Name = $"Room {cell.Id & 0xffff:X4}" };
        AddChild(group);
        group.AddChild(shell);
        // Overlap the bounds at doorways. All candidates contribute, including stacked
        // rooms that share part of their bounding boxes.
        _rooms.Add(new Room(cell, group, (shell.Transform * shell.GetAabb()).Grow(0.6f)));
        return group;
    }

    public override void _Process(double delta)
    {
        var camera = GetViewport().GetCamera3D();
        Vector3? eye = camera is null ? null : ToLocal(camera.GlobalPosition);
        if (_last == eye) return;
        _last = eye;

        bool changed = false;
        foreach (var room in _rooms)
        {
            bool near = eye is { } point && room.Bounds.HasPoint(point);
            if (room.NearCamera == near) continue;
            room.NearCamera = near;
            changed = true;
        }
        if (!changed) return;

        _visible.Clear();
        foreach (var room in _rooms)
            if (room.NearCamera && !room.Cell.TryAddVisibleRooms(_visible))
            {
                _visible.Clear();
                break;
            }

        // A camera in a gap, a meshless connector or an unknown cell must never see a void.
        foreach (var room in _rooms)
        {
            bool show = _visible.Count == 0 || _visible.Contains((ushort)room.Cell.Id);
            if (room.Shown == show) continue;
            room.Visuals.Visible = room.Shown = show;
        }
    }
}
