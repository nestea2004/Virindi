using Godot;

namespace Virindi.World;

/// <summary>What <see cref="CollisionMover.Resolve"/> settled on: feet position (Godot axes) and contacts.</summary>
public readonly record struct ResolvedMove(Vector3 Position, bool OnGround, bool BlockedAbove);

/// <summary>
/// Moves an upright capsule (the player's two AC spheres) through the world's collision on layer 1:
/// walls block and slide, steps and kerbs up to <see cref="StepUp"/> are climbed, the feet stay
/// on the highest walkable surface below within <see cref="StepDown"/> while walking, and airborne
/// moves land on walkable floors. Works in Godot space with the position at the feet; the caller
/// decides the intended move (see PlayerMotion) and feeds the result back.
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
    /// <summary>Furthest drop followed while walking before the player falls instead (metres).</summary>
    public float StepDown { get; set; } = 0.75f;

    /// <summary>The physics body, e.g. to exclude it from ray casts.</summary>
    public CharacterBody3D Body => _body;

    /// <summary>
    /// Moves the feet from <paramref name="from"/> toward <paramref name="to"/> (Godot space).
    /// <paramref name="grounded"/>: the player was walking, so only the horizontal part is used and
    /// the result is stepped and kept on the floor; otherwise the full move is swept (jumping, falling).
    /// </summary>
    public ResolvedMove Resolve(Vector3 from, Vector3 to, bool grounded)
    {
        var motion = to - from;
        return grounded ? Walk(from, motion with { Y = 0 }) : Fly(from, motion);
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

        return plainFloor is { } floor
            ? new ResolvedMove(floor, true, false)
            : new ResolvedMove(plain, false, false);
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
