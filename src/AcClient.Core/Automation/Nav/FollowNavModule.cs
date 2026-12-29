using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// Follow (LifeTank's NAVTYPE_FOLLOW with clsMacro.GoNavFollow and ST_FOLLOW_NAV): keep near a
/// named player. Once they are <see cref="NavSettings.FollowRange"/> away, run after them until
/// within <see cref="NavSettings.FollowStickDistance"/>; farther than
/// <see cref="NavSettings.FollowDistanceLost"/> they are lost. Unless
/// <see cref="NavSettings.NoCombatFollow"/>, fighting comes first: it holds off (and stops
/// following) while a combat module wants control, as LifeTank went idle on finding a target.
/// </summary>
public sealed class FollowNavModule : BotModule
{
    private readonly NavMover _mover = new();
    private bool _lostReported;
    private uint _leader;
    private readonly Queue<Position> _trail = new();
    private Position? _last;

    public override void Background(BotContext ctx)
    {
        if (ctx.TryModule<NavModule>()?.Settings is not { EnableFollow: true, FollowAroundCorners: true } s ||
            ctx.Host.NavPosition is not { } me ||
            FindTarget(ctx.Host, s.FollowName, me) is not { Position: { } pos } leader ||
            NavGeometry.Distance2D(me, pos) > s.FollowDistanceLost)
        {
            _trail.Clear();
            _last = null;
            return;
        }
        if (_leader != leader.Guid || _last is { } last && NavGeometry.Distance2D(last, pos) > 12)
        {
            _leader = leader.Guid;
            _trail.Clear();
            _last = null;
        }
        if (_last is null || NavGeometry.Distance2D(_last.Value, pos) >= 1.5f)
        {
            _last = pos;
            _trail.Enqueue(pos);
            if (_trail.Count > 64) _trail.Dequeue();
        }
        while (_trail.TryPeek(out var point) && NavGeometry.Distance2D(me, point) <= 1.6f)
            _trail.Dequeue();
    }

    public override string Name => "FollowNav";
    public override MacroState State => MacroState.FollowNav;
    /// <summary>Just above combat (40): with "follow even in combat" it isn't interrupted by it.</summary>
    public override int Priority => 42;

    private static NavSettings Settings(BotContext ctx) => ctx.Module<NavModule>().Settings;

    /// <summary>Who is followed: the nearest object in the world with that name (not the player).</summary>
    public static WorldObject? FindTarget(IBotHost host, string name, Position? near)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        WorldObject? best = null;
        float bestDistance = float.MaxValue;
        foreach (var o in host.Objects)
        {
            if (o.Guid == host.PlayerGuid || !o.IsInWorld || o.Position is not { } p) continue;
            if (!o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            float d = near is { } n ? NavGeometry.Distance2D(n, p) : 0;
            if (d < bestDistance) { best = o; bestDistance = d; }
        }
        return best;
    }

    /// <summary>Follows <paramref name="name"/> (LifeTank's SetFollow, by name instead of the selection).</summary>
    public void SetFollow(BotContext ctx, string name)
    {
        var s = Settings(ctx);
        s.FollowName = name.Trim();
        ctx.Module<NavModule>().SetEnableFollow(s.FollowName.Length > 0);
        _lostReported = false;
        if (s.FollowName.Length > 0) ctx.Log(this, "Now following " + s.FollowName, BotLogLevel.Action);
    }

    public void SetFollowOff(BotContext ctx) => Settings(ctx).EnableFollow = false;

    private bool CombatWanted(BotContext ctx)
    {
        if (Settings(ctx).NoCombatFollow) return false;
        foreach (var m in ctx.Engine.Modules)
        {
            if (m == this || m.State != MacroState.Combat || !m.Enabled) continue;
            try { if (ctx.Engine.Current == m || m.WantsControl(ctx)) return true; }
            catch { }
        }
        return false;
    }

    public override bool WantsControl(BotContext ctx)
    {
        var s = Settings(ctx);
        if (!s.EnableFollow || ctx.Host.NavPosition is not { } me) return false;
        var target = FindTarget(ctx.Host, s.FollowName, me);
        if (target?.Position is not { } tp || NavGeometry.Distance2D(me, tp) > s.FollowDistanceLost)
        {
            if (!_lostReported) ctx.Log(this, $"Can't see {s.FollowName} to follow", BotLogLevel.Warning);
            _lostReported = true;
            return false;
        }
        _lostReported = false;
        return NavGeometry.Distance2D(me, tp) >= s.FollowRange && !CombatWanted(ctx);
    }

    public override void Begin(BotContext ctx) => _mover.Reset(ctx);

    public override BotStatus Tick(BotContext ctx)
    {
        var s = Settings(ctx);
        if (!s.EnableFollow) return BotStatus.Done;
        if (ctx.Host.NavPosition is not { } me) return BotStatus.Running;
        var target = FindTarget(ctx.Host, s.FollowName, me);
        if (target?.Position is not { } tp)
        {
            _mover.Stop(ctx);
            return BotStatus.Done;
        }
        float d = NavGeometry.Distance2D(me, tp);
        if (d <= s.FollowStickDistance || d > s.FollowDistanceLost || CombatWanted(ctx))
        {
            _mover.Stop(ctx);
            return BotStatus.Done;
        }
        if (_mover.Step(ctx, me, NavGeometry.HeadingTo(me, s.FollowAroundCorners && _trail.TryPeek(out var next) ? next : tp), s) == NavMoveResult.GaveUp)
            ctx.Log(this, $"Stuck following {target.Name}", BotLogLevel.Warning);
        return BotStatus.Running;
    }

    public override void End(BotContext ctx, bool interrupted) => _mover.Stop(ctx);
}
