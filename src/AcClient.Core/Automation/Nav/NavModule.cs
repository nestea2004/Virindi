using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// Route navigation (LifeTank's clsNav route mode with clsMacro.GoNav and the ST_NAV state): when
/// nothing more important wants control, walk the route's waypoints in order. At the end a
/// <see cref="NavType.Normal"/> route stops (and turns navigation off, as LifeTank unticked
/// "Enable Nav"), <see cref="NavType.Loop"/> starts over at the first waypoint and
/// <see cref="NavType.Reverse"/> turns round. A route is resumed at its current waypoint, or the
/// nearest one when there is none yet (the first, for <see cref="NavRoute.StartAtFirst"/> routes).
/// The waypoint kinds beyond LifeTank's, most from VirindiTank's routes, are done on arrival:
/// portals and recalls wait for the teleport, NPCs and vendors are used and waited for, chat
/// lines are sent, jumps face their heading and jump. Also records routes: <see cref="AddCurrentPosition"/>
/// and, while <see cref="Recording"/>, a waypoint every <see cref="NavSettings.RecordDistance"/> metres.
/// Answers "/lt nav ..." (load a VirindiTank route, start, stop, list).
/// </summary>
public sealed partial class NavModule : BotModule<NavSettings>, IMacroCommandHandler
{
    private const float TeleportJump = 50f;      // a position change this big between ticks is a teleport
    private const double PortalTimeout = 15, RecallTimeout = 25, UseTimeout = 10, NotFoundRetry = 2;
    private const double FaceSeconds = 1, JumpAirSeconds = 1.5, NpcSettleSeconds = 2, VendorSettleSeconds = 1;
    private const int ActionTries = 3;
    private const float PortalSearchRadius = 25f;

    private readonly NavMover _mover = new();
    private readonly NavDetour _detour = new();
    private DateTime _resumeAt;
    private float _lastDistance = float.MaxValue;

    // A waypoint's action under way (portal, recall, NPC, vendor, jump).
    private bool _acting, _sawTeleport, _useDone;
    private uint _useError;
    private int _actionTries, _phase;
    private NavWaypointKind _actionKind;
    private VTankChatCommands.JumpCommand _jump;
    private DateTime _actionDeadline, _phaseUntil;
    private Position _actionFrom;

    public override string Name => "Nav";
    public override MacroState State => MacroState.Nav;
    public override int Priority => Settings.NavPriorityBoost ? 55 : 10;
    public override bool Enabled => Settings.EnableNav;
    public override bool RunsWhenStopped => true; // recording works with the macro stopped

    public NavRoute Route => Settings.Route;
    /// <summary>The waypoint being walked to (-1 before the route is started).</summary>
    public int CurrentIndex { get; private set; } = -1;
    /// <summary>1 forward along the route, -1 on the way back (Reverse routes).</summary>
    public int Direction { get; private set; } = 1;
    public NavWaypoint? Current => CurrentIndex >= 0 && CurrentIndex < Route.Count ? Route.Waypoints[CurrentIndex] : null;
    public bool Recording { get; private set; }
    /// <summary>A once-through route was walked to its end. It stays loaded, but isn't walked again until it is started or loaded anew.</summary>
    public bool Ended { get; private set; }
    /// <summary>Nothing (more) to walk: VirindiTank's "nav route empty".</summary>
    public bool RouteDone => Route.Count == 0 || Ended;
    /// <summary>Raised when waypoints are added or removed (recording, the page's buttons).</summary>
    public event Action? RouteChanged;
    /// <summary>Raised when a once-through route reaches its end (VirindiTank's "nav empty").</summary>
    public event Action? RouteEnded;

    // ------------------------------------------------------------------ route editing

    /// <summary>Replaces the route (a loaded file, a new route); the walk starts again at the nearest waypoint.</summary>
    public void SetRoute(NavRoute route)
    {
        Settings.Route = route;
        Restart();
        RouteChanged?.Invoke();
    }

    /// <summary>Adds a place to the end of the route; one that had been walked to its end goes on to it.</summary>
    public void AddPoint(Position place)
    {
        if (Route.Count == 0) Settings.NavType = NavType.Normal;
        Route.Waypoints.Add(NavWaypoint.At(place, NavGeometry.Coords(place)));
        if (Ended) GoTo(Route.Count - 1);
        SetEnableNav(true);
        RouteChanged?.Invoke();
    }

    /// <summary>Forgets where along the route it was: the next walk starts at the nearest waypoint.</summary>
    public void Restart()
    {
        Ended = _rejoin = false;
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
        var portal = NearestNamed(host, p, "", 0, 10f);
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
        Ended = _rejoin = false;
        _acting = false;
        _resumeAt = default;
        _lastDistance = float.MaxValue;
    }

    /// <summary>The player starts the route: on, and from the beginning if it had been walked to its end.</summary>
    public void StartWalking()
    {
        if (Ended) Restart();
        SetEnableNav(true);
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
        Settings.EnableNav && !RouteDone && ctx.Now >= _resumeAt && ctx.Host.NavPosition is not null && !Recording;

    public override void Begin(BotContext ctx)
    {
        if (ctx.Host.NavPosition is not { } pos) return;
        if (Current is null)
        {
            CurrentIndex = StartIndex(pos);
            Direction = 1;
        }
        _lastDistance = float.MaxValue;
        _mover.Reset(ctx);
        _detour.Reset();
        if (Current is { } wp) ctx.Log(this, $"Heading for {wp.Name} ({wp.Coords})");
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (!Settings.EnableNav) return BotStatus.Done;
        if (ctx.Host.NavPosition is not { } pos) return BotStatus.Running;
        if (_acting) return TickAction(ctx, pos);
        if (Current is not { } wp)
        {
            CurrentIndex = StartIndex(pos);
            if (Current is null) return BotStatus.Done;
            return BotStatus.Running;
        }

        if (InPlace(wp.Kind)) return Arrive(ctx, wp, pos);
        float distance = NavGeometry.Distance2D(pos, wp.Position);
        if (_rejoin)
        {
            // Out of a portal: go on at the nearest waypoint on this side when the next one isn't here.
            _rejoin = false;
            if (distance > 500 && NearestAhead(pos) is >= 0 and var near && near != CurrentIndex)
            {
                CurrentIndex = near;
                _lastDistance = float.MaxValue;
                return BotStatus.Running;
            }
        }
        float radius = Math.Max(0.5f, Settings.WaypointHitRadius);
        if (Settings.NavFarStopRange > 0 && distance > Settings.NavFarStopRange)
        {
            SetEnableNav(false);
            ctx.Log(this, $"Route stopped. {wp.Name} is {distance:0.#} metres away.", BotLogLevel.Warning);
            return BotStatus.Done;
        }
        if (wp.Kind == NavWaypointKind.Portal && Settings.UsePortalDistance > 0)
            radius = Settings.UsePortalDistance;
        // Reached, or just ran past it (close and getting farther: turning back would circle it).
        bool reached = distance <= radius || (distance <= radius * 2 && distance > _lastDistance + 0.05f);
        _lastDistance = distance;
        if (reached) return Arrive(ctx, wp, pos);

        // Straight at the waypoint, or round a wall on the navmesh. A way round found after getting
        // stuck gets a fair try: the recoveries start over (twice per waypoint at most).
        float heading = _detour.Heading(ctx, this, pos, wp.Position, Settings, _stuck, out bool planned);
        if (planned && _stuck) _mover.Reset(ctx);
        _stuck = false;
        if (Settings.OpenDoors)
        {
            IdentifyDoors(ctx, pos);
            OpenDoorAhead(ctx, wp, pos, heading, distance);
            if (ctx.Now < _pickingUntil)
            {
                _mover.Stop(ctx); // stand still while the lock is picked
                return BotStatus.Running;
            }
        }
        int tries = _mover.Tries;
        var step = _mover.Step(ctx, pos, heading, Settings);
        if (_mover.Tries > tries) _stuck = true; // looked for a way round on the next tick
        switch (step)
        {
            case NavMoveResult.GaveUp:
                ctx.Log(this, $"Stuck on the way to {wp.Name}: skipping it", BotLogLevel.Warning);
                if (!Advance()) return Finish(ctx);
                _lastDistance = float.MaxValue;
                break;
        }
        return BotStatus.Running;
    }

    /// <summary>
    /// Steps done where the character stands once their turn comes, as VirindiTank does: the place they were
    /// recorded at is often on the other side of the portal before them.
    /// </summary>
    private static bool InPlace(NavWaypointKind kind) => kind is NavWaypointKind.Chat or NavWaypointKind.Pause or NavWaypointKind.Recall;

    /// <summary>The nearest waypoint that is a place to walk to, of those still to come if one is near, else of all.</summary>
    private int NearestAhead(Position pos)
    {
        int best = -1;
        float distance = 500;
        for (int i = Math.Max(0, CurrentIndex); i < Route.Count; i++)
        {
            if (InPlace(Route.Waypoints[i].Kind)) continue;
            float d = NavGeometry.Distance2D(pos, Route.Waypoints[i].Position);
            if (d < distance) { best = i; distance = d; }
        }
        return best >= 0 ? best : Route.Nearest(pos);
    }

    private bool _stuck, _rejoin;
    private DateTime _nextDoorScan;

    private void OpenDoorAhead(BotContext ctx, NavWaypoint waypoint, Position pos, float heading, float distance)
    {
        // Leave object uses, commands and other scripted waypoint actions to the arrival handler.
        if (waypoint.Kind is not (NavWaypointKind.Point or NavWaypointKind.Checkpoint or NavWaypointKind.Pause)
            || ctx.Now < _nextDoorScan || ctx.Host.NavPlayerControlling || ctx.Host.NavTeleporting
            || !double.IsFinite(Settings.DoorOpenRange) || Settings.DoorOpenRange <= 0) return;
        _nextDoorScan = ctx.Now.AddMilliseconds(200);
        var direction = NavGeometry.Step(heading);
        var origin = pos.Global;
        double closest = Math.Pow(Math.Min(10, Settings.DoorOpenRange), 2);
        WorldObject? candidate = null;
        bool candidateLocked = false;
        foreach (var door in ctx.Host.Objects)
        {
            // Require the flag. Names like "Gate Key" alone are unsafe for automatic use.
            if (!door.IsDoor || !door.IsInWorld || door.Position is not { } at || !Interactions.CanUse(door)) continue;
            var delta = at.Global - origin;
            float squared = delta.LengthSquared();
            if (squared > closest || Math.Abs(delta.Z) > 1.5f) continue;
            float ahead = delta.X * direction.X + delta.Y * direction.Y;
            float lateral = Math.Abs(delta.X * direction.Y - delta.Y * direction.X);
            if (ahead <= 0 || ahead > distance || lateral > Math.Min(ahead, 1.25f)) continue;
            var state = ctx.Host.NavDoorState(door);
            if (state == DoorState.Closed && KnownLocked(ctx, door)) state = DoorState.Locked;
            if (state != DoorState.Closed && (state != DoorState.Locked || Settings.DoorLockpickMargin is null || GivenUp(ctx, door))) continue;
            candidateLocked = state == DoorState.Locked;
            candidate = door;
            closest = squared;
        }
        if (candidate is null) return;
        if (candidateLocked) { PickLock(ctx, candidate); return; }
        // Use toggles a door. Allow time for its motion to arrive before considering a retry.
        _nextDoorScan = ctx.Now.AddSeconds(2);
        _doorPicks.Remove(candidate.Guid); // unlocked: a lock that closes again starts afresh
        ctx.Host.Use(candidate.Guid);
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        _mover.Stop(ctx);
        _detour.Reset();
        // An interrupted action (portal, recall, NPC, jump) is tried again from scratch when navigation resumes.
        if (_acting && _actionKind == NavWaypointKind.Jump) ctx.Host.Steering.Stop();
        _acting = false;
    }

    public override void Attach(BotContext ctx)
    {
        ctx.Host.UseDone += error =>
        {
            if (!_acting || _actionKind is not (NavWaypointKind.NpcTalk or NavWaypointKind.OpenVendor)) return;
            _useDone = true;
            _useError = error;
        };
    }

    /// <summary>Where a walk starts: the first waypoint for once-through routes that ask for it, else the nearest (as VirindiTank does).</summary>
    private int StartIndex(Position pos) => Route.Count == 0 ? -1 : Route.StartAtFirst ? 0 : Route.Nearest(pos);

    private BotStatus Arrive(BotContext ctx, NavWaypoint wp, Position pos)
    {
        switch (wp.Kind)
        {
            case NavWaypointKind.Point or NavWaypointKind.Checkpoint or NavWaypointKind.Pause:
                return Next(ctx, wp);
            case NavWaypointKind.Chat:
                _mover.Stop(ctx);
                if (VTankChatCommands.TryParseJump(wp.Text, out var jump)) return BeginAction(ctx, wp, pos, NavWaypointKind.Jump, jump);
                ctx.Log(this, "Chat: " + wp.Text, BotLogLevel.Action);
                if (!VTankChatCommands.TryRun(ctx, wp.Text, line => ctx.Log(this, line, BotLogLevel.Action)))
                {
                    // Other "/vt" and "/ub" lines (options, meta states, mexec) are the meta runner's.
                    string first = wp.Text.TrimStart().Split(' ', 2)[0].ToLowerInvariant();
                    if (first is "/vt" or "/vtank" or "/ub" or "/utilitybelt" && ctx.TryModule<VTank.Meta.MetaModule>() is { } meta) meta.Command(ctx, wp.Text);
                    else ctx.Host.NavChat(wp.Text);
                }
                return Next(ctx, wp);
            default:
                _mover.Stop(ctx);
                return BeginAction(ctx, wp, pos, wp.Kind, new(wp.Heading, wp.Shift, wp.HoldMs));
        }
    }

    private BotStatus BeginAction(BotContext ctx, NavWaypoint wp, Position pos, NavWaypointKind kind, VTankChatCommands.JumpCommand jump)
    {
        _actionKind = kind;
        _jump = jump;
        _actionTries = 0;
        return StartAction(ctx, wp, pos);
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
        Ended = true;
        CurrentIndex = -1;
        Direction = 1;
        RouteEnded?.Invoke();
        return BotStatus.Done;
    }

    // ------------------------------------------------------------------ waypoint actions

    private BotStatus StartAction(BotContext ctx, NavWaypoint wp, Position pos)
    {
        _actionFrom = pos;
        _sawTeleport = false;
        _useDone = false;
        _useError = 0;
        _phase = 0;
        _acting = true;
        if (ctx.Busy && _actionKind != NavWaypointKind.Jump) { _actionDeadline = ctx.Now; return BotStatus.Running; }
        _actionTries++;
        bool last = _actionTries >= ActionTries;
        switch (_actionKind)
        {
            case NavWaypointKind.Portal or NavWaypointKind.PortalById:
            {
                var portal = _actionKind == NavWaypointKind.PortalById
                    ? ById(ctx.Host, wp.ObjectId) ?? (wp.Target.Length > 0 ? NearestNamed(ctx.Host, wp.Position, wp.Target, wp.ObjectClass, PortalSearchRadius) : null)
                    : NearestNamed(ctx.Host, wp.Position, wp.Target, wp.ObjectClass is 0 ? 14 : wp.ObjectClass, PortalSearchRadius);
                if (portal is null) return NotFound(ctx, wp, _actionKind == NavWaypointKind.PortalById ? $"portal 0x{wp.ObjectId:X8}" : $"portal \"{wp.Target}\"");
                ctx.Log(this, "Using " + portal.Name, BotLogLevel.Action);
                ctx.Host.Use(portal.Guid);
                _actionDeadline = ctx.Now + TimeSpan.FromSeconds(PortalTimeout);
                ctx.Wait(TimeSpan.FromSeconds(1));
                break;
            }
            case NavWaypointKind.Recall:
                ctx.Log(this, "Casting recall " + wp.SpellId, BotLogLevel.Action);
                ctx.Host.Cast(wp.SpellId);
                _actionDeadline = ctx.Now + TimeSpan.FromSeconds(RecallTimeout);
                ctx.Wait(TimeSpan.FromSeconds(1));
                break;
            case NavWaypointKind.NpcTalk or NavWaypointKind.OpenVendor:
            {
                bool vendor = _actionKind == NavWaypointKind.OpenVendor;
                var who = (vendor ? ById(ctx.Host, wp.ObjectId) : null)
                    ?? NearestNamed(ctx.Host, wp.Position, wp.Target, vendor ? 0 : wp.ObjectClass, PortalSearchRadius);
                if (who is null) return NotFound(ctx, wp, (vendor ? "vendor " : "NPC ") + (wp.Target.Length > 0 ? $"\"{wp.Target}\"" : $"0x{wp.ObjectId:X8}"));
                ctx.Log(this, (vendor ? "Opening vendor " : "Talking to ") + who.Name, BotLogLevel.Action);
                ctx.Host.Use(who.Guid);
                _actionDeadline = ctx.Now + TimeSpan.FromSeconds(UseTimeout);
                break;
            }
            case NavWaypointKind.Jump:
                ctx.Log(this, $"Jumping, facing {_jump.Heading:0}°" + (_jump.Shift ? " (in place)" : ""), BotLogLevel.Action);
                ctx.Host.Steering.Steer(JumpHeading, false);
                _phaseUntil = ctx.Now + TimeSpan.FromSeconds(FaceSeconds);
                _actionDeadline = ctx.Now + TimeSpan.FromSeconds(FaceSeconds + JumpAirSeconds + 2);
                break;
            default:
                _acting = false;
                return Next(ctx, wp);
        }
        return BotStatus.Running;

        BotStatus NotFound(BotContext ctx, NavWaypoint wp, string what)
        {
            if (last)
            {
                ctx.Log(this, $"No {what} near {wp.Name}: skipping it", BotLogLevel.Warning);
                _acting = false;
                return Next(ctx, wp);
            }
            // Not in sight yet (still loading the area): look again shortly.
            _actionDeadline = ctx.Now + TimeSpan.FromSeconds(NotFoundRetry);
            return BotStatus.Running;
        }
    }

    private float JumpHeading => NavGeometry.Normalize((float)(_jump.Heading * Math.PI / 180.0));

    private BotStatus TickAction(BotContext ctx, Position pos)
    {
        var wp = Current;
        if (wp is null) { _acting = false; return BotStatus.Running; }
        switch (_actionKind)
        {
            case NavWaypointKind.Portal or NavWaypointKind.PortalById or NavWaypointKind.Recall:
                if (ctx.Host.NavTeleporting) { _sawTeleport = true; return BotStatus.Running; }
                if (_sawTeleport || NavGeometry.Distance2D(_actionFrom, pos) > TeleportJump)
                {
                    ctx.Log(this, "Arrived at " + NavGeometry.Coords(pos));
                    _acting = false;
                    _rejoin = true;
                    return Next(ctx, wp);
                }
                break;

            case NavWaypointKind.NpcTalk or NavWaypointKind.OpenVendor:
                if (_useDone && _useError != 0)
                {
                    ctx.Log(this, $"Using {wp.Target} failed ({AcClient.Core.World.Interaction.WeenieErrors.Describe(_useError)})", BotLogLevel.Warning);
                    _useDone = false;
                    _actionDeadline = ctx.Now; // try again (or give up) below
                }
                else if (_useDone)
                {
                    // Let the NPC have its say (or the vendor window open) before walking off.
                    if (_phase == 0)
                    {
                        _phase = 1;
                        _phaseUntil = ctx.Now + TimeSpan.FromSeconds(_actionKind == NavWaypointKind.NpcTalk ? NpcSettleSeconds : VendorSettleSeconds);
                    }
                    if (ctx.Now < _phaseUntil) return BotStatus.Running;
                    _acting = false;
                    return Next(ctx, wp);
                }
                break;

            case NavWaypointKind.Jump:
                if (_phase == 0)
                {
                    ctx.Host.Steering.Steer(JumpHeading, false);
                    if (ctx.Now < _phaseUntil) return BotStatus.Running;
                    // A running jump unless shift is held, as VirindiTank's jump key presses.
                    if (!_jump.Shift) ctx.Host.Steering.Steer(JumpHeading, true);
                    ctx.Host.NavJump((float)Math.Clamp(_jump.Milliseconds / 1000.0, 0.05, 1.0));
                    _phase = 1;
                    _phaseUntil = ctx.Now + TimeSpan.FromSeconds(JumpAirSeconds);
                    return BotStatus.Running;
                }
                if (ctx.Now < _phaseUntil) return BotStatus.Running;
                ctx.Host.Steering.Stop();
                _acting = false;
                return Next(ctx, wp);
        }
        if (ctx.Now < _actionDeadline) return BotStatus.Running;
        if (_actionTries >= ActionTries)
        {
            string what = _actionKind is NavWaypointKind.NpcTalk or NavWaypointKind.OpenVendor ? "no answer" : "no teleport";
            ctx.Log(this, $"{wp.Name}: {what} after {ActionTries} tries, skipping it", BotLogLevel.Warning);
            _acting = false;
            return Next(ctx, wp);
        }
        return StartAction(ctx, wp, pos);
    }

    private static WorldObject? ById(IBotHost host, uint id) => id != 0 && host.Find(id) is { IsInWorld: true } o ? o : null;

    /// <summary>
    /// The nearest object in the world within <paramref name="within"/> metres named
    /// <paramref name="name"/> (any portal when the name is empty), of Decal's object class
    /// <paramref name="objectClass"/> when it is one this can tell (14 portal, 37 NPC, 24 player, 5 monster).
    /// </summary>
    private static WorldObject? NearestNamed(IBotHost host, Position near, string name, int objectClass, float within)
    {
        WorldObject? best = null;
        float bestDistance = within;
        foreach (var o in host.Objects)
        {
            if (!o.IsInWorld || o.Position is not { } p || o.Guid == host.PlayerGuid) continue;
            bool match = name.Length > 0 ? o.Name.Equals(name, StringComparison.OrdinalIgnoreCase) : (o.Type & ItemType.Portal) != 0;
            if (!match || !OfClass(o, objectClass)) continue;
            float d = NavGeometry.Distance2D(near, p);
            if (d <= bestDistance) { best = o; bestDistance = d; }
        }
        return best;
    }

    /// <summary>Decal's object classes this can tell from what the server sends; any other class matches anything.</summary>
    private static bool OfClass(WorldObject o, int objectClass) => objectClass switch
    {
        14 => (o.Type & ItemType.Portal) != 0,
        24 => o.IsPlayer,
        5 or 37 => o.IsCreature && !o.IsPlayer,
        _ => true,
    };

    // ------------------------------------------------------------------ VirindiTank routes

    /// <summary>
    /// Takes a VirindiTank route: a follow route follows its character, any other replaces the
    /// route and its nav type (Circular loops, Linear goes there and back, Once goes to the end
    /// from the first waypoint and stops). <paramref name="enable"/> also turns navigation (or
    /// follow) on, as VirindiTank walks a loaded route at once. Returns a line saying what it did.
    /// </summary>
    public string Import(VTankNav nav, string name, bool enable)
    {
        if (nav.Type == VTankNavType.Follow)
        {
            Settings.FollowName = nav.FollowName.Trim();
            if (enable || Settings.EnableFollow) SetEnableFollow(Settings.FollowName.Length > 0);
            return $"Route {name}: follow {nav.FollowName}";
        }
        var route = nav.ToNavRoute(name, out var type);
        StopRecording();
        Settings.NavType = type;
        SetRoute(route);
        if (enable) SetEnableNav(true);
        return $"Loaded VirindiTank route {name} ({route.Count} waypoints, {nav.Type})";
    }

    /// <summary>The VirindiTank routes in <see cref="NavSettings.VTankFolder"/>, then its subfolders' (names with their subfolder, without ".nav"); empty if the folder isn't there.</summary>
    public List<string> VTankRouteNames() => VTankFolder.List(Settings.VTankFolder, ".nav").Select(f => f.RelativeName).ToList();

    /// <summary>Whether a VirindiTank route goes by this name.</summary>
    public bool HasVTankRoute(string name) => VTankFolder.Find(Settings.VTankFolder, name, ".nav") is not null;

    /// <summary>Reads (never writes) <paramref name="name"/>.nav from <see cref="NavSettings.VTankFolder"/> and imports it.</summary>
    public (bool Ok, string Message) LoadVTankFile(string name, bool enable)
    {
        name = name.Trim().Trim('"');
        if (name.EndsWith(".nav", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (VTankFolder.Find(Settings.VTankFolder, name, ".nav") is not { } match) return (false, $"No route \"{name}\" in {Settings.VTankFolder}");
        try
        {
            var nav = VTankNav.Parse(File.ReadAllBytes(match.Path));
            return (true, Import(nav, match.Name, enable));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            return (false, $"Couldn't read {match.Name}.nav: {e.Message}");
        }
    }

    // ------------------------------------------------------------------ "/lt nav"

    public IEnumerable<string> CommandHelp =>
    [
        "nav load <name> : walk a VirindiTank route from the VTank folder",
        "nav start | stop : route navigation on or off;  nav list [text] : the VTank routes",
    ];

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        if (!verb.Equals("nav", StringComparison.OrdinalIgnoreCase)) return false;
        string sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";
        string rest = string.Join(' ', args.Skip(1));
        switch (sub)
        {
            case "load" when rest.Length > 0:
                var (_, message) = LoadVTankFile(rest, enable: true);
                reply(message);
                break;
            case "start" or "on":
                StartWalking();
                reply($"Navigation on ({Route.Name}, {Route.Count} waypoints)");
                break;
            case "stop" or "off":
                SetEnableNav(false);
                ctx.Host.Steering.Stop();
                reply("Navigation off");
                break;
            case "list":
                var names = VTankRouteNames().Where(n => rest.Length == 0 || n.Contains(rest, StringComparison.OrdinalIgnoreCase)).ToList();
                reply(names.Count == 0 ? $"No VirindiTank routes{(rest.Length > 0 ? " matching \"" + rest + "\"" : "")} in {Settings.VTankFolder}"
                    : $"{names.Count} route{(names.Count == 1 ? "" : "s")}: " + string.Join(", ", names.Take(40)) + (names.Count > 40 ? ", ..." : ""));
                break;
            default:
                reply("Use: /lt nav load <name> | start | stop | list [text]");
                break;
        }
        return true;
    }
}
