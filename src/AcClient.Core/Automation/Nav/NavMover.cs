using AcClient.Core.World;

namespace AcClient.Core.Automation.Nav;

/// <summary>What a <see cref="NavMover"/> step came to.</summary>
public enum NavMoveResult
{
    /// <summary>Running toward the target (or holding off while the player steers).</summary>
    Moving,
    /// <summary>Stuck: trying a way round (a jump, a sidestep, a turn aside).</summary>
    Recovering,
    /// <summary>Every recovery failed: the caller should give this target up.</summary>
    GaveUp,
}

/// <summary>
/// Runs the character toward a heading through the host's steering and notices when it gets
/// nowhere: no more than <see cref="NavSettings.StuckDistance"/> moved in
/// <see cref="NavSettings.StuckSeconds"/>. Each time it is stuck it tries the next recovery:
/// jump, sidestep left, sidestep right, turn 90° right and run, turn 90° left and run; after
/// <see cref="NavSettings.MaxStuckRetries"/> it gives up. Time the player spends steering is not counted.
/// </summary>
public sealed class NavMover
{
    private Position? _anchor;
    private DateTime _anchorTime, _maneuverUntil, _lastStuck;
    private float? _maneuverTurn;
    private bool _strafing;

    /// <summary>Recoveries tried since the last real progress.</summary>
    public int Tries { get; private set; }
    public bool InManeuver { get; private set; }

    public void Reset(BotContext ctx)
    {
        _anchor = ctx.Host.NavPosition;
        _anchorTime = ctx.Now;
        Tries = 0;
        EndManeuver(ctx);
    }

    /// <summary>Stops steering and any sidestep.</summary>
    public void Stop(BotContext ctx)
    {
        EndManeuver(ctx);
        ctx.Host.Steering.Stop();
    }

    /// <summary>One step toward <paramref name="heading"/> from <paramref name="pos"/>.</summary>
    public NavMoveResult Step(BotContext ctx, Position pos, float heading, NavSettings s)
    {
        var now = ctx.Now;
        if (ctx.Host.NavPlayerControlling)
        {
            // The player has the keys: don't fight them, and don't call it stuck.
            _anchor = pos;
            _anchorTime = now;
            return NavMoveResult.Moving;
        }

        if (InManeuver)
        {
            if (now < _maneuverUntil)
            {
                ctx.Host.Steering.Steer(_maneuverTurn is { } t ? NavGeometry.Normalize(heading + t) : heading, run: true);
                return NavMoveResult.Recovering;
            }
            EndManeuver(ctx);
            _anchor = pos;
            _anchorTime = now;
        }

        if (_anchor is not { } anchor || NavGeometry.Distance2D(anchor, pos) >= s.StuckDistance || MathF.Abs(anchor.Local.Z - pos.Local.Z) > 3)
        {
            _anchor = pos;
            _anchorTime = now;
            // A good stretch without getting stuck again: start the recoveries over.
            if (Tries > 0 && (now - _lastStuck).TotalSeconds > s.StuckSeconds * 2) Tries = 0;
        }
        else if ((now - _anchorTime).TotalSeconds >= s.StuckSeconds)
        {
            _lastStuck = now;
            if (++Tries > s.MaxStuckRetries)
            {
                Tries = 0;
                _anchor = pos;
                _anchorTime = now;
                return NavMoveResult.GaveUp;
            }
            StartManeuver(ctx, heading);
            return NavMoveResult.Recovering;
        }

        ctx.Host.Steering.Steer(heading, run: true);
        return NavMoveResult.Moving;
    }

    private void StartManeuver(BotContext ctx, float heading)
    {
        InManeuver = true;
        _maneuverTurn = null;
        double seconds = 1;
        switch ((Tries - 1) % 5)
        {
            case 0: ctx.Host.NavJump(0.6f); seconds = 1.2; break;
            case 1: ctx.Host.NavStrafe(-1); _strafing = true; break;
            case 2: ctx.Host.NavStrafe(1); _strafing = true; break;
            case 3: _maneuverTurn = MathF.PI / 2; seconds = 1.5; break;
            default: _maneuverTurn = -MathF.PI / 2; seconds = 1.5; break;
        }
        _maneuverUntil = ctx.Now + TimeSpan.FromSeconds(seconds);
        ctx.Host.Steering.Steer(_maneuverTurn is { } t ? NavGeometry.Normalize(heading + t) : heading, run: true);
    }

    private void EndManeuver(BotContext ctx)
    {
        if (_strafing) ctx.Host.NavStrafe(0);
        _strafing = false;
        InManeuver = false;
        _maneuverTurn = null;
    }
}
