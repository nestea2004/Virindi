using AcClient.Core.World;
using AcClient.Core.World.Movement;
using Godot;

namespace Virindi.World;

/// <summary>
/// Drops a loose item from where the server put it onto what is under it: a shelf, a table, the
/// ground (see <see cref="ItemDrop"/>). A child of the item's marker. It waits until the landblock
/// is solid, and goes on looking for a few seconds, as the table may arrive after what lies on it.
/// </summary>
public partial class ItemFall : Node
{
    /// <summary>How far over its spot an item looks for a surface: it may be a hair inside its shelf, but the next shelf up isn't its own.</summary>
    private const float Above = 0.1f;
    /// <summary>Kept off the surface, so a sheet of paper doesn't flicker into the table it lies on.</summary>
    private const float Clear = 0.01f;
    private const float Deepest = 30f;
    private const double LookEvery = 0.4, LookFor = 6;

    private readonly ObjectMarker _marker;
    private readonly Func<int, int, bool> _solid;
    private Position? _from;
    private float _height, _speed;    // still to fall, and how fast it is falling
    private float? _rest;             // the marker's landing height, relative to the server's spot
    private double _sinceLook = LookEvery, _looked;

    /// <param name="solid">Whether a landblock's collision is in place.</param>
    public ItemFall(ObjectMarker marker, Func<int, int, bool> solid)
    {
        _marker = marker;
        _solid = solid;
        Name = "Fall";
    }

    /// <summary>Whether it lies on something now.</summary>
    public bool Landed => _rest is not null && _height <= 0;

    /// <summary>The marker was put back at the server's position: a new spot falls anew, the same one stays landed.</summary>
    public void Placed()
    {
        if (_marker.Object.Position is not { } p) return;
        if (_from != p)
        {
            _from = p;
            _rest = null;
            _height = _speed = 0;
            _looked = 0;
            _sinceLook = LookEvery;
            SetProcess(true);
        }
        Show(p);
    }

    public override void _Process(double delta)
    {
        if (_from is not { } p || !_solid(p.LandblockX, p.LandblockY)) return;
        _sinceLook += delta;
        if (_sinceLook >= LookEvery && _looked < LookFor)
        {
            _sinceLook = 0;
            _looked += LookEvery;
            Look(p);
        }
        if (_height > 0) (_height, _speed) = ItemDrop.Step(_height, _speed, Math.Min((float)delta, 0.05f));
        Show(p);
        if (_looked >= LookFor && _height <= 0) SetProcess(false);
    }

    private void Show(Position p)
    {
        if (_rest is { } rest) _marker.Position = AcSpace.ToGodot(p) + Vector3.Up * (rest + _height);
    }

    /// <summary>Finds the highest surface under the item (its middle and towards its corners) and where that leaves the item.</summary>
    private void Look(Position p)
    {
        if (_marker.GetWorld3D()?.DirectSpaceState is not { } space || _marker.LocalBounds() is not { } box) return;
        var spot = _marker.GetParentNode3D() is { } parent ? parent.ToGlobal(AcSpace.ToGodot(p)) : AcSpace.ToGodot(p);
        var turn = _marker.GlobalBasis;
        var middle = box.GetCenter();
        float? floor = null;
        foreach (var (x, z) in ((float, float)[])[(0, 0), (-1, -1), (-1, 1), (1, -1), (1, 1)])
        {
            var aside = turn * new Vector3(middle.X + x * box.Size.X * 0.3f, 0, middle.Z + z * box.Size.Z * 0.3f);
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(spot + aside + Vector3.Up * Above, spot + aside + Vector3.Down * Deepest, CollisionCache.WorldLayer));
            if (hit.Count > 0 && hit["position"].AsVector3().Y is var y && (floor is null || y > floor)) floor = y;
        }
        if (floor is not { } at) return;
        // Rooms are drawn a hair above their solid shapes: lie on the drawn floor, not in it.
        if ((p.Cell & 0xFFFF) >= 0x100) at += CellBuilder.FloorLift;
        float rest = at + Clear - spot.Y - box.Position.Y;
        if (_rest is { } known && Math.Abs(known - rest) < 0.005f) return;
        // From where it is drawn now, down to the new landing place (or up onto a table that came late).
        float drawn = _rest is { } before ? before + _height : 0;
        _rest = rest;
        _height = Math.Max(0, drawn - rest);
    }
}
