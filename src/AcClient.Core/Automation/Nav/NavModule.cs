using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// Route navigation (LifeTank's clsNav route mode with clsMacro.GoNav and the ST_NAV state): when
/// nothing more important wants control, walk the route's waypoints in order. At the end a
/// <see cref="NavType.Normal"/> route stops (and turns navigation off, as LifeTank unticked
/// "Enable Nav"), <see cref="NavType.Loop"/> starts over at the first waypoint and
/// <see cref="NavType.Reverse"/> turns round. A route is resumed at its current waypoint, or the
/// nearest one when there is none yet. Portal and recall waypoints (an addition) use the portal or
/// cast the spell and wait for the teleport. Also records routes: <see cref="AddCurrentPosition"/>
/// and, while <see cref="Recording"/>, a waypoint every <see cref="NavSettings.RecordDistance"/> metres.
/// </summary>
public sealed class NavModule : BotModule<NavSettings>
{
    private const float TeleportJump = 50f;      // a position change this big between ticks is a teleport
    private const double PortalTimeout = 15, RecallTimeout = 25;
    private const int ActionTries = 3;
    private const float PortalSearchRadius = 25f;

    private readonly NavMover _mover = new();
    private DateTime _resumeAt;
    private float _lastDistance = float.MaxValue;

    // A portal / recall under way.
    private bool _acting, _sawTeleport;
    private int _actionTries;
    private DateTime _actionDeadline;
    private Position _actionFrom;

    public override string Name => "Nav";
    public override MacroState State => MacroState.Nav;
    public override int Priority => 10;
    public override bool Enabled => Settings.EnableNav;
    public override bool RunsWhenStopped => true; // recording works with the macro stopped

    public NavRoute Route => Settings.Route;
    /// <summary>The waypoint being walked to (-1 before the route is started).</summary>
    public int CurrentIndex { get; private set; } = -1;
    /// <summary>1 forward along the route, -1 on the way back (Reverse routes).</summary>
    public int Direction { get; private set; } = 1;
    public NavWaypoint? Current => CurrentIndex >= 0 && CurrentIndex < Route.Count ? Route.Waypoints[CurrentIndex] : null;
    public bool Recording { get; private set; }
    /// <summary>Raised when waypoints are added or removed (recording, the page's buttons).</summary>
    public event Action? RouteChanged;

    // ------------------------------------------------------------------ route editing

    /// <summary>Replaces the route (a loaded file, a new route); the walk starts again at the nearest waypoint.</summary>
    public void SetRoute(NavRoute route)
    {
        Settings.Route = route;
        Restart();
        RouteChanged?.Invoke();
    }

    /// <summary>Forgets where along the route it was: the next walk starts at the nearest waypoint.</summary>
    public void Restart()
    {
        CurrentIndex = -1;
        Direction = 1;
        _acting = false;
        _resumeAt = default;
    }

    /// <summary>Adds a waypoint where the player is (LifeTank's AddCurLoc). Null if the position isn't known.</summary>
    public NavWaypoint? AddCurrentPosition(IBotHost host, string? name = null)
    {
        if (host.NavPosition is not { } p) return null;
        var wp = Route.Add(p, name);
        RouteChanged?.Invoke();
        return wp;
    }

    /// <summary>Adds a waypoint here that uses the nearest portal (within 10 m). Null if there is none.</summary>
    public NavWaypoint? AddPortal(IBotHost host)
    {
        if (host.NavPosition is not { } p) return null;
        var portal = NearestPortal(host, p, "", 10f);
        if (portal is null) return null;
        var wp = Route.Add(p, "Portal: " + portal.Name);
        wp.Kind = NavWaypointKind.Portal;
        wp.Target = portal.Name;
        RouteChanged?.Invoke();
        return wp;
    }

    /// <summary>Adds a waypoint here that casts <paramref name="spellId"/> (a recall) and waits for the teleport.</summary>
    public NavWaypoint? AddRecall(IBotHost host, uint spellId)
    {
        if (host.NavPosition is not { } p || spellId == 0) return null;
        var wp = Route.Add(p, "Recall " + spellId);
        wp.Kind = NavWaypointKind.Recall;
        wp.SpellId = spellId;
        RouteChanged?.Invoke();
        return wp;
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= Route.Count) return;
        Route.Waypoints.RemoveAt(index);
        if (CurrentIndex >= Route.Count || index == CurrentIndex) CurrentIndex = -1;
        else if (index < CurrentIndex) CurrentIndex--;
        RouteChanged?.Invoke();
    }

    public void ClearRoute()
    {
        Route.Clear();
        Restart();
        RouteChanged?.Invoke();
    }

    /// <summary>Starts adding a waypoint every <see cref="NavSettings.RecordDistance"/> metres walked (one now).</summary>
    public void StartRecording(IBotHost host)
    {
        Recording = true;
        Record(host.NavPosition, force: Route.Count == 0);
    }

    public void StopRecording() => Recording = false;

    /// <summary>Walk to this waypoint next.</summary>
    public void GoTo(int index)
    {
        if (index < 0 || index >= Route.Count) return;
        CurrentIndex = index;
        _acting = false;
        _resumeAt = default;
        _lastDistance = float.MaxValue;
    }

    /// <summary>Turns route navigation on (and sticky and follow off, as LifeTank's check boxes did) or off.</summary>
    public void SetEnableNav(bool on)
    {
        Settings.EnableNav = on;
        if (on) { Settings.EnableSticky = false; Settings.EnableFollow = false; _resumeAt = default; }
    }

    public void SetEnableSticky(bool on)
    {
        Settings.EnableSticky = on;
        if (on) { Settings.EnableNav = false; Settings.EnableFollow = false; }
    }

    public void SetEnableFollow(bool on)
    {
        Settings.EnableFollow = on;
        if (on) { Settings.EnableNav = false; Settings.EnableSticky = false; }
    }

    // ------------------------------------------------------------------ the module

    public override void Background(BotContext ctx)
    {
        if (Recording) Record(ctx.Host.NavPosition, force: false);
    }

    private void Record(Position? pos, bool force)
    {
        if (pos is not { } p) return;
        var last = Route.Count > 0 ? Route.Waypoints[^1] : null;
        if (!force && last is not null && NavGeometry.Distance2D(last.Position, p) < Math.Max(1f, Settings.RecordDistance)) return;
        Route.Add(p);
        RouteChanged?.Invoke();
    }

    public override bool WantsControl(BotContext ctx) =>
        Settings.EnableNav && Route.Count > 0 && ctx.Now >= _resumeAt && ctx.Host.NavPosition is not null && !Recording;

    public override void Begin(BotContext ctx)
    {
        if (ctx.Host.NavPosition is not { } pos) return;
        if (Current is null)
        {
            CurrentIndex = Route.Nearest(pos);
            Direction = 1;
        }
        _lastDistance = float.MaxValue;
        _mover.Reset(ctx);
        if (Current is { } wp) ctx.Log(this, $"Heading for {wp.Name} ({wp.Coords})");
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (!Settings.EnableNav) return BotStatus.Done;
        if (ctx.Host.NavPosition is not { } pos) return BotStatus.Running;
        if (_acting) return TickAction(ctx, pos);
        if (Current is not { } wp)
        {
            CurrentIndex = Route.Nearest(pos);
            if (Current is null) return BotStatus.Done;
            return BotStatus.Running;
        }

        float distance = NavGeometry.Distance2D(pos, wp.Position);
        float radius = Math.Max(0.5f, Settings.WaypointHitRadius);
        // Reached, or just ran past it (close and getting farther: turning back would circle it).
        bool reached = distance <= radius || (distance <= radius * 2 && distance > _lastDistance + 0.05f);
        _lastDistance = distance;
        if (reached) return Arrive(ctx, wp, pos);

        switch (_mover.Step(ctx, pos, NavGeometry.HeadingTo(pos, wp.Position), Settings))
        {
            case NavMoveResult.GaveUp:
                ctx.Log(this, $"Stuck on the way to {wp.Name}: skipping it", BotLogLevel.Warning);
                if (!Advance()) return Finish(ctx);
                _lastDistance = float.MaxValue;
                break;
        }
        return BotStatus.Running;
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        _mover.Stop(ctx);
        // An interrupted portal / recall is tried again from scratch when navigation resumes.
        _acting = false;
    }

    private BotStatus Arrive(BotContext ctx, NavWaypoint wp, Position pos)
    {
        if (wp.Kind != NavWaypointKind.Point)
        {
            _mover.Stop(ctx);
            _actionTries = 0;
            return StartAction(ctx, wp, pos);
        }
        return Next(ctx, wp);
    }

    /// <summary>Done with <paramref name="wp"/>: on to the next waypoint, after its pause.</summary>
    private BotStatus Next(BotContext ctx, NavWaypoint wp)
    {
        if (!Advance()) return Finish(ctx);
        _lastDistance = float.MaxValue;
        _mover.Reset(ctx);
        double pause = Math.Max(wp.Pause, Settings.WaypointDelay);
        if (pause > 0)
        {
            // As LifeTank: stop, let the rest of the macro look around, then go on.
            _mover.Stop(ctx);
            _resumeAt = ctx.Now + TimeSpan.FromSeconds(pause);
            return BotStatus.Done;
        }
        if (Current is { } next) ctx.Log(this, $"Heading for {next.Name} ({next.Coords})");
        return BotStatus.Running;
    }

    /// <summary>Moves to the next waypoint; false when a Normal route (or a one-waypoint route) is over.</summary>
    public bool Advance()
    {
        int n = Route.Count;
        if (n == 0) return false;
        int next = CurrentIndex + Direction;
        if (next >= 0 && next < n) { CurrentIndex = next; return true; }
        if (n < 2) return false;
        switch (Settings.NavType)
        {
            case NavType.Loop:
                Direction = 1;
                CurrentIndex = 0;
                return true;
            case NavType.Reverse:
                Direction = -Direction;
                CurrentIndex += Direction;
                return true;
            default:
                return false;
        }
    }

    private BotStatus Finish(BotContext ctx)
    {
        _mover.Stop(ctx);
        ctx.Log(this, "End of route reached: navigation off (set the nav type to Loop or Reverse to keep going)", BotLogLevel.Action);
        Settings.EnableNav = false;
        CurrentIndex = -1;
        Direction = 1;
        return BotStatus.Done;
    }

    // ------------------------------------------------------------------ portals and recalls

    private BotStatus StartAction(BotContext ctx, NavWaypoint wp, Position pos)
    {
        if (ctx.Busy) { _acting = true; _sawTeleport = false; _actionDeadline = ctx.Now; _actionFrom = pos; return BotStatus.Running; }
        _actionFrom = pos;
        _sawTeleport = false;
        _actionTries++;
        if (wp.Kind == NavWaypointKind.Portal)
        {
            var portal = NearestPortal(ctx.Host, wp.Position, wp.Target, PortalSearchRadius);
            if (portal is null)
            {
                ctx.Log(this, $"No portal \"{wp.Target}\" near {wp.Name}: skipping it", BotLogLevel.Warning);
                _acting = false;
                return Next(ctx, wp);
            }
            ctx.Log(this, "Using " + portal.Name, BotLogLevel.Action);
            ctx.Host.Use(portal.Guid);
            _actionDeadline = ctx.Now + TimeSpan.FromSeconds(PortalTimeout);
        }
        else
        {
            ctx.Log(this, "Casting recall " + wp.SpellId, BotLogLevel.Action);
            ctx.Host.Cast(wp.SpellId);
            _actionDeadline = ctx.Now + TimeSpan.FromSeconds(RecallTimeout);
        }
        ctx.Wait(TimeSpan.FromSeconds(1));
        _acting = true;
        return BotStatus.Running;
    }

    private BotStatus TickAction(BotContext ctx, Position pos)
    {
        var wp = Current;
        if (wp is null) { _acting = false; return BotStatus.Running; }
        if (ctx.Host.NavTeleporting) { _sawTeleport = true; return BotStatus.Running; }
        if (_sawTeleport || NavGeometry.Distance2D(_actionFrom, pos) > TeleportJump)
        {
            ctx.Log(this, "Arrived at " + NavGeometry.Coords(pos));
            _acting = false;
            var status = Next(ctx, wp);
            // Resume at whichever waypoint is nearest on this side, if the next one isn't here.
            if (status == BotStatus.Running && Current is { } next && NavGeometry.Distance2D(pos, next.Position) > 500)
            {
                int near = Route.Nearest(pos);
                if (near >= 0) CurrentIndex = near;
            }
            return status;
        }
        if (ctx.Now < _actionDeadline) return BotStatus.Running;
        if (_actionTries >= ActionTries)
        {
            ctx.Log(this, $"{wp.Name}: no teleport after {ActionTries} tries, skipping it", BotLogLevel.Warning);
            _acting = false;
            return Next(ctx, wp);
        }
        return StartAction(ctx, wp, pos);
    }

    private static WorldObject? NearestPortal(IBotHost host, Position near, string name, float within)
    {
        WorldObject? best = null;
        float bestDistance = within;
        foreach (var o in host.Objects)
        {
            if (!o.IsInWorld || o.Position is not { } p) continue;
            bool match = name.Length > 0 ? o.Name.Equals(name, StringComparison.OrdinalIgnoreCase) : (o.Type & ItemType.Portal) != 0;
            if (!match) continue;
            float d = NavGeometry.Distance2D(near, p);
            if (d <= bestDistance) { best = o; bestDistance = d; }
        }
        return best;
    }
}
