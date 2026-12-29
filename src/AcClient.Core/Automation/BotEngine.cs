namespace AcClient.Core.Automation;

/// <summary>
/// The macro (LifeTank's clsMacro): runs the modules, one in control at a time by priority,
/// with start, stop and pause. Tick it from the game loop; it is not thread-safe, so tick and
/// handle host events on one thread.
/// </summary>
public sealed class BotEngine
{
    private readonly List<BotModule> _modules;
    private readonly List<BotLogLine> _log = new();
    private BotModule? _current;
    private DateTime _nextDecision;

    public BotEngine(IBotHost host, IEnumerable<BotModule>? modules = null, BotProfile? profile = null)
    {
        Host = host;
        Context = new BotContext(this, host);
        _modules = (modules ?? DiscoverModules()).OrderByDescending(m => m.Priority).ToList();
        Load(profile ?? new BotProfile());
        foreach (var m in _modules) m.Attach(Context);
    }

    public IBotHost Host { get; }
    public BotContext Context { get; }
    public MacroSettings Macro { get; private set; } = new();
    public IReadOnlyList<BotModule> Modules => _modules;

    public bool Running { get; private set; }
    public bool Paused { get; private set; }
    public MacroState State => Running && !Paused && _current is not null ? _current.State : MacroState.Idle;
    public BotModule? Current => _current;
    public DateTime Now { get; private set; } = DateTime.UtcNow;
    internal DateTime BusyUntil { get; set; }

    /// <summary>The last lines logged (newest last), at most 500.</summary>
    public IReadOnlyList<BotLogLine> LogLines => _log;
    public event Action<BotLogLine>? Logged;
    public event Action? StateChanged;
    /// <summary>A profile was loaded (another character, or a named profile): settings objects were replaced.</summary>
    public event Action? Loaded;

    public T Module<T>() where T : BotModule => TryModule<T>() ?? throw new InvalidOperationException($"No {typeof(T).Name}");
    public T? TryModule<T>() where T : BotModule => _modules.OfType<T>().FirstOrDefault();

    public void Start()
    {
        if (Running && !Paused) return;
        Running = true;
        Paused = false;
        Log("Macro", "Started (" + Macro.Mode + ", " + Macro.CombatType + ")", BotLogLevel.Action);
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        if (!Running) return;
        Release(interrupted: true);
        Host.Steering.Stop();
        Running = false;
        Paused = false;
        Log("Macro", "Stopped", BotLogLevel.Action);
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        if (!Running || Paused) return;
        Release(interrupted: true);
        Host.Steering.Stop();
        Paused = true;
        Log("Macro", "Paused", BotLogLevel.Action);
        StateChanged?.Invoke();
    }

    public void Resume()
    {
        if (!Running || !Paused) return;
        Paused = false;
        Log("Macro", "Resumed", BotLogLevel.Action);
        StateChanged?.Invoke();
    }

    /// <summary>Runs one step at <paramref name="now"/>.</summary>
    public void Tick(DateTime now)
    {
        Now = now;
        bool active = Running && !Paused && Host.PlayerGuid is not null;
        foreach (var m in _modules)
            if (active || m.RunsWhenStopped) Guard(m, () => m.Background(Context));
        if (!active || now < _nextDecision) return;
        _nextDecision = now + TimeSpan.FromSeconds(Math.Clamp(Macro.TickSeconds, 0.02, 2));

        // A meta can change a module's priority in Background, including mid-route.
        // Keep the normal decision path allocation-free and preserve order for ties.
        for (int i = 1; i < _modules.Count; i++)
        {
            if (_modules[i - 1].Priority >= _modules[i].Priority) continue;
            var item = _modules[i];
            int j = i;
            while (j > 0 && _modules[j - 1].Priority < item.Priority)
            {
                _modules[j] = _modules[j - 1];
                j--;
            }
            _modules[j] = item;
        }

        // Does someone more important want control?
        var wanted = _modules.FirstOrDefault(m => m != _current && m.Enabled && Safe(() => m.WantsControl(Context)));
        if (wanted is not null && (_current is null || (wanted.Priority > _current.Priority && _current.CanBeInterrupted)))
        {
            Release(interrupted: _current is not null);
            _current = wanted;
            Log(wanted.Name, "→ " + wanted.State);
            Guard(wanted, () => wanted.Begin(Context));
            StateChanged?.Invoke();
        }
        if (_current is null) return;

        var module = _current;
        var status = BotStatus.Failed;
        Guard(module, () => status = module.Tick(Context));
        if (status != BotStatus.Running && _current == module)
        {
            if (status == BotStatus.Failed) Log(module.Name, "failed", BotLogLevel.Warning);
            Release(interrupted: false);
            StateChanged?.Invoke();
        }
    }

    private void Release(bool interrupted)
    {
        if (_current is not { } m) return;
        _current = null;
        Guard(m, () => m.End(Context, interrupted));
    }

    public void Log(string module, string text, BotLogLevel level = BotLogLevel.Info)
    {
        var line = new BotLogLine(Now, module, text, level);
        _log.Add(line);
        if (_log.Count > 500) _log.RemoveRange(0, _log.Count - 500);
        Logged?.Invoke(line);
    }

    // ------------------------------------------------------------------ settings

    public void Load(BotProfile profile)
    {
        Macro = profile.Get<MacroSettings>("Macro") ?? new MacroSettings();
        foreach (var m in _modules) m.LoadSettings(profile);
        Loaded?.Invoke();
    }

    public BotProfile Save()
    {
        var profile = new BotProfile();
        profile.Set("Macro", Macro);
        foreach (var m in _modules) m.SaveSettings(profile);
        return profile;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Every concrete <see cref="BotModule"/> in this assembly with a parameterless constructor.</summary>
    public static IEnumerable<BotModule> DiscoverModules() =>
        typeof(BotModule).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(BotModule).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (BotModule)Activator.CreateInstance(t)!);

    private void Guard(BotModule m, Action a)
    {
        try { a(); }
        catch (Exception e) { Log(m.Name, "error: " + e.Message, BotLogLevel.Error); }
    }

    private bool Safe(Func<bool> f)
    {
        try { return f(); }
        catch { return false; }
    }
}
