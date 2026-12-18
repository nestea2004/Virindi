namespace AcClient.Core.Automation.MagTools.Macros;

/// <summary>The login actions' settings (this character's profile).</summary>
public sealed class LoginActionsSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Lines run as soon as the character enters the world.</summary>
    public List<string> OnLogin { get; set; } = new();
    /// <summary>Lines run once the world has loaded (<see cref="LoginCompleteSeconds"/> after entering).</summary>
    public List<string> OnLoginComplete { get; set; } = new();
    /// <summary>How long after entering the world counts as "login complete".</summary>
    public double LoginCompleteSeconds { get; set; } = 5;
    /// <summary>Seconds between one line and the next.</summary>
    public double SecondsBetween { get; set; } = 1;
    /// <summary>Open the inventory (main pack) once the world has loaded.</summary>
    public bool OpenMainPackOnLogin { get; set; } = true;
}

/// <summary>
/// Chat lines and commands run when a character logs in, after Mag-Tools by Mag-nus: the
/// "on login" lines as the character appears, the "on login complete" ones once the world has
/// had time to load, one line at a time; and the main pack opened.
/// </summary>
public sealed class LoginActionsModule : MagToolsFeature<LoginActionsSettings>, IMagToolsSwitch
{
    public string SwitchGroup => "Macros";
    public string SwitchLabel => "Login actions";
    public string SwitchHelp => "Run chat lines and commands when this character logs in";
    public bool SwitchOn { get => Settings.Enabled; set => Settings.Enabled = value; }

    public override string Name => "MagLoginActions";
    public override bool Enabled => Settings.Enabled;

    private readonly LoginWatch _login = new();
    private readonly CommandQueue _queue = new();
    private DateTime? _completeAt;

    /// <summary>Asks the window that shows the main pack to open (set by the UI).</summary>
    public event Action? OpenMainPackRequested;

    /// <summary>Lines still waiting to run.</summary>
    public int Pending => _queue.Count;

    public override void Background(BotContext ctx)
    {
        bool entered = _login.Update(ctx);
        // The engine runs every module's Background, enabled or not; switching this on later
        // must not count as a login.
        if (!Settings.Enabled) { _queue.Clear(); _completeAt = null; return; }
        if (entered)
        {
            _queue.Clear();
            _queue.Add(Settings.OnLogin, ctx.Now);
            _completeAt = ctx.Now + TimeSpan.FromSeconds(Math.Max(0, Settings.LoginCompleteSeconds));
        }
        if (_completeAt is { } at && ctx.Now >= at && ctx.Host.PlayerGuid is not null)
        {
            _completeAt = null;
            _queue.Add(Settings.OnLoginComplete, ctx.Now);
            if (Settings.OpenMainPackOnLogin) OpenMainPackRequested?.Invoke();
        }
        if (ctx.Host.PlayerGuid is null) { _queue.Clear(); return; }
        if (_queue.Pump(ctx, TimeSpan.FromSeconds(Math.Max(0, Settings.SecondsBetween))) is { } line)
            ctx.Log(this, "Login: " + line, BotLogLevel.Action);
    }
}
