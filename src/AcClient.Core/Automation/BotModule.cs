using System.Text.Json;

namespace AcClient.Core.Automation;

/// <summary>What a module's turn came to.</summary>
public enum BotStatus { Running, Done, Failed }

/// <summary>
/// One part of the macro (combat, healing, buffing, looting, navigation, ...). The engine finds
/// every concrete subclass in this assembly by reflection, so adding a module is adding a file.
/// <para>
/// The engine gives control to the enabled module of highest <see cref="Priority"/> that
/// <see cref="WantsControl"/>; it keeps ticking that module until it is Done or Failed, or a
/// higher-priority module wants control and the current one <see cref="CanBeInterrupted"/>.
/// </para>
/// </summary>
public abstract class BotModule
{
    /// <summary>Stable key: used for its settings in the profile and in the log.</summary>
    public virtual string Name => GetType().Name.Replace("Module", "");

    /// <summary>The macro state this module stands for while in control.</summary>
    public abstract MacroState State { get; }

    /// <summary>Higher runs first. Healing 100, restam 90, fellow heal 85, rebuff 70, buddy rebuff 65, loot 50, salvage 45, fellowship 35, combat 40, fletching 30, nav 10.</summary>
    public abstract int Priority { get; }

    /// <summary>Whether the player has this part of the macro turned on.</summary>
    public virtual bool Enabled => true;

    /// <summary>Whether a higher-priority module may take over mid-turn (a heal can; a half-done salvage may not).</summary>
    public virtual bool CanBeInterrupted => true;

    /// <summary>Asked each tick while another module (or nothing) is in control.</summary>
    public virtual bool WantsControl(BotContext ctx) => false;

    /// <summary>Called when this module takes control.</summary>
    public virtual void Begin(BotContext ctx) { }

    /// <summary>Called each tick while in control.</summary>
    public virtual BotStatus Tick(BotContext ctx) => BotStatus.Done;

    /// <summary>Called when this module loses control (done, failed, interrupted or the macro stopped).</summary>
    public virtual void End(BotContext ctx, bool interrupted) { }

    /// <summary>Called every tick whatever is in control (trackers, counters, auto-responses).</summary>
    public virtual void Background(BotContext ctx) { }

    /// <summary>Whether <see cref="Background"/> also runs while the macro is stopped (a rare tracker, an XP counter).</summary>
    public virtual bool RunsWhenStopped => false;

    /// <summary>Called once when the engine is created: subscribe to host events here.</summary>
    public virtual void Attach(BotContext ctx) { }

    /// <summary>Reads this module's settings from the profile.</summary>
    public virtual void LoadSettings(BotProfile profile) { }

    /// <summary>Writes this module's settings to the profile.</summary>
    public virtual void SaveSettings(BotProfile profile) { }
}

/// <summary>A module with a settings object stored in the profile under its <see cref="BotModule.Name"/>.</summary>
public abstract class BotModule<TSettings> : BotModule where TSettings : class, new()
{
    public TSettings Settings { get; set; } = new();

    public override void LoadSettings(BotProfile profile) => Settings = profile.Get<TSettings>(Name) ?? new TSettings();
    public override void SaveSettings(BotProfile profile) => profile.Set(Name, Settings);
}

/// <summary>
/// A character's macro settings: one JSON object per module, keyed by module name, plus the
/// macro's own <see cref="MacroSettings"/> under "Macro". Unknown keys are kept as they are.
/// </summary>
public sealed class BotProfile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, IncludeFields = false };
    private readonly Dictionary<string, JsonElement> _sections = new(StringComparer.OrdinalIgnoreCase);

    public T? Get<T>(string key) where T : class
    {
        if (!_sections.TryGetValue(key, out var e)) return null;
        try { return e.Deserialize<T>(Options); }
        catch (JsonException) { return null; }
    }

    public void Set<T>(string key, T value) => _sections[key] = JsonSerializer.SerializeToElement(value, Options);

    public string ToJson() => JsonSerializer.Serialize(_sections, Options);

    public static BotProfile FromJson(string? json)
    {
        var profile = new BotProfile();
        if (string.IsNullOrWhiteSpace(json)) return profile;
        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, Options);
            if (map is not null) foreach (var (k, v) in map) profile._sections[k] = v.Clone();
        }
        catch (JsonException) { }
        return profile;
    }
}

/// <summary>The macro's own settings: how it runs and how the character fights.</summary>
public sealed class MacroSettings
{
    public MacroMode Mode { get; set; } = MacroMode.Normal;
    public CombatType CombatType { get; set; } = CombatType.Melee;
    /// <summary>Seconds between engine decisions; actions are paced by the modules themselves.</summary>
    public double TickSeconds { get; set; } = 0.1;
    /// <summary>Stop the macro if the character dies.</summary>
    public bool StopOnDeath { get; set; } = true;
}
