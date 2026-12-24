using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// The way round a wall: through the game's own rooms indoors (<see cref="CellPaths"/>), on
/// RynthNav's navmesh outdoors (<see cref="NavMeshPaths"/>). When a target is
/// new and the straight walk to it leaves the navmesh (a wall, a corner, a drop), the navmesh's
/// path is walked corner by corner instead; when the walk gets stuck, a path is asked for from
/// where the character stands. Where the straight walk is clear, or there is no navmesh, it is
/// the straight heading as before, and the jump and sidestep recoveries stay the last resort.
/// </summary>
public sealed class NavDetour
{
    /// <summary>A corner this close counts as passed.</summary>
    public const float CornerRadius = 1.2f;
    /// <summary>Paths asked for after getting stuck, per target.</summary>
    public const int MaxStuckPlans = 2;

    private List<Position>? _corners;
    private int _next;
    private Position? _goal;
    private int _stuckPlans;

    /// <summary>Corners left to walk (0: straight at the target).</summary>
    public int CornersLeft => _corners is { } c ? c.Count - _next : 0;

    public void Reset()
    {
        _corners = null;
        _goal = null;
        _stuckPlans = 0;
    }

    /// <summary>
    /// The heading to run on toward <paramref name="target"/>. <paramref name="stuck"/>: the walk
    /// just got stuck, so a way round is looked for from here (at most <see cref="MaxStuckPlans"/>
    /// times per target); true is returned in <paramref name="planned"/> when one was found, so the
    /// caller can give it a fair try before the next recovery.
    /// </summary>
    public float Heading(BotContext ctx, BotModule module, Position pos, Position target, NavSettings s, bool stuck, out bool planned)
    {
        planned = false;
        // Indoors (a dungeon, a building) the game's own rooms are walked; outdoors RynthNav's navmesh.
        IWalkPaths? paths = !s.UseNavMesh ? null
            : pos.IsIndoors && ctx.Host.CellPaths is { } rooms && rooms.Covers(pos, target) ? rooms
            : ctx.Host.NavPaths;
        if (paths is null) return NavGeometry.HeadingTo(pos, target);

        if (_goal != target)
        {
            Reset();
            _goal = target;
            if (paths.StraightIsClear(pos, target) == false) planned = Plan(ctx, module, paths, pos, target, "the straight way is blocked");
        }
        else if (stuck && _stuckPlans < MaxStuckPlans)
        {
            _stuckPlans++;
            planned = Plan(ctx, module, paths, pos, target, "stuck");
        }

        if (_corners is { } c)
        {
            while (_next < c.Count && NavGeometry.Distance2D(pos, c[_next]) <= CornerRadius) _next++;
            if (_next < c.Count) return NavGeometry.HeadingTo(pos, c[_next]);
            _corners = null; // every corner passed: straight on to the target
        }
        return NavGeometry.HeadingTo(pos, target);
    }

    private bool Plan(BotContext ctx, BotModule module, IWalkPaths paths, Position pos, Position target, string why)
    {
        var path = paths.FindPath(pos, target);
        // The last corner is the goal itself (or the reachable spot nearest it): the target is walked to after the turns.
        if (path is { Count: > 1 })
        {
            path.RemoveAt(path.Count - 1);
            _corners = path;
            _next = 0;
            ctx.Log(module, $"Going round ({why}): {path.Count} turn{(path.Count == 1 ? "" : "s")} {paths.Source}", BotLogLevel.Info);
            return true;
        }
        _corners = null;
        if (path is null && paths.LastNote != "") ctx.Log(module, $"No way round ({why}): {paths.LastNote}", BotLogLevel.Info);
        return false;
    }
}
