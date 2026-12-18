namespace AcClient.Core.Automation.MagTools.Combat;

/// <summary>The combat tracker's settings (saved in the character's profile).</summary>
public sealed class CombatTrackerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Keep a lifetime total across sessions (in its own file, so profiles copied between characters don't carry it).</summary>
    public bool KeepLifetime { get; set; } = true;
    /// <summary>The span damage per second is worked out over, in seconds.</summary>
    public int DpsSeconds { get; set; } = 60;
}

/// <summary>Where the lifetime totals live between sessions: one book per character.</summary>
public interface ICombatBookStore
{
    CombatBook? Load(string character);
    void Save(string character, CombatBook book);
}

/// <summary>Lifetime books as JSON files in a folder, one per character.</summary>
public sealed class CombatBookFiles(string folder) : ICombatBookStore
{
    private string PathFor(string character) =>
        Path.Combine(folder, "combat-" + string.Concat(character.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')) + ".json");

    public CombatBook? Load(string character)
    {
        try { return File.Exists(PathFor(character)) ? CombatBook.FromJson(File.ReadAllText(PathFor(character))) : null; }
        catch (Exception) { return null; }
    }

    public void Save(string character, CombatBook book)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(PathFor(character), book.ToJson());
    }
}

/// <summary>
/// Mag-Tools' combat tracker (after Mag-Tools by Mag-nus): every blow the player gives and takes,
/// by opponent, attack kind and element, with evades, resists, crits, killing blows and gear
/// surges; a session book and a lifetime one; and damage per second given and taken.
/// </summary>
public sealed class CombatTrackerModule : MagToolsFeature<CombatTrackerSettings>
{
    public override string Name => "MagCombat";
    public override bool Enabled => Settings.Enabled;

    private readonly CombatReader _reader = new();
    private readonly List<(DateTime At, int Damage, bool Outgoing)> _recent = new();
    private BotContext? _ctx;
    private string _character = "";
    private DateTime _saveAt;
    private bool _dirty;

    public CombatBook Session { get; } = new();
    public CombatBook Lifetime { get; private set; } = new();

    /// <summary>Where lifetime books are kept; the client sets it. Without one the lifetime book lasts for the session.</summary>
    public ICombatBookStore? Store { get; set; }

    /// <summary>Something was added or cleared (raised on the engine's thread).</summary>
    public event Action? Changed;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.CombatNotice += n =>
        {
            if (!Settings.Enabled) return;
            if (_reader.Read(n, ctx.Now) is { } e) Add(e, ctx.Now);
        };
        ctx.Host.Chat += line =>
        {
            if (!Settings.Enabled) return;
            if (_reader.Read(line, ctx.Now) is { } e) Add(e, ctx.Now);
            else if (_reader.ReadSurge(line) is { } s) AddSurge(s.Kind, s.Against);
        };
    }

    public void Add(CombatEvent e, DateTime now)
    {
        LoadLifetime();
        Session.Add(e);
        if (Settings.KeepLifetime) Lifetime.Add(e);
        if (e.Damage > 0 && !e.Failed)
        {
            _recent.Add((now, e.Damage, e.Outgoing));
            Trim(now);
        }
        _dirty = true;
        Changed?.Invoke();
    }

    public void AddSurge(SurgeKind kind, string against)
    {
        LoadLifetime();
        Session.AddSurge(against, kind);
        if (Settings.KeepLifetime) Lifetime.AddSurge(against, kind);
        _dirty = true;
        Changed?.Invoke();
    }

    /// <summary>Damage per second given (outgoing) or taken over the last <see cref="CombatTrackerSettings.DpsSeconds"/>.</summary>
    public double DamagePerSecond(bool outgoing, DateTime now)
    {
        Trim(now);
        double span = Math.Max(1, Settings.DpsSeconds);
        return _recent.Where(r => r.Outgoing == outgoing).Sum(r => r.Damage) / span;
    }

    /// <summary>Clears the session book, or the lifetime one too.</summary>
    public void Reset(bool lifetime)
    {
        Session.Clear();
        _recent.Clear();
        if (lifetime)
        {
            Lifetime.Clear();
            _dirty = true;
            SaveLifetime();
        }
        Changed?.Invoke();
    }

    public override void Background(BotContext ctx)
    {
        _ctx = ctx;
        // Another character logged in: start its own books.
        string name = ctx.Host.Sheet.Name;
        if (name.Length > 0 && !name.Equals(_character, StringComparison.Ordinal))
        {
            SaveLifetime();
            _character = name;
            Session.Clear();
            _recent.Clear();
            Lifetime = Store?.Load(name) ?? new CombatBook();
            Changed?.Invoke();
        }
        if (_dirty && ctx.Now >= _saveAt)
        {
            _saveAt = ctx.Now + TimeSpan.FromSeconds(30);
            SaveLifetime();
        }
    }

    private void LoadLifetime()
    {
        if (_character.Length == 0 && _ctx?.Host.Sheet.Name is { Length: > 0 } name)
        {
            _character = name;
            Lifetime = Store?.Load(name) ?? Lifetime;
        }
    }

    /// <summary>Writes the lifetime book if it changed (also on log-out, when the client calls it).</summary>
    public void SaveLifetime()
    {
        if (!_dirty || _character.Length == 0 || Store is null) return;
        _dirty = false;
        try { Store.Save(_character, Lifetime); }
        catch (Exception e) { _ctx?.Log(this, "Couldn't save the lifetime combat totals: " + e.Message, BotLogLevel.Warning); }
    }

    private void Trim(DateTime now)
    {
        var cutoff = now - TimeSpan.FromSeconds(Math.Max(1, Settings.DpsSeconds));
        _recent.RemoveAll(r => r.At < cutoff);
    }
}
