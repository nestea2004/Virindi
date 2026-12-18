using System.Globalization;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Nav;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>
/// VirindiTank's options ("/vt opt set EnableNav true", Set/Get VT Option) mapped onto LifeTank's
/// settings where LifeTank has the same switch. Names are matched ignoring case, as VTank does.
/// Options LifeTank doesn't have are remembered (so Get returns what was Set) and logged once.
/// </summary>
public static class MetaOptions
{
    private sealed record Option(Func<BotContext, bool?> Get, Action<BotContext, bool> Set);

    private static readonly Dictionary<string, Option> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EnableNav"] = new(c => c.TryModule<NavModule>()?.Settings.EnableNav, (c, v) => c.TryModule<NavModule>()?.SetEnableNav(v)),
        ["EnableCombat"] = new(c => c.TryModule<CombatModule>()?.Settings.Enabled, (c, v) => { if (c.TryModule<CombatModule>() is { } m) m.Settings.Enabled = v; }),
        ["EnableBuffing"] = new(c => c.TryModule<RebuffModule>()?.Settings.EnableBuffing, (c, v) => { if (c.TryModule<RebuffModule>() is { } m) m.Settings.EnableBuffing = v; }),
        ["EnableLooting"] = new(c => c.TryModule<LootModule>()?.Settings.EnableLooting, (c, v) => { if (c.TryModule<LootModule>() is { } m) m.Settings.EnableLooting = v; }),
        ["EnableMeta"] = new(c => c.TryModule<MetaModule>()?.Settings.Enabled, (c, v) => { if (c.TryModule<MetaModule>() is { } m) m.Settings.Enabled = v; }),
    };

    /// <summary>The VTank option names LifeTank carries out.</summary>
    public static IEnumerable<string> Supported => Known.Keys;

    public static bool IsSupported(string name) => Known.ContainsKey(name);

    /// <summary>The option's value as VTank writes it ("True"/"False"), or null when LifeTank doesn't have it.</summary>
    public static string? Get(BotContext ctx, string name) =>
        Known.TryGetValue(name, out var o) && o.Get(ctx) is { } v ? (v ? "True" : "False") : null;

    /// <summary>Sets a known option; false when LifeTank doesn't have it (or the value isn't a yes/no).</summary>
    public static bool Set(BotContext ctx, string name, string value)
    {
        if (!Known.TryGetValue(name, out var o) || ParseBool(value) is not { } v) return false;
        o.Set(ctx, v);
        return true;
    }

    /// <summary>VTank's yes/no text: true/false in any case, or a number (non-zero is true).</summary>
    public static bool? ParseBool(string text)
    {
        text = text.Trim();
        if (bool.TryParse(text, out bool b)) return b;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d != 0;
        return text.ToLowerInvariant() switch { "on" or "yes" => true, "off" or "no" => false, _ => null };
    }
}
