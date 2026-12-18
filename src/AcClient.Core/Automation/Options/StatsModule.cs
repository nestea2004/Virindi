using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Options;

/// <summary>
/// The macro's counters (LifeTank's XpTracker and the stats in clsMacro): time running, kills,
/// deaths, experience earned, experience per hour (overall and over the last five minutes) and
/// time until the next level. Runs in the background, also while the macro is stopped.
/// </summary>
public sealed class StatsModule : BotModule
{
    /// <summary>LifeTank's TypeFiveMinCounter: a ring of 5-minute experience samples.</summary>
    public static readonly TimeSpan SamplePeriod = TimeSpan.FromMinutes(5);

    private BotContext? _ctx;
    private DateTime _lastTick;
    private bool _haveTick;
    private long? _xpAtStart;
    private long _xpEarnedBefore;
    private DateTime _sampleStart;
    private long? _sampleStartXp;

    public override string Name => "Stats";
    public override MacroState State => MacroState.Idle;
    public override int Priority => 0;
    public override bool RunsWhenStopped => true;

    /// <summary>Time the macro has run (not paused) since the last reset (LifeTank's ElapsedTime/TimeSpent).</summary>
    public TimeSpan TimeRunning { get; private set; }
    public int Kills { get; private set; }
    public int Deaths { get; private set; }
    /// <summary>Experience earned since the last reset (counted while the macro runs or not).</summary>
    public long XpEarned { get; private set; }
    public long TotalXp { get; private set; }
    public int Level { get; private set; }
    /// <summary>Experience per hour over the time the macro ran.</summary>
    public double XpPerHour => TimeRunning.TotalSeconds < 1 ? 0 : XpEarned / TimeRunning.TotalHours;
    /// <summary>Experience per hour over the last completed 5-minute sample (m_dFiveMinXpHour).</summary>
    public double FiveMinXpPerHour { get; private set; }
    public long? XpToNextLevel { get; private set; }
    public DateTime? MacroStarted { get; private set; }

    /// <summary>Seconds until the next level at the current rate (GetSecondsUntilLevel); null when unknown.</summary>
    public TimeSpan? TimeUntilLevel =>
        XpPerHour > 0 && XpToNextLevel is { } need ? TimeSpan.FromHours(Math.Min(need / XpPerHour, 24 * 365)) : null;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.CombatNotice += OnCombat;
        ctx.Engine.StateChanged += () =>
        {
            if (ctx.Engine.Running && MacroStarted is null) MacroStarted = ctx.Now;
            if (!ctx.Engine.Running) MacroStarted = null;
        };
    }

    private void OnCombat(CombatNotice n)
    {
        if (n.Kind == CombatNoticeKind.YouKilled) Kills++;
        else if (n.Kind == CombatNoticeKind.YouDied) Deaths++;
    }

    public override void Background(BotContext ctx)
    {
        var now = ctx.Now;
        if (_haveTick && ctx.Engine.Running && !ctx.Engine.Paused)
        {
            var step = now - _lastTick;
            if (step > TimeSpan.Zero && step < TimeSpan.FromMinutes(1)) TimeRunning += step;
        }
        _lastTick = now;
        _haveTick = true;

        if (ctx.Host.PlayerGuid is null) return;
        long xp = ctx.Host.SocialTotalXp;
        if (xp <= 0) return; // not known yet
        // A different character (or the first reading): start counting from here.
        if (_xpAtStart is null || xp < TotalXp) { _xpAtStart = xp; _xpEarnedBefore = XpEarned; _sampleStartXp = null; }
        TotalXp = xp;
        XpEarned = _xpEarnedBefore + (xp - _xpAtStart.Value);
        Level = ctx.Host.SocialLevel;
        XpToNextLevel = ctx.Host.SocialXpToNextLevel;

        if (_sampleStartXp is null) { _sampleStartXp = xp; _sampleStart = now; }
        else if (now - _sampleStart >= SamplePeriod)
        {
            FiveMinXpPerHour = (xp - _sampleStartXp.Value) * (TimeSpan.FromHours(1) / (now - _sampleStart));
            _sampleStartXp = xp;
            _sampleStart = now;
        }
    }

    /// <summary>Starts every counter again (LifeTank's ResetXpStats).</summary>
    public void Reset()
    {
        TimeRunning = TimeSpan.Zero;
        Kills = Deaths = 0;
        XpEarned = _xpEarnedBefore = 0;
        _xpAtStart = TotalXp > 0 ? TotalXp : null;
        FiveMinXpPerHour = 0;
        _sampleStartXp = null;
        if (_ctx is not null) _ctx.Log(this, "Stats reset");
    }

    /// <summary>Lines for "/lt stats" and the Options page.</summary>
    public IEnumerable<string> Summary()
    {
        yield return $"Time running: {MacroFormat.Time(TimeRunning)}  Kills: {Kills}  Deaths: {Deaths}";
        yield return $"Xp earned: {MacroFormat.Xp(XpEarned)}  Xp/hour: {MacroFormat.Xp(XpPerHour)}  (last 5 min: {MacroFormat.Xp(FiveMinXpPerHour)}/h)";
        yield return $"Level {Level}" + (TimeUntilLevel is { } t ? $", next level in {MacroFormat.Time(t)}" : "");
    }
}
