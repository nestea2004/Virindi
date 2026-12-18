namespace AcClient.Core.Automation;

/// <summary>What a module gets each call: the game, the clock, the log and the other modules.</summary>
public sealed class BotContext
{
    private readonly BotEngine _engine;

    internal BotContext(BotEngine engine, IBotHost host)
    {
        _engine = engine;
        Host = host;
    }

    public IBotHost Host { get; }
    public BotEngine Engine => _engine;
    public MacroSettings Macro => _engine.Macro;

    /// <summary>The engine's clock (game time as the engine was last ticked).</summary>
    public DateTime Now => _engine.Now;

    /// <summary>
    /// The shared action lock: true while an action (a cast, a swing, a use) was sent and its
    /// result is still awaited. Modules check it before acting and set it with <see cref="Wait"/>.
    /// </summary>
    public bool Busy => Now < _engine.BusyUntil;

    /// <summary>Holds actions off for <paramref name="time"/> (or until <see cref="Release"/>).</summary>
    public void Wait(TimeSpan time)
    {
        var until = Now + time;
        if (until > _engine.BusyUntil) _engine.BusyUntil = until;
    }

    /// <summary>The awaited result came: actions may go again.</summary>
    public void Release() => _engine.BusyUntil = Now;

    public T Module<T>() where T : BotModule => _engine.Module<T>();
    public T? TryModule<T>() where T : BotModule => _engine.TryModule<T>();

    public void Log(BotModule from, string text, BotLogLevel level = BotLogLevel.Info) => _engine.Log(from.Name, text, level);
}
