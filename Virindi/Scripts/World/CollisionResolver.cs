using AcClient.Core.Dat.Physics;
using AcClient.Core.World.Movement;
using Godot;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>
/// Glues <see cref="PlayerMotion"/> to the world's collision: call <see cref="Begin"/> before
/// <c>motion.Update</c> and <see cref="End"/> after it. The predicted step is swept through the
/// landblock collision (<see cref="CollisionMover"/>), the indoor cell is worked out
/// (<see cref="CellLocator"/>), and the result goes back into the motion, so the server is told the
/// corrected position and cell. Until the player's landblock has collision the motion falls back
/// to following the terrain heights.
/// </summary>
public sealed class CollisionResolver
{
    /// <summary>Frames to wait after a landblock's collision is created before trusting it (the physics space picks it up on its next step).</summary>
    private const int SettleFrames = 2;

    private readonly Terrain _terrain;
    private readonly CollisionMover _mover;
    private readonly CellLocator? _locator;
    private SysVector3 _from;
    private bool _active, _inDungeon;
    private float _visualOffset;

    public CollisionResolver(Node parent, Terrain terrain)
    {
        _terrain = terrain;
        _mover = new CollisionMover(parent);
        _mover.FloorUnknown = feet => // the next landblock over, whose collision is still to come
        {
            if (_inDungeon) return false; // its rooms may lie past the landblock's edge, all in one body
            var at = FromGodot(feet);
            return !_terrain.HasCollision((int)(at.X / 192f), (int)(at.Y / 192f), SettleFrames) && _terrain.HeightAt(at.X, at.Y) is { } ground && Math.Abs(at.Z - ground) < 2;
        };
        if (terrain.Cells?.Library is { } cells) _locator = new CellLocator(cells);
    }

    public CollisionMover Mover => _mover;

    /// <summary>When false the motion keeps its own terrain following.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Whether ground over rooms is solid outdoors (false only to compare in checks).</summary>
    public bool GroundOverRooms { get; set; } = true;

    /// <summary>Whether a house (its guid) keeps the player out; null checks none.</summary>
    public Func<uint, bool>? HouseRefuses { get; set; }

    /// <summary>The house whose barrier stopped the last step, 0 for none.</summary>
    public uint StoppedByHouse { get; private set; }

    /// <summary>True while the last step was resolved against collision.</summary>
    public bool Active => _active;

    /// <summary>
    /// How far the drawn player sits above (+) or below (-) the true position, metres: steps are
    /// climbed instantly but shown over a few frames so the camera doesn't jolt.
    /// </summary>
    public float VisualOffset => _visualOffset;

    /// <summary>Records where the step starts and makes sure collision exists around the player.</summary>
    public void Begin(PlayerMotion motion)
    {
        _active = false;
        if (!Enabled || motion.Position is not { } p || motion.IsSuspended)
        {
            motion.ResolvesGround = false;
            return;
        }
        _terrain.EnsureCollisionAround(p.LandblockX, p.LandblockY);
        _active = _terrain.HasCollision(p.LandblockX, p.LandblockY, SettleFrames);
        motion.ResolvesGround = _active;
        _from = p.Global;
    }

    /// <summary>Resolves the step <c>motion.Update</c> just predicted. Returns true when the player landed (send an AutonomousPosition).</summary>
    public bool End(PlayerMotion motion, float dt)
    {
        _visualOffset *= MathF.Exp(-14f * dt);
        StoppedByHouse = 0;
        if (!_active || motion.Position is not { } predicted) return false;

        bool walking = motion.OnGround;
        bool dungeon = _inDungeon = IsDungeon(predicted.LandblockX, predicted.LandblockY);
        bool over = _mover.OverRooms = !dungeon && !predicted.IsIndoors && OverRooms(predicted);
        var result = _mover.Resolve(AcSpace.ToGodot(_from), AcSpace.ToGodot(predicted.Global), walking);
        var resolved = FromGodot(result.Position);
        bool onGround = result.OnGround;
        if (HouseRefuses is not null && Barrier(predicted, resolved, over) is { } stopped)
        {
            // Swept again, as the way along the barrier may have a wall of its own.
            result = _mover.Resolve(AcSpace.ToGodot(_from), AcSpace.ToGodot(stopped), walking);
            resolved = FromGodot(result.Position);
            onGround = result.OnGround;
            if (Barrier(predicted, resolved, over) is not null) resolved = _from;
        }

        // Over rooms no volume of theirs counts: they are entered by their openings only.
        uint cell = over ? 0 : _locator is null
            ? motion.IndoorCell
            : _locator.Locate(predicted.Cell, resolved - new SysVector3(predicted.LandblockX * 192f, predicted.LandblockY * 192f, 0));

        // A dungeon has no outdoors: its "terrain" is a flat sheet at sea level, usually far above
        // the rooms. Reporting an outdoor cell there (or standing on that sheet) puts the player
        // outside the world, and the server sends them to their lifestone. Stay in the last room.
        if (dungeon && cell == 0)
        {
            uint keep = motion.IndoorCell != 0 ? motion.IndoorCell : predicted.IsIndoors ? predicted.Cell : 0;
            if (keep != 0) cell = keep;
        }

        // Outdoors the terrain is a floor of last resort (gaps between shapes, a body not yet in the space).
        if (cell == 0 && !dungeon && _terrain.HeightAt(resolved.X, resolved.Y) is { } ground && resolved.Z < ground - 0.3f)
        {
            resolved.Z = ground;
            onGround = true;
        }

        if (walking && onGround)
        {
            // Show a sudden rise or drop (a stair, a kerb) as a quick glide instead of a jump.
            float dz = resolved.Z - _from.Z;
            float across = new System.Numerics.Vector2(resolved.X - _from.X, resolved.Y - _from.Y).Length();
            float excess = MathF.Abs(dz) - across * 1.2f;
            if (excess > 0.02f) _visualOffset = Math.Clamp(_visualOffset - MathF.Sign(dz) * excess, -1.5f, 1.5f);
        }

        return motion.ApplyResolved(resolved, onGround, cell, result.BlockedAbove);
    }

    /// <summary>Where the barrier of a house that refuses the player stops the step, null when none is in the way.</summary>
    private SysVector3? Barrier(AcClient.Core.World.Position predicted, SysVector3 to, bool over)
    {
        var corner = new SysVector3(predicted.LandblockX * 192f, predicted.LandblockY * 192f, 0);
        uint stopped = 0;
        bool any = false;
        for (int x = predicted.LandblockX - 1; x <= predicted.LandblockX + 1 && !any; x++)
            for (int y = predicted.LandblockY - 1; y <= predicted.LandblockY + 1 && !any; y++)
                any = (x == predicted.LandblockX && y == predicted.LandblockY || !_inDungeon) && _terrain.RestrictedCells(x, y).Count > 0;
        if (!any) return null;

        bool Barred(SysVector3 at)
        {
            uint cell = over || _locator is null ? 0 : _locator.Locate(predicted.Cell, at - corner);
            if (cell == 0)
            {
                if (_inDungeon) return false;
                cell = AcClient.Core.World.Movement.OutdoorCells.CellId((int)(at.X / 192f), (int)(at.Y / 192f), at.X % 192f, at.Y % 192f);
            }
            if (!_terrain.RestrictedCells((int)(cell >> 24), (int)(cell >> 16 & 0xFF)).TryGetValue(cell, out uint house) || !HouseRefuses!(house)) return false;
            stopped = house;
            return true;
        }

        var stop = AcClient.Core.World.Housing.HouseBarrier.Stop(_from, to, Barred);
        if (stop is not null) StoppedByHouse = stopped;
        return stop;
    }

    /// <summary>Whether the step, made outdoors, goes over rooms' missing ground; lifts its start out of that ground if it is a little in it.</summary>
    private bool OverRooms(AcClient.Core.World.Position predicted)
    {
        if (!GroundOverRooms) return false;
        var to = predicted.Global;
        // The ground may be the next landblock's, whose border is near.
        const float reach = AcClient.Core.Dat.Scenery.OpenGround.Around;
        bool over = false;
        for (int x = (int)((to.X - reach) / 192f); x <= (int)((to.X + reach) / 192f); x++)
            for (int y = (int)((to.Y - reach) / 192f); y <= (int)((to.Y + reach) / 192f); y++)
            {
                if (!_terrain.HasCollision(x, y, SettleFrames) || _terrain.OpenGroundIn(x, y) is not { } open) continue;
                var corner = new SysVector3(x * 192f, y * 192f, 0);
                if (open.AtWayIn(to - corner, _mover.Radius, _mover.Height)) return false;
                if (!open.Holds(_from - corner, to - corner, _mover.Radius, _mover.Height)) continue;
                over = true;
                if (_terrain.HeightAt(_from.X, _from.Y) is { } ground && _from.Z < ground - 0.02f && _from.Z > ground - 0.35f)
                    _from.Z = ground + 0.01f;
            }
        return over;
    }

    private readonly Dictionary<(int, int), bool> _dungeons = new();

    /// <summary>Whether the landblock is a dungeon (cells only, no landscape); remembered per block.</summary>
    private bool IsDungeon(int x, int y)
    {
        if (!_dungeons.TryGetValue((x, y), out bool dungeon)) _dungeons[(x, y)] = dungeon = _terrain.IsDungeon(x, y);
        return dungeon;
    }

    private static SysVector3 FromGodot(Vector3 v) => AcSpace.Origin + new SysVector3(v.X, -v.Z, v.Y);
}
