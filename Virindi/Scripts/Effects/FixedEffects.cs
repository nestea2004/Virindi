using AcClient.Core.Dat.Models;
using Godot;
using Virindi.World;

namespace Virindi.Effects;

/// <summary>
/// The lasting effects of things that belong to the world itself (the dats' objects, not the
/// server's): torch and brazier flames, smoke, waterfalls' spray, motes. Many of them are nothing
/// but an effect, on a model with no surfaces at all. There can be a thousand in one landblock, so
/// only the nearest to the camera run; they start and stop as it moves.
/// </summary>
public sealed partial class FixedEffects : Node3D
{
    /// <summary>One place an effect plays, relative to the node its group hangs on.</summary>
    /// <param name="Portal">Drawn as a portal: with its vortex and light.</param>
    /// <param name="Hidden">In a room that lies outside its building's walls, where it would hang in the open.</param>
    /// <param name="Model">Draw the model too (portals and lifestones, which nothing else draws).</param>
    public readonly record struct Spot(uint SetupId, Transform3D At, bool Portal = false, bool Model = false, bool Hidden = false);

    /// <summary>Whether the player is indoors: <see cref="Spot.Hidden"/> ones play only then (null: never).</summary>
    public Func<bool>? Indoors { get; set; }

    private sealed class Group(Node3D? parent, Spot[] spots, Vector3 middle, float reach)
    {
        public readonly Node3D? Parent = parent;
        public readonly Spot[] Spots = spots;
        public readonly Vector3 Middle = middle;
        public readonly float Reach = reach;
        public readonly Dictionary<int, Node3D> Running = new();
    }

    private readonly EffectResources _resources;
    private readonly ModelLibrary _models;
    private readonly ModelCache _cache;
    private readonly Dictionary<object, Group> _groups = new();
    private readonly List<(float Distance, Group Group, int Spot)> _near = new();
    private readonly List<(Group Group, int Spot)> _toStart = new();
    private double _sinceLook = 1;

    public FixedEffects(EffectResources resources, ModelCache models)
    {
        _resources = resources;
        _cache = models;
        _models = models.Library;
        Name = "FixedEffects";
    }

    /// <summary>How far from the camera effects play (metres).</summary>
    public float Range { get; set; } = 70;
    /// <summary>How many play at once, the nearest first.</summary>
    public int Most { get; set; } = 60;
    /// <summary>Where distance is measured from when it isn't the camera (the map: the middle of the view).</summary>
    public Func<Vector3>? Centre { get; set; }

    /// <summary>Effects playing now.</summary>
    public int Running => _groups.Values.Sum(g => g.Running.Count);

    /// <summary>Whether a model placed in the world has a lasting effect.</summary>
    public static bool HasEffect(ModelLibrary models, uint id) => id >> 24 == 0x02 && models.GetSetup(id) is { DefaultScript: not 0 };

    /// <summary>
    /// Sets a group of effects (a landblock's), replacing the one of that key. They hang on
    /// <paramref name="parent"/> and go with it when it is freed; null hangs them here.
    /// </summary>
    public void Set(object key, Node3D? parent, IEnumerable<Spot> spots)
    {
        Remove(key);
        var list = spots.ToArray();
        if (list.Length == 0) return;
        var box = new Aabb(list[0].At.Origin, Vector3.Zero);
        foreach (var s in list) box = box.Expand(s.At.Origin);
        _groups[key] = new Group(parent, list, box.GetCenter(), box.Size.Length() / 2);
        _sinceLook = 1;
    }

    public void Remove(object key)
    {
        if (!_groups.Remove(key, out var group)) return;
        foreach (var node in group.Running.Values) if (IsInstanceValid(node)) node.QueueFree();
    }

    public void Clear()
    {
        foreach (var key in _groups.Keys.ToList()) Remove(key);
    }

    public IEnumerable<object> Keys => _groups.Keys;

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("world effects");
        _sinceLook += delta;
        if (_sinceLook > 0.25) { _sinceLook = 0; Look(); }
        // A few a frame: a torch-lit hall must not hold up the frame it comes into reach on.
        for (int i = 0; i < 3 && _toStart.Count > 0; i++)
        {
            var (group, spot) = _toStart[0];
            _toStart.RemoveAt(0);
            Start(group, spot);
        }
    }

    private void Look()
    {
        Vector3 eye;
        if (Centre is { } centre) eye = centre();
        else if (GetViewport().GetCamera3D() is { } camera) eye = camera.GlobalPosition;
        else return;
        _near.Clear();
        List<object>? gone = null;
        bool indoors = Indoors?.Invoke() == true;
        foreach (var (key, g) in _groups)
        {
            var parent = g.Parent ?? this;
            if (!IsInstanceValid(parent) || parent.IsQueuedForDeletion()) { (gone ??= new()).Add(key); continue; }
            if (!parent.IsInsideTree()) continue;
            var there = parent.GlobalTransform;
            if ((there * g.Middle).DistanceTo(eye) > Range * 1.15f + g.Reach)
            {
                Stop(g, _ => true);
                continue;
            }
            for (int i = 0; i < g.Spots.Length; i++)
            {
                if (g.Spots[i].Hidden && !indoors) continue;
                float d = (there * g.Spots[i].At.Origin).DistanceTo(eye);
                // One that runs keeps running a little farther out, so none flickers at the border.
                if (g.Running.ContainsKey(i)) d /= 1.15f;
                if (d < Range) _near.Add((d, g, i));
            }
        }
        if (gone is not null) foreach (var key in gone) _groups.Remove(key);
        _near.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        if (_near.Count > Most) _near.RemoveRange(Most, _near.Count - Most);

        var wanted = new HashSet<(Group, int)>(_near.Select(n => (n.Group, n.Spot)));
        foreach (var g in _groups.Values) Stop(g, i => !wanted.Contains((g, i)));
        _toStart.Clear();
        foreach (var (_, g, i) in _near) if (!g.Running.ContainsKey(i)) _toStart.Add((g, i));
    }

    private static void Stop(Group g, Func<int, bool> which)
    {
        if (g.Running.Count == 0) return;
        foreach (int i in g.Running.Keys.Where(which).ToList())
        {
            if (IsInstanceValid(g.Running[i])) g.Running[i].QueueFree();
            g.Running.Remove(i);
        }
    }

    private void Start(Group g, int i)
    {
        var parent = g.Parent ?? this;
        if (g.Running.ContainsKey(i) || !IsInstanceValid(parent) || !parent.IsInsideTree()) return;
        var spot = g.Spots[i];
        if (_models.GetSetup(spot.SetupId) is not { } setup) return;
        var node = new Node3D { Name = "Effect", Transform = spot.At };
        g.Running[i] = node;
        parent.AddChild(node);
        var pose = EffectPlayer.RestPose(setup);
        if (spot.Model && _cache.Get(spot.SetupId) is { } mesh) node.AddChild(new MeshInstance3D { Mesh = mesh });
        if (spot.Portal)
        {
            if (GameSettings.Current.Lighting != LightingSetting.Classic) PortalVortex.Attach(node, setup, _resources, pose);
            foreach (var light in setup.Lights) node.AddChild(DungeonLight.Make(light));
        }
        if (setup.DefaultScript == 0) return;
        var player = new EffectPlayer(_resources, pose);
        node.AddChild(player);
        player.Play(setup.DefaultScript);
    }
}
