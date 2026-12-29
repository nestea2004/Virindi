using AcClient.Core.Messages;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Options;

/// <summary>The safety checks (LifeTank's chkLogoutOn* options on the Macro tab).</summary>
public sealed class SafetySettings
{
    /// <summary>After stopping, also log out to character select (the game itself stays open).</summary>
    public bool LogOut { get; set; }

    /// <summary>chkLogoutOnDeath: stop after this many deaths.</summary>
    public bool LogoutOnDeath { get; set; }
    public int MaxDeaths { get; set; } = 1;

    /// <summary>chkLogoutOnTapers: stop when a spell component runs low.</summary>
    public bool LogoutOnTapers { get; set; }
    public string ComponentName { get; set; } = "Prismatic Taper";
    public int MinComponents { get; set; } = 50;

    /// <summary>chkLogoutOnScarabs (pyreals here): stop when the character carries fewer pyreals.</summary>
    public bool LogoutOnPyreals { get; set; }
    public int MinPyreals { get; set; } = 100;

    /// <summary>chkLogoutOnArrows: stop when an archer runs out of ammunition.</summary>
    public bool LogoutOnArrows { get; set; }
    public int MinArrows { get; set; } = 50;

    /// <summary>chkLogoutOnKits: stop when out of healing kits.</summary>
    public bool LogoutOnKits { get; set; }
    public string KitName { get; set; } = "Healing Kit";

    /// <summary>Stop after the macro has run this long.</summary>
    public bool LogoutOnTime { get; set; }
    public double MaxHours { get; set; } = 4;

    /// <summary>chkLogoutCastSpell / chLogoutSpell: cast this spell (e.g. a recall) before logging out.</summary>
    public bool LogoutCastSpell { get; set; }
    public uint LogoutSpellId { get; set; } = 1635; // Lifestone Recall
}

/// <summary>
/// LifeTank's MustLogOut and castLogoutSpell: every few seconds checks the stop conditions; when
/// one is met, optionally casts a recall, stops the macro and optionally logs out to character
/// select. It never closes the game. Also honours "stop when I die" (<see cref="MacroSettings.StopOnDeath"/>).
/// </summary>
public sealed class SafetyModule : BotModule<SafetySettings>
{
    /// <summary>LOGOUT_CHECK_INTERVAL.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CastTime = TimeSpan.FromSeconds(12);

    private BotContext? _ctx;
    private DateTime _nextCheck;
    private int _deaths;
    private string? _pendingReason;
    private DateTime _castAt;
    private bool _cast;
    private bool _wasRunning;

    public override string Name => "Safety";
    public override MacroState State => MacroState.Idle;
    public override int Priority => 200;
    public override bool CanBeInterrupted => false;

    /// <summary>Deaths since the macro was started.</summary>
    public int Deaths => _deaths;

    /// <summary>Why the macro was last stopped by a safety check (null if it wasn't).</summary>
    public string? LastReason { get; private set; }

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.CombatNotice += n =>
        {
            if (n.Kind != CombatNoticeKind.YouDied || !ctx.Engine.Running) return;
            _deaths++;
            if (DeathLimit(ctx.Macro) is > 0 and var limit && _deaths >= limit) Trigger(ctx, Died, allowSpell: false);
        };
        ctx.Engine.StateChanged += () =>
        {
            if (ctx.Engine.Running && !_wasRunning) _deaths = 0; // a fresh run
            if (!ctx.Engine.Running) { _pendingReason = null; _cast = false; }
            _wasRunning = ctx.Engine.Running;
        };
    }

    private string Died => $"Died {_deaths} time{(_deaths == 1 ? "" : "s")}";

    /// <summary>How many deaths stop the macro (0: none do): the first with <see cref="MacroSettings.StopOnDeath"/>, else <see cref="SafetySettings.MaxDeaths"/>.</summary>
    public int DeathLimit(MacroSettings macro) => macro.StopOnDeath ? 1 : Settings.LogoutOnDeath ? Math.Max(1, Settings.MaxDeaths) : 0;

    /// <summary>Stops the macro after <paramref name="deaths"/> deaths; 0 never does. Sets both of LifeTank's options so that they agree.</summary>
    public void SetDeathLimit(MacroSettings macro, int deaths)
    {
        macro.StopOnDeath = deaths == 1;
        Settings.LogoutOnDeath = deaths > 1;
        if (deaths > 1) Settings.MaxDeaths = deaths;
    }

    /// <summary>The kits the healer uses (Vitals page), else the plain name.</summary>
    private IEnumerable<string> KitNames(BotContext ctx) =>
        ctx.TryModule<Buffs.HealingModule>()?.Settings.HealItems is { Count: > 0 } kits ? kits : [Settings.KitName];

    /// <summary>
    /// Stops the macro because another module ran out of something, in the way chosen here (a last
    /// spell, logging out). Without a safety module it just stops.
    /// </summary>
    public static void StopFor(BotContext ctx, BotModule who, string reason)
    {
        if (ctx.TryModule<SafetyModule>() is { } safety) { safety.Trigger(ctx, reason, allowSpell: true); return; }
        ctx.Log(who, "Stopping: " + reason, BotLogLevel.Warning);
        ctx.Host.Notify("LifeTank stopped: " + reason);
        ctx.Engine.Stop();
    }

    /// <summary>The first stop condition that holds, or null (LifeTank's MustLogOut).</summary>
    public string? MustLogOut(BotContext ctx)
    {
        var s = Settings;
        if (DeathLimit(ctx.Macro) is > 0 and var limit && _deaths >= limit) return Died;
        if (s.LogoutOnTime && ctx.TryModule<StatsModule>() is { } stats && stats.TimeRunning.TotalHours >= s.MaxHours)
            return $"Ran for {MacroFormat.Time(stats.TimeRunning)}";
        if (!(s.LogoutOnTapers || s.LogoutOnPyreals || s.LogoutOnArrows || s.LogoutOnKits)) return null;

        var items = CarriedItems.All(ctx.Host);
        if (items.Count == 0) return null; // inventory not known yet
        if (s.LogoutOnTapers && CarriedItems.Count(items, s.ComponentName) is var comps && comps < s.MinComponents)
            return $"Running out of {s.ComponentName} ({comps})";
        if (s.LogoutOnPyreals && CarriedItems.Pyreals(items) is var pyreals && pyreals < s.MinPyreals)
            return $"Running out of pyreals ({pyreals})";
        if (s.LogoutOnArrows && ctx.Macro.CombatType == CombatType.Archer && CarriedItems.Ammo(items) is var ammo && ammo < s.MinArrows)
            return $"Running out of arrows ({ammo})";
        if (s.LogoutOnKits && KitNames(ctx).All(kit => CarriedItems.Count(items, kit) == 0))
            return "Out of healing items";
        return null;
    }

    public override void Background(BotContext ctx)
    {
        if (_pendingReason is not null || ctx.Now < _nextCheck) return;
        _nextCheck = ctx.Now + CheckInterval;
        if (MustLogOut(ctx) is { } reason) Trigger(ctx, reason, allowSpell: true);
    }

    private void Trigger(BotContext ctx, string reason, bool allowSpell)
    {
        if (_pendingReason is not null && allowSpell) return; // already on its way out
        if (Settings.LogOut && allowSpell && Settings.LogoutCastSpell && Settings.LogoutSpellId != 0)
        {
            // Take control (nothing may interrupt) and cast the recall first.
            _pendingReason = reason;
            ctx.Log(this, reason + ": casting the logout spell", BotLogLevel.Warning);
            return;
        }
        Finish(ctx, reason);
    }

    private void Finish(BotContext ctx, string reason)
    {
        _pendingReason = null;
        LastReason = reason;
        ctx.Log(this, "Stopping: " + reason, BotLogLevel.Warning);
        ctx.Host.Notify("LifeTank stopped: " + reason);
        ctx.Engine.Stop();
        if (Settings.LogOut) ctx.Host.SocialLogOut(reason);
    }

    public override bool WantsControl(BotContext ctx) => _pendingReason is not null;

    public override void Begin(BotContext ctx)
    {
        _cast = false;
        _castAt = ctx.Now + TimeSpan.FromSeconds(1);
        ctx.Host.SetCombatMode(CombatMode.Magic);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_pendingReason is not { } reason) return BotStatus.Done;
        if (!_cast)
        {
            if (ctx.Now < _castAt) return BotStatus.Running;
            ctx.Host.Cast(Settings.LogoutSpellId);
            _cast = true;
            _castAt = ctx.Now + CastTime;
            return BotStatus.Running;
        }
        if (ctx.Now < _castAt) return BotStatus.Running;
        Finish(ctx, reason);
        return BotStatus.Done;
    }

    public override void LoadSettings(BotProfile profile)
    {
        base.LoadSettings(profile);
        _deaths = 0;
    }

    /// <summary>Forgets the deaths counted (a fresh run).</summary>
    public void ResetDeaths() => _deaths = 0;
}
