using System.Globalization;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// The jump itself: how long it was charged (0..1), the way the movement keys point as it is let go
/// (<paramref name="Forward"/> -1 back, <paramref name="Strafe"/> -1 left), whether shift (walk) is
/// held, and the exact heading to leap at (radians clockwise from north; null: as the character stands).
/// </summary>
public readonly record struct NavLeap(float Power, int Forward = 0, int Strafe = 0, bool Walk = false, float? Heading = null);

/// <summary>A jump asked for by command: <paramref name="Degrees"/> clockwise from north, or null to jump the way the character faces.</summary>
public readonly record struct JumpOrder(double? Degrees, double Milliseconds, int Forward = 0, int Strafe = 0, bool Walk = false)
{
    /// <summary>
    /// UtilityBelt's "jump[swzxc] [heading] [milliseconds]": w forward, x back, z left, c right,
    /// s shift held. One number is the time held, not a heading; no number is a tap.
    /// Null when it doesn't read, with what is wrong in <paramref name="error"/>.
    /// </summary>
    public static JumpOrder? Parse(string verb, string rest, out string error)
    {
        error = "Use: jump[swzxc] [heading 0-360] [milliseconds 0-1000]";
        string keys = verb.ToLowerInvariant();
        if (!keys.StartsWith("jump", StringComparison.Ordinal) || keys[4..].Any(c => !"swzxc".Contains(c))) return null;
        keys = keys[4..];
        var numbers = new List<double>();
        foreach (string word in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) return null;
            numbers.Add(n);
        }
        if (numbers.Count > 2) return null;
        double ms = numbers.Count == 0 ? 0 : numbers[^1];
        double? heading = numbers.Count == 2 ? numbers[0] : null;
        if (ms is < 0 or > 1000) { error = $"A jump is held for 0 to 1000 milliseconds, not {ms:0}."; return null; }
        if (heading is < 0 or > 360) { error = $"A heading is 0 to 360 degrees, not {heading:0}."; return null; }
        error = "";
        return new JumpOrder(heading, ms,
            (keys.Contains('w') ? 1 : 0) - (keys.Contains('x') ? 1 : 0),
            (keys.Contains('c') ? 1 : 0) - (keys.Contains('z') ? 1 : 0),
            keys.Contains('s'));
    }
}

/// <summary>
/// Does the jumps metas and chat commands ask for ("/ub jumpsw 180 500"): turns to the heading,
/// charges the jump standing still, leaps the way the keys point and waits for the landing.
/// Routes, combat and the rest are held off meanwhile; the player's own keys hold the jump off.
/// </summary>
public sealed class JumpModule : BotModule
{
    /// <summary>Facing within this many degrees will do: the leap itself is at the exact heading.</summary>
    public const double FaceTolerance = 4;
    /// <summary>What will do once turning has gone on for <see cref="SettleSeconds"/> (few frames a second turn coarsely).</summary>
    public const double SettledTolerance = 10;
    public const double SettleSeconds = 1.5, TurnTimeout = 5, LeapTimeout = 1, Timeout = 20;
    public const int Tries = 3;

    private enum Phase { None, Waiting, Turning, Charging, Leaping, InAir }

    private Phase _phase;
    private JumpOrder _order;
    private DateTime _phaseAt, _deadline;
    private int _tries, _jumpsBefore;
    private bool _forMacro;

    public override MacroState State => MacroState.Nav;
    public override int Priority => 110;
    public override bool CanBeInterrupted => false;
    public override bool RunsWhenStopped => true; // typed in chat

    public bool Jumping => _phase != Phase.None;

    /// <summary>Asks for a jump. False while one is still under way.</summary>
    public bool Jump(BotContext ctx, JumpOrder order)
    {
        if (Jumping) { ctx.Log(this, "Already jumping"); return false; }
        _order = order;
        _tries = 0;
        _forMacro = Active(ctx);
        _deadline = ctx.Now.AddSeconds(Timeout);
        Enter(ctx, Phase.Waiting);
        string way = (order.Forward, order.Strafe) switch
        {
            (0, 0) => "in place",
            (var f, 0) => f > 0 ? "forward" : "back",
            (0, var s) => s > 0 ? "right" : "left",
            var (f, s) => (f > 0 ? "forward" : "back") + (s > 0 ? " and right" : " and left"),
        };
        ctx.Log(this, $"Jumping {way}{(order.Degrees is { } d ? $", facing {d:0}°" : "")}, held {order.Milliseconds:0} ms", BotLogLevel.Action);
        return true;
    }

    private static bool Active(BotContext ctx) => ctx.Engine.Running && !ctx.Engine.Paused;

    public override bool WantsControl(BotContext ctx) => Jumping;
    public override BotStatus Tick(BotContext ctx) => Jumping ? BotStatus.Running : BotStatus.Done;
    public override void End(BotContext ctx, bool interrupted) { if (Jumping) Finish(ctx); }

    public override void Background(BotContext ctx)
    {
        if (!Jumping) return;
        var host = ctx.Host;
        // The macro stopped or paused under it, or a portal took the character away.
        if ((_forMacro && !Active(ctx)) || host.NavTeleporting) { Finish(ctx); return; }
        if (ctx.Now >= _deadline)
        {
            if (_phase != Phase.InAir) ctx.Log(this, "Couldn't jump", BotLogLevel.Warning);
            Finish(ctx);
            return;
        }
        // While the macro runs, whatever steers now lets go first.
        if (Active(ctx) && ctx.Engine.Current != this) return;
        if (_phase < Phase.InAir && host.NavPlayerControlling) { Enter(ctx, Phase.Waiting); return; }

        double spent = (ctx.Now - _phaseAt).TotalSeconds;
        switch (_phase)
        {
            case Phase.Waiting:
                if (host.NavAirborne || host.NavPosition is null) return;
                host.Steering.Stop();
                host.NavStrafe(0);
                host.NavHold(0, 0);
                Enter(ctx, Phase.Turning);
                goto case Phase.Turning;

            case Phase.Turning:
                if (Heading is { } want && host.NavPosition is { } p)
                {
                    host.Steering.Steer(want, run: false);
                    double off = Math.Abs(NavGeometry.Wrap(want - p.Heading)) * 180 / Math.PI;
                    if (off > FaceTolerance && !(spent >= SettleSeconds && off <= SettledTolerance))
                    {
                        if (spent < TurnTimeout) return;
                        ctx.Log(this, "Couldn't turn to jump", BotLogLevel.Warning);
                        Finish(ctx);
                        return;
                    }
                }
                Enter(ctx, Phase.Charging);
                return;

            case Phase.Charging:
                if (spent * 1000 < _order.Milliseconds) return;
                Leap(ctx);
                return;

            case Phase.Leaping:
                if (host.NavJumps != _jumpsBefore) { host.Steering.Stop(); Enter(ctx, Phase.InAir); return; }
                if (spent < LeapTimeout) return;
                if (_tries < Tries) { Leap(ctx); return; }
                ctx.Log(this, "Couldn't jump", BotLogLevel.Warning);
                Finish(ctx);
                return;

            case Phase.InAir:
                if (!host.NavAirborne) Finish(ctx);
                return;
        }
    }

    private float? Heading => _order.Degrees is { } d ? NavGeometry.Normalize((float)(d * Math.PI / 180)) : null;

    private void Leap(BotContext ctx)
    {
        _tries++;
        _jumpsBefore = ctx.Host.NavJumps;
        ctx.Host.NavJump(new NavLeap((float)Math.Clamp(_order.Milliseconds / 1000, 0, 1), _order.Forward, _order.Strafe, _order.Walk, Heading));
        Enter(ctx, Phase.Leaping);
    }

    private void Enter(BotContext ctx, Phase phase) => (_phase, _phaseAt) = (phase, ctx.Now);

    private void Finish(BotContext ctx)
    {
        bool steering = _phase is Phase.Turning or Phase.Charging or Phase.Leaping;
        _phase = Phase.None;
        if (steering) ctx.Host.Steering.Stop();
    }
}
