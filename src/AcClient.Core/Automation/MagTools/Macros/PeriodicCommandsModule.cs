namespace AcClient.Core.Automation.MagTools.Macros;

/// <summary>A line run on a clock: every <see cref="IntervalMinutes"/>, counted from midnight plus <see cref="OffsetMinutes"/>.</summary>
public sealed class PeriodicCommand
{
    public string Command { get; set; } = "";
    public int IntervalMinutes { get; set; } = 60;
    public int OffsetMinutes { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Due at <paramref name="minutesAfterMidnight"/> when that, plus the offset, is a whole number
    /// of intervals (a 60-minute interval with offset 0 runs on every hour; offset 30 on every half past).
    /// </summary>
    public bool DueAt(int minutesAfterMidnight) =>
        Enabled && IntervalMinutes > 0 && !string.IsNullOrWhiteSpace(Command)
        && (((minutesAfterMidnight - OffsetMinutes) % IntervalMinutes) + IntervalMinutes) % IntervalMinutes == 0;

    public override string ToString() =>
        $"{Command}  (every {Describe(IntervalMinutes)}{(OffsetMinutes != 0 ? $", +{OffsetMinutes} min" : "")})";

    public static string Describe(int minutes) => minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes} min";
}

public sealed class PeriodicCommandsSettings
{
    public bool Enabled { get; set; } = true;
    public List<PeriodicCommand> Commands { get; set; } = new();
    public double SecondsBetween { get; set; } = 1;
}

/// <summary>
/// Chat lines run on a clock while logged in, after Mag-Tools by Mag-nus: once a minute it
/// checks each line's interval against the local time of day, and runs the ones that are due.
/// </summary>
public sealed class PeriodicCommandsModule : MagToolsFeature<PeriodicCommandsSettings>, IMagToolsSwitch
{
    public string SwitchGroup => "Macros";
    public string SwitchLabel => "Periodic commands";
    public string SwitchHelp => "Run chat lines and commands on a clock";
    public bool SwitchOn { get => Settings.Enabled; set => Settings.Enabled = value; }

    public override string Name => "MagPeriodicCommands";
    public override bool Enabled => Settings.Enabled;

    /// <summary>Turns the engine's clock (UTC) into the player's local time; tests replace it.</summary>
    public Func<DateTime, DateTime> LocalTime { get; set; } = t => t.Kind == DateTimeKind.Local ? t : DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime();

    private readonly CommandQueue _queue = new();
    private DateTime _lastMinute = DateTime.MinValue;

    public override void Background(BotContext ctx)
    {
        if (!Settings.Enabled) return; // the engine runs every module's Background, enabled or not
        if (ctx.Host.PlayerGuid is null) { _queue.Clear(); return; }
        var local = LocalTime(ctx.Now);
        var minute = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);
        if (minute != _lastMinute)
        {
            _lastMinute = minute;
            int sinceMidnight = local.Hour * 60 + local.Minute;
            _queue.Add(Settings.Commands.Where(c => c.DueAt(sinceMidnight)).Select(c => c.Command), ctx.Now);
        }
        if (_queue.Pump(ctx, TimeSpan.FromSeconds(Math.Max(0, Settings.SecondsBetween))) is { } line)
            ctx.Log(this, "Periodic: " + line, BotLogLevel.Action);
    }
}
