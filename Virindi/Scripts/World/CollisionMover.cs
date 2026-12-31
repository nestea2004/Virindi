using AcClient.Core.World.Movement;
using Godot;
using SysVector2 = System.Numerics.Vector2;

namespace Virindi.World;

/// <summary>What <see cref="CollisionMover.Resolve"/> settled on: feet position (Godot axes) and contacts.</summary>
public readonly record struct ResolvedMove(Vector3 Position, bool OnGround, bool BlockedAbove);

/// <summary>
/// Moves an upright capsule (the player's two AC spheres) through the world's collision on layer 1:
/// walls block and slide, steps and kerbs up to <see cref="StepUp"/> are climbed, the feet stay
/// on the highest walkable surface below within <see cref="StepDown"/> while walking, and airborne
/// moves land on walkable floors. Works in Godot space with the position at the feet; the caller
/// decides the intended move (see PlayerMotion) and feeds the result back.
/// Creatures and other players (<see cref="CollisionCache.ObstacleLayer"/>) are not on the body's
/// mask, so the engine never pushes the capsule out of them: they only shorten or deflect the
/// player's own horizontal move (<see cref="BodyObstacles"/>) before it is swept through the world.
/// </summary>
public sealed class CollisionMover
{
    /// <summary>Steepest walkable surface: normal y at least this (ACE PhysicsGlobals.FloorZ, about 48°).</summary>
    public const float FloorY = 0.66417414f;
    private const int MaxSlides = 4;

    private readonly CharacterBody3D _body;

    /// <param name="parent">Node to hang the (top-level) body on; it must be inside the scene tree's 3D world.</param>
    /// <param name="radius">Capsule radius (the human Setup's spheres are 0.48 m).</param>
    /// <param name="height">Capsule height, feet to top of head (1.83 m: the upper sphere at 1.35 m plus its radius).</param>
    public CollisionMover(Node parent, float radius = 0.48f, float height = 1.83f, uint mask = CollisionCache.WorldLayer)
    {
        Radius = radius;
        Height = height;
        _body = new CharacterBody3D
        {
            Name = "PlayerCollision",
            CollisionLayer = 0, // nothing needs to hit the player locally
            CollisionMask = mask,
            TopLevel = true,
            SafeMargin = 0.01f,
        };
        _body.AddChild(new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = radius, Height = height },
            Position = new Vector3(0, height / 2, 0),
        });
        parent.AddChild(_body);
    }

    public float Radius { get; }
    public float Height { get; }
    /// <summary>Highest ledge walked up without jumping (Setup.StepUpHeight is 0.6 for humans).</summary>
    public float StepUp { get; set; } = 0.6f;
    /// <summary>Furthest drop followed while walking (Setup.StepDownHeight is 1.5 for humans); deeper is an edge.</summary>
    public float StepDown { get; set; } = 1.5f;
    /// <summary>
    /// Walking stops at an edge and slides along it, as the game's EdgeSlide does; only a jump goes
    /// over. False: walking off one starts a fall.
    /// </summary>
    public bool EdgeSlide { get; set; } = true;
    /// <summary>True where the ground's collision isn't there yet, so a missing floor means nothing.</summary>
    public Func<Vector3, bool>? FloorUnknown { get; set; }

    /// <summary>
    /// Walking outdoors over rooms that reach out from under their building: the ground there is solid and the
    /// rooms aren't there (<see cref="CollisionCache.GroundOverRoomsLayer"/>). False: the world as it is indoors.
    /// </summary>
    public bool OverRooms
    {
        get => _overRooms;
        set
        {
            if (_overRooms == value) return;
            _overRooms = value;
            const uint over = CollisionCache.OutdoorLayer | CollisionCache.GroundOverRoomsLayer;
            _body.CollisionMask = value ? _body.CollisionMask & ~CollisionCache.WorldLayer | over : _body.CollisionMask & ~over | CollisionCache.WorldLayer;
        }
    }
    private bool _overRooms;

    /// <summary>The physics body, e.g. to exclude it from ray casts.</summary>
    public CharacterBody3D Body => _body;

    /// <summary>
    /// Moves the feet from <paramref name="from"/> toward <paramref name="to"/> (Godot space).
    /// <paramref name="grounded"/>: the player was walking, so only the horizontal part is used and
    /// the result is stepped and kept on the floor; otherwise the full move is swept (jumping, falling).
    /// </summary>
    public ResolvedMove Resolve(Vector3 from, Vector3 to, bool grounded)
    {
        var motion = ClipToBodies(from, to - from);
        return grounded ? Walk(from, motion with { Y = 0 }) : Fly(from, motion);
    }

    /// <summary>Layers of the bodies that block but never push (creatures, other players); 0 ignores them.</summary>
    public uint ObstacleMask { get; set; } = CollisionCache.ObstacleLayer;

    /// <summary>The horizontal part of <paramref name="motion"/> the creatures and players around allow.</summary>
    private Vector3 ClipToBodies(Vector3 from, Vector3 motion)
    {
        var flat = new SysVector2(motion.X, motion.Z);
        if (ObstacleMask == 0 || flat.LengthSquared() < 1e-12f) return motion;
        var bodies = BodiesNear(from, flat.Length() + Radius + 0.1f);
        if (bodies.Count == 0) return motion;
        var allowed = BodyObstacles.Clip(new SysVector2(from.X, from.Z), flat, Radius, from.Y, Height, bodies);
        return new Vector3(allowed.X, motion.Y, allowed.Y);
    }

    private readonly List<BodyObstacle> _bodies = new();
    private PhysicsShapeQueryParameters3D? _query;
    private BoxShape3D? _queryBox;

    /// <summary>The body cylinders on <see cref="ObstacleMask"/> within <paramref name="reach"/> of the feet (horizontal x/z, vertical y).</summary>
    public IReadOnlyList<BodyObstacle> BodiesNear(Vector3 feet, float reach)
    {
        _bodies.Clear();
        if (!_body.IsInsideTree()) return _bodies;
        _queryBox ??= new BoxShape3D();
        _queryBox.Size = new Vector3(reach * 2, Height + 1f, reach * 2);
        _query ??= new PhysicsShapeQueryParameters3D { CollideWithAreas = false, CollideWithBodies = true };
        _query.Shape = _queryBox;
        _query.CollisionMask = ObstacleMask;
        _query.Transform = new Transform3D(Basis.Identity, feet + new Vector3(0, Height / 2, 0));
        var hits = _body.GetWorld3D().DirectSpaceState.IntersectShape(_query, 32);
        foreach (var hit in hits)
        {
            if (hit["collider"].AsGodotObject() is not CollisionObject3D owner) continue;
            uint shapeOwner = owner.ShapeFindOwner(hit["shape"].AsInt32());
            if (owner.ShapeOwnerGetOwner(shapeOwner) is not CollisionShape3D { Shape: CylinderShape3D cylinder, Disabled: false } node) continue;
            var xf = node.GlobalTransform;
            var scale = xf.Basis.Scale;
            float radius = cylinder.Radius * MathF.Max(scale.X, scale.Z);
            float half = cylinder.Height * scale.Y / 2;
            _bodies.Add(new BodyObstacle(new SysVector2(xf.Origin.X, xf.Origin.Z), radius, xf.Origin.Y - half, xf.Origin.Y + half));
        }
        return _bodies;
    }

    /// <summary>True when there is walkable ground within <paramref name="depth"/> below the feet.</summary>
    public bool HasFloorBelow(Vector3 feet, float depth) => FloorBelow(feet, depth) is not null;

    private ResolvedMove Walk(Vector3 from, Vector3 horizontal)
    {
        // Plain slide, then the same move lifted by a step; keep whichever gets further.
        var (plain, _) = Slide(from, horizontal, walking: true);
        var plainFloor = FloorBelow(plain, StepDown);

        if (horizontal.LengthSquared() > 1e-8f && Distance2(plain, from) < horizontal.LengthSquared() * 0.98f)
        {
            var lifted = Sweep(from, Vector3.Up * StepUp).Position;
            var (across, _) = Slide(lifted, horizontal, walking: true);
            if (Distance2(across, from) > Distance2(plain, from) + 1e-4f
                && FloorBelow(across, (lifted.Y - from.Y) + StepDown) is { } stepFloor
                && stepFloor.Y - from.Y <= StepUp + 0.01f)
                return new ResolvedMove(stepFloor, true, false);
        }

        if (plainFloor is { } floor) return new ResolvedMove(floor, true, false);
        // Nothing to stand on there: an edge, unless the middle of the feet is still over a floor (a
        // high stair, whose corner the capsule catches on), or there was no floor here to begin with.
        if (!EdgeSlide || FloorUnder(plain) || FloorUnknown?.Invoke(plain) == true)
            return new ResolvedMove(plain, false, false);
        // Resting on the very corner of the edge leaves the contact as steep as a floor may be: any
        // contact under the feet is enough to stay.
        var rest = Sweep(from, Vector3.Down * StepDown);
        if (rest.Normal is null) return new ResolvedMove(plain, false, false);
        return new ResolvedMove(AlongEdge(from, horizontal) ?? (rest.Normal.Value.Y >= FloorY ? rest.Position : from), true, false);
    }

    /// <summary>The part of a walk that keeps a floor underfoot: the nearest direction to the wanted one, slower the further it turns.</summary>
    private Vector3? AlongEdge(Vector3 from, Vector3 horizontal)
    {
        for (int degrees = 10; degrees <= 80; degrees += 10)
            foreach (int side in (ReadOnlySpan<int>)[1, -1])
            {
                float turn = Mathf.DegToRad(degrees);
                var (end, _) = Slide(from, horizontal.Rotated(Vector3.Up, turn * side) * MathF.Cos(turn), walking: true);
                if (FloorBelow(end, StepDown) is { } floor) return floor;
            }
        return null;
    }

    private PhysicsRayQueryParameters3D? _ray;

    /// <summary>Whether straight below the middle of the feet there is a walkable floor within <see cref="StepDown"/>.</summary>
    private bool FloorUnder(Vector3 feet)
    {
        _ray ??= new PhysicsRayQueryParameters3D();
        _ray.CollisionMask = _body.CollisionMask;
        _ray.From = feet + Vector3.Up * 0.3f;
        _ray.To = feet + Vector3.Down * StepDown;
        var hit = _body.GetWorld3D().DirectSpaceState.IntersectRay(_ray);
        return hit.Count > 0 && MathF.Abs(hit["normal"].AsVector3().Y) >= FloorY;
    }

    private ResolvedMove Fly(Vector3 from, Vector3 motion)
    {
        var (position, normals) = Slide(from, motion, walking: false);
        bool landed = motion.Y <= 0 && normals.Any(n => n.Y >= FloorY);
        bool ceiling = motion.Y > 0 && normals.Any(n => n.Y < -0.3f);
        // Resting on a floor without moving down into it this frame (e.g. at the top of a jump).
        if (!landed && motion.Y <= 0 && FloorBelow(position, 0.02f) is { } floor) { position = floor; landed = true; }
        return new ResolvedMove(position, landed, ceiling);
    }

    /// <summary>The walkable floor point under the feet within <paramref name="depth"/>, or null.</summary>
    private Vector3? FloorBelow(Vector3 feet, float depth)
    {
        var hit = Sweep(feet, Vector3.Down * depth);
        return hit.Normal is { } n && n.Y >= FloorY ? hit.Position : null;
    }

    /// <summary>Sweeps the capsule and slides along what it hits; walking slides never climb steep faces.</summary>
    private (Vector3 Position, List<Vector3> Normals) Slide(Vector3 from, Vector3 motion, bool walking)
    {
        var normals = new List<Vector3>(2);
        var position = from;
        var remaining = motion;
        var original = motion;
        for (int i = 0; i < MaxSlides && remaining.LengthSquared() > 1e-10f; i++)
        {
            var hit = Sweep(position, remaining);
            position = hit.Position;
            if (hit.Normal is not { } n) break;
            normals.Add(n);
            var rest = remaining - hit.Travel;
            if (walking && n.Y < FloorY)
            {
                // A wall or a too-steep slope: slide sideways only.
                var flat = new Vector3(n.X, 0, n.Z);
                if (flat.LengthSquared() < 1e-8f) break;
                n = flat.Normalized();
                rest = rest with { Y = 0 };
            }
            remaining = rest - n * rest.Dot(n);
            // Never bounce back against the intended direction (corners).
            if (remaining.Dot(original) <= 0) break;
        }
        return (position, normals);
    }

    private readonly record struct Hit(Vector3 Position, Vector3 Travel, Vector3? Normal);

    private Hit Sweep(Vector3 from, Vector3 motion)
    {
        _body.GlobalPosition = from;
        var collision = _body.MoveAndCollide(motion);
        var end = _body.GlobalPosition;
        return collision is null ? new Hit(end, end - from, null) : new Hit(end, collision.GetTravel(), collision.GetNormal());
    }

    private static float Distance2(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared();
}
