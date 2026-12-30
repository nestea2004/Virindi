using Godot;

namespace Virindi.World;

/// <summary>One scene node for a whole landblock of scenery. Submit shared meshes directly
/// so Forward+ can instance matching surfaces across block boundaries while still culling
/// individual trees and sorting translucent surfaces. A MultiMesh per patch broke those batches.</summary>
public partial class SceneryBatch : Node3D
{
    private static readonly bool FullRange = OS.GetCmdlineUserArgs().Contains("--full-scenery");
    private readonly List<(ArrayMesh Mesh, Transform3D Local)> _items = new();
    private readonly List<Rid> _instances = new();
    internal int Count => _items.Count;

    internal void Add(ArrayMesh mesh, Transform3D local) => _items.Add((mesh, local));

    public override void _EnterTree()
    {
        var scenario = GetWorld3D().Scenario;
        var transform = GlobalTransform;
        bool visible = IsVisibleInTree();
        var sizes = new Dictionary<ArrayMesh, float>();
        foreach (var (mesh, local) in _items)
        {
            var instance = RenderingServer.InstanceCreate2(mesh.GetRid(), scenario);
            _instances.Add(instance);
            RenderingServer.InstanceSetTransform(instance, transform * local);
            // Only generated scenery. Keep trees, architecture, interiors and server objects
            // independent of this cutoff. Small props fade from relevance at a few pixels.
            if (!FullRange)
            {
                if (!sizes.TryGetValue(mesh, out float size))
                    sizes[mesh] = size = mesh.GetAabb().Size.Length();
                float extent = size * local.Basis.X.Length();
                if (extent is > 0 and < 4)
                    RenderingServer.InstanceGeometrySetVisibilityRange(instance, 0, Math.Max(105f, extent * 125f),
                        0, 10, RenderingServer.VisibilityRangeFadeMode.Disabled);
            }
            if (!visible) RenderingServer.InstanceSetVisible(instance, false);
        }
        SetNotifyTransform(true);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && _instances.Count > 0)
        {
            // The game periodically shifts the world origin near the player.
            var transform = GlobalTransform;
            for (int i = 0; i < _instances.Count; i++)
                RenderingServer.InstanceSetTransform(_instances[i], transform * _items[i].Local);
        }
        else if (what == NotificationVisibilityChanged && _instances.Count > 0)
        {
            bool visible = IsVisibleInTree();
            foreach (var instance in _instances) RenderingServer.InstanceSetVisible(instance, visible);
        }
    }

    public override void _ExitTree()
    {
        SetNotifyTransform(false);
        foreach (var instance in _instances) RenderingServer.FreeRid(instance);
        _instances.Clear();
    }
}
