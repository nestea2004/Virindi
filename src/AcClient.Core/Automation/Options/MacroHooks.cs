using System.Globalization;

namespace AcClient.Core.Automation.Options;

/// <summary>
/// A module that answers its own "/lt" sub-commands (e.g. a buff module's "/lt rebuff", a salvage
/// module's "/lt salvage"). The built-in commands are tried first; then every module that
/// implements this, by priority, until one handles it.
/// </summary>
public interface IMacroCommandHandler
{
    /// <summary>Handles "/lt <paramref name="verb"/> <paramref name="args"/>" if it is this module's; <paramref name="reply"/> prints a line.</summary>
    bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply);

    /// <summary>Lines for "/lt help" ("rebuff : casts every buff now").</summary>
    IEnumerable<string> CommandHelp { get; }
}

/// <summary>A module that knows when the next rebuff is due (shown on the macro HUD).</summary>
public interface IRebuffTimer
{
    /// <summary>Time until the next rebuff; null when unknown or rebuffing is off.</summary>
    TimeSpan? NextRebuffIn { get; }

    /// <summary>Rebuffs as soon as possible ("/lt rebuff", LifeTank's CTRL+F3).</summary>
    void ForceRebuff();
}

/// <summary>What a fellow asked for by tell.</summary>
public enum FellowRequestKind { Heal, Stamina, Mana, Buffs }

/// <summary>A fellow's request ("heal", "buffs", ...), sent by tell.</summary>
public sealed record FellowRequest(FellowRequestKind Kind, string Name, uint Guid, DateTime Time);

/// <summary>
/// A module (healing, buffing) that can serve a fellow's request. The fellowship command module
/// offers each request to these; if none accepts, the fellow is told it can't be done now.
/// </summary>
public interface IFellowRequestHandler
{
    /// <summary>Takes the request (queues it to do when it gets control); false if it can't.</summary>
    bool Accept(BotContext ctx, FellowRequest request);
}

/// <summary>LifeTank's display formats (FormatXp, myFormatTime TF_LETTERS).</summary>
public static class MacroFormat
{
    /// <summary>"1,234,567 xp".</summary>
    public static string Xp(double value, bool tag = true) =>
        Math.Round(value).ToString("N0", CultureInfo.InvariantCulture) + (tag ? " xp" : "");

    /// <summary>"2h 05m 09s", "4m 02s", "12s".</summary>
    public static string Time(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        long h = (long)t.TotalHours;
        if (h >= 24) return $"{h / 24}d {h % 24:00}h {t.Minutes:00}m";
        if (h > 0) return $"{h}h {t.Minutes:00}m {t.Seconds:00}s";
        if (t.Minutes > 0) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }
}
