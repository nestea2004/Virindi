using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// Sticky (LifeTank's NAVTYPE_STICKY with clsMacro.GoNavSticky and ST_STICK_NAV): stay by an
/// anchor point. When idle and farther than <see cref="NavSettings.StickyReturnDistance"/> from
/// it, run back. Taking more than <see cref="NavSettings.MaxStickyRun"/> seconds gives up for
/// <see cref="NavSettings.RunPause"/>; ending up farther than <see cref="NavSettings.MaxStickyRange"/>
/// turns sticky off. Below combat (40) in priority, as LifeTank only went back when idle; combat
/// can keep near the anchor with <see cref="OutOfRange"/> (LifeTank's CheckStickyRange).
/// </summary>
public sealed class StickNavModule : BotModule
{
    private readonly NavMover _mover = new();
    private DateTime _runUntil, _pauseUntil;

    public override string Name => "StickNav";
    public override MacroState State => MacroState.StickNav;
    public override int Priority => 38;

    /// <summary>The sticky point, or null when none is set.</summary>
    public Position? Anchor { get; private set; }

    private static NavSettings Settings(BotContext ctx) => ctx.Module<NavModule>().Settings;

    public override bool Enabled => Anchor is not null;

    /// <summary>Sets the sticky point where the player stands and turns sticky on (LifeTank's SetSticky).</summary>
    public bool SetSticky(BotContext ctx)
    {
        if (ctx.Host.NavPosition is not { } p) return false;
        Anchor = p;
        _pauseUntil = default;
        ctx.Module<NavModule>().SetEnableSticky(true);
        ctx.Log(this, "Sticky set at " + NavGeometry.Coords(p), BotLogLevel.Action);
        return true;
    }

    /// <summary>Forgets the sticky point and turns sticky off.</summary>
    public void SetStickyOff(BotContext ctx)
    {
        Anchor = null;
        ctx.Module<NavModule>().Settings.EnableSticky = false;
    }

    /// <summary>True when sticky is on and the player is farther than <paramref name="range"/> from the anchor.</summary>
    public bool OutOfRange(BotContext ctx, float range) =>
        Settings(ctx).EnableSticky && Anchor is { } a && ctx.Host.NavPosition is { } p && NavGeometry.Distance2D(a, p) > range;

    public override void Background(BotContext ctx)
    {
        var s = Settings(ctx);
        if (!s.EnableSticky || Anchor is not { } a || ctx.Host.NavPosition is not { } p) return;
        if (NavGeometry.Distance2D(a, p) > s.MaxStickyRange)
        {
            ctx.Log(this, "Too far from the sticky point: sticky off", BotLogLevel.Warning);
            SetStickyOff(ctx);
        }
    }

    public override bool WantsControl(BotContext ctx)
    {
        var s = Settings(ctx);
        return s.EnableSticky && Anchor is { } a && ctx.Now >= _pauseUntil && ctx.Host.NavPosition is { } p
            && NavGeometry.Distance2D(a, p) > Math.Max(s.StickyReturnDistance, s.StickyRadius);
    }

    public override void Begin(BotContext ctx)
    {
        _runUntil = ctx.Now + TimeSpan.FromSeconds(Settings(ctx).MaxStickyRun);
        _mover.Reset(ctx);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var s = Settings(ctx);
        if (!s.EnableSticky || Anchor is not { } a) return BotStatus.Done;
        if (ctx.Host.NavPosition is not { } p) return BotStatus.Running;
        if (NavGeometry.Distance2D(a, p) <= s.StickyRadius)
        {
            _mover.Stop(ctx);
            return BotStatus.Done;
        }
        if (ctx.Now >= _runUntil || _mover.Step(ctx, p, NavGeometry.HeadingTo(p, a), s) == NavMoveResult.GaveUp)
        {
            ctx.Log(this, $"Couldn't get back to the sticky point: trying again in {s.RunPause:0} s", BotLogLevel.Warning);
            _pauseUntil = ctx.Now + TimeSpan.FromSeconds(s.RunPause);
            _mover.Stop(ctx);
            return BotStatus.Done;
        }
        return BotStatus.Running;
    }

    public override void End(BotContext ctx, bool interrupted) => _mover.Stop(ctx);
}
