using System.Runtime.CompilerServices;

namespace AcClient.Core.Automation.MagTools;

/// <summary>
/// The Mag-Tools options and extra commands the features share, one registry per engine
/// (<see cref="For(BotContext)"/>). A feature registers its settings here in its Attach, by a
/// dotted name ("ManaTracker.Enabled"), so "/mt opt get|set|list|remember|restore" reach them; and
/// a command of its own ("autopack") with <see cref="AddCommand"/>, which "/mt &lt;name&gt;" runs.
/// </summary>
public sealed class MagToolsOptions
{
    private static readonly ConditionalWeakTable<BotEngine, MagToolsOptions> All = new();

    public static MagToolsOptions For(BotContext ctx) => For(ctx.Engine);
    public static MagToolsOptions For(BotEngine engine) => All.GetValue(engine, _ => new MagToolsOptions());

    /// <summary>One option: its name, a type word for "/mt opt list" (bool, int, double, string), and how to read and change it.</summary>
    public sealed record Option(string Name, string Type, Func<string> Get, Func<string, bool> Set);

    /// <summary>A command "/mt &lt;name&gt; args...": answers through the reply action.</summary>
    public delegate void Command(BotContext ctx, IReadOnlyList<string> args, Action<string> reply);

    private readonly Dictionary<string, Option> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Command Run, string Help)> _commands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _remembered = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<Option> Options => _options.Values.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase);
    public IEnumerable<(string Name, string Help)> Commands => _commands.Select(c => (c.Key, c.Value.Help)).OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds (or replaces) an option.</summary>
    public void Add(Option option) => _options[option.Name] = option;

    public void AddBool(string name, Func<bool> get, Action<bool> set) =>
        Add(new Option(name, "bool", () => get() ? "True" : "False", v => ParseBool(v) is { } b && Do(() => set(b))));

    public void AddInt(string name, Func<int> get, Action<int> set) =>
        Add(new Option(name, "int", () => get().ToString(System.Globalization.CultureInfo.InvariantCulture),
            v => int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int i) && Do(() => set(i))));

    public void AddDouble(string name, Func<double> get, Action<double> set) =>
        Add(new Option(name, "double", () => get().ToString(System.Globalization.CultureInfo.InvariantCulture),
            v => double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) && Do(() => set(d))));

    public void AddString(string name, Func<string> get, Action<string> set) => Add(new Option(name, "string", get, v => Do(() => set(v))));

    /// <summary>Adds a command "/mt <paramref name="name"/>" (one word); <paramref name="help"/> is its line in "/mt help".</summary>
    public void AddCommand(string name, string help, Command run) => _commands[name] = (run, help);

    public Option? Find(string name) =>
        _options.TryGetValue(name.Trim(), out var o) ? o
        // As Mag-Tools allows, the last part alone ("Enabled") when it names exactly one option.
        : _options.Values.Where(x => x.Name.EndsWith("." + name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList() is [var only] ? only : null;

    public bool TryCommand(BotContext ctx, string name, IReadOnlyList<string> args, Action<string> reply)
    {
        if (!_commands.TryGetValue(name, out var c)) return false;
        c.Run(ctx, args, reply);
        return true;
    }

    /// <summary>"/mt opt remember": keeps the option's value to put back with <see cref="Restore"/>.</summary>
    public string? Remember(string name)
    {
        if (Find(name) is not { } o) return null;
        return _remembered[o.Name] = o.Get();
    }

    /// <summary>"/mt opt restore": the remembered value, put back (null when nothing was remembered).</summary>
    public string? Restore(string name)
    {
        if (Find(name) is not { } o || !_remembered.TryGetValue(o.Name, out var value)) return null;
        return o.Set(value) ? value : null;
    }

    public static bool? ParseBool(string text) => text.Trim().ToLowerInvariant() switch
    {
        "true" or "1" or "on" or "yes" => true,
        "false" or "0" or "off" or "no" => false,
        _ => null,
    };

    private static bool Do(Action a)
    {
        a();
        return true;
    }
}
