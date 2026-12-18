using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>
/// Runs VirindiTank meta expressions with UtilityBelt's function library: the Expression condition,
/// the Expression and Chat Expression actions, and /ub mexec.
/// <para>
/// <see cref="Evaluate"/> never throws: a mistake in an expression (bad syntax, an unknown function,
/// adding a list to a number) is logged once per expression and text, kept in <see cref="LastError"/>,
/// and the expression gives 0, so a broken meta rule just doesn't fire instead of stopping the macro.
/// Functions the client can't do yet give 0 and are logged once each.
/// </para>
/// </summary>
public sealed class MetaExpressionEngine
{
    private const int MaxCachedParses = 4096, MaxDepth = 64;
    private static readonly ConcurrentDictionary<string, MetaNode> Parsed = new();
    private readonly ConcurrentDictionary<string, Regex> _regexes = new();
    private readonly HashSet<string> _loggedOnce = new();
    private readonly List<(DateTime At, string Expression)> _delayed = new();
    private readonly Dictionary<string, (string Text, int Color)> _statusHud = new(StringComparer.OrdinalIgnoreCase);

    public MetaExpressionEngine(IMetaWorld? world = null, MetaVariables? variables = null, IMetaControl? control = null, Action<string>? log = null)
    {
        World = world;
        Variables = variables ?? new MetaVariables();
        Control = control;
        Log = log;
    }

    /// <summary>The game, or null (then game functions are errors and the rest still work).</summary>
    public IMetaWorld? World { get; set; }
    public MetaVariables Variables { get; }
    /// <summary>The meta runner, for vtgetmetastate and the settings functions.</summary>
    public IMetaControl? Control { get; set; }
    /// <summary>Where errors and "not supported" notes go.</summary>
    public Action<string>? Log { get; set; }
    /// <summary>The clock for delayexec and the date functions. Replaceable for tests.</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;
    public Random Random { get; set; } = new();

    /// <summary>The last error from <see cref="Evaluate"/>, or null after a run that worked.</summary>
    public string? LastError { get; private set; }

    /// <summary>The lines expressions put on the status HUD (statushud[key, value]), by key.</summary>
    public IReadOnlyDictionary<string, (string Text, int Color)> StatusHud
    {
        get { lock (_statusHud) return new Dictionary<string, (string, int)>(_statusHud, StringComparer.OrdinalIgnoreCase); }
    }

    /// <summary>The ust salvage list (ustadd[]).</summary>
    internal List<uint> UstList { get; } = new();

    /// <summary>Runs an expression. Never throws: errors give 0 (see the class remarks).</summary>
    public object Evaluate(string expression)
    {
        if (TryEvaluate(expression, out var result, out var error)) return result;
        Report($"Meta expression error: {error} — in: {expression}");
        return MetaValue.Zero;
    }

    /// <summary>VTank's truth of a value (see <see cref="MetaValue.IsTrue"/>).</summary>
    public bool IsTrue(object value) => MetaValue.IsTrue(value);

    /// <summary>Runs an expression as a condition.</summary>
    public bool EvaluateCondition(string expression) => IsTrue(Evaluate(expression));

    public bool TryEvaluate(string expression, out object result, out string? error)
    {
        try
        {
            result = Run(Parse(expression));
            LastError = error = null;
            return true;
        }
        catch (MetaExpressionException e)
        {
            result = MetaValue.Zero;
            LastError = error = e.Message;
            return false;
        }
    }

    /// <summary>Runs a parsed expression. Throws <see cref="MetaExpressionException"/> on errors.</summary>
    public object Run(MetaNode node) => node.Eval(new MetaRun(this));

    /// <summary>Reads an expression (cached). Throws <see cref="MetaExpressionException"/> when it doesn't read.</summary>
    public static MetaNode Parse(string expression)
    {
        expression ??= "";
        if (Parsed.TryGetValue(expression, out var node)) return node;
        node = MetaParser.Parse(expression);
        if (Parsed.Count >= MaxCachedParses) Parsed.Clear();
        Parsed[expression] = node;
        return node;
    }

    public static bool TryParse(string expression, out MetaNode? node, out string? error)
    {
        try { node = Parse(expression); error = null; return true; }
        catch (MetaExpressionException e) { node = null; error = e.Message; return false; }
    }

    /// <summary>Whether a function name is in the library (supported or not), ignoring case.</summary>
    public static bool IsKnownFunction(string name) => MetaFunctions.Table.ContainsKey(name);

    /// <summary>Whether a function is known and does something here (not just "0, not supported").</summary>
    public static bool IsSupportedFunction(string name) => MetaFunctions.Table.TryGetValue(name, out var f) && f.Supported;

    public static IEnumerable<string> FunctionNames(bool supported) =>
        MetaFunctions.Table.Values.Where(f => f.Supported == supported).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal);

    /// <summary>Runs the delayexec[] expressions that are due. Call it every tick.</summary>
    public void Tick()
    {
        List<string> due;
        lock (_delayed)
        {
            if (_delayed.Count == 0) return;
            var now = Clock();
            due = _delayed.Where(d => d.At <= now).Select(d => d.Expression).ToList();
            _delayed.RemoveAll(d => d.At <= now);
        }
        foreach (var e in due) Evaluate(e);
    }

    /// <summary>How many delayexec[] expressions wait.</summary>
    public int DelayedCount { get { lock (_delayed) return _delayed.Count; } }

    internal void Delay(double milliseconds, string expression)
    {
        lock (_delayed) _delayed.Add((Clock().AddMilliseconds(Math.Max(0, milliseconds)), expression));
    }

    internal void SetStatusHud(string key, string text, int color)
    {
        lock (_statusHud)
        {
            if (text.Length == 0) _statusHud.Remove(key);
            else _statusHud[key] = (text, color);
        }
    }

    internal void Report(string message)
    {
        lock (_loggedOnce)
        {
            if (_loggedOnce.Count > 10_000) _loggedOnce.Clear();
            if (!_loggedOnce.Add(message)) return;
        }
        Log?.Invoke(message);
    }

    internal void Unsupported(string name) => Report($"Meta expressions: {name}[] is not supported in this client yet; it gives 0.");

    internal Regex Regex(string pattern)
    {
        if (_regexes.TryGetValue(pattern, out var rx)) return rx;
        try { rx = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250)); }
        catch (ArgumentException e) { throw new MetaExpressionException($"Bad regular expression \"{pattern}\": {e.Message}"); }
        if (_regexes.Count > 1024) _regexes.Clear();
        return _regexes[pattern] = rx;
    }

    internal bool IsMatch(string pattern, string text)
    {
        try { return Regex(pattern).IsMatch(text); }
        catch (RegexMatchTimeoutException) { throw new MetaExpressionException($"The regular expression \"{pattern}\" took too long"); }
    }

    /// <summary>A value as text, with world objects by name.</summary>
    internal string Text(object? value) => MetaValue.ToText(value, id => World?.Find(id)?.Name);

    /// <summary>Runs an expression given as text (exec, ifthen, lambdas) inside the current run.</summary>
    internal object Nested(MetaRun run, string expression, Dictionary<string, object>? locals = null)
    {
        if (++run.Depth > MaxDepth)
        {
            run.Depth--;
            throw new MetaExpressionException($"Expressions call each other more than {MaxDepth} deep");
        }
        try
        {
            var node = Parse(expression);
            if (locals is null) return node.Eval(run);
            using (run.PushLocals(locals)) return node.Eval(run);
        }
        finally { run.Depth--; }
    }

    internal object Call(MetaRun run, string name, object[] args, int position)
    {
        if (!MetaFunctions.Table.TryGetValue(name, out var f))
            throw new MetaExpressionException($"Unknown function {name}[]", position);
        if (args.Length < f.Min || args.Length > f.Max)
        {
            string wanted = f.Min == f.Max ? $"{f.Min}" : f.Max == int.MaxValue ? $"at least {f.Min}" : $"{f.Min} to {f.Max}";
            throw new MetaExpressionException($"{f.Name}[] takes {wanted} argument{(f.Max == 1 && f.Min == 1 ? "" : "s")}, not {args.Length}", position);
        }
        if (!f.Supported)
        {
            Unsupported(f.Name);
            return MetaValue.Zero;
        }
        try
        {
            return MetaValue.From(f.Body(new MetaCall(this, run, f.Name, args)));
        }
        catch (MetaExpressionException e) when (!e.Message.StartsWith(f.Name + "[]", StringComparison.Ordinal) && e.Position < 0)
        {
            throw new MetaExpressionException($"{f.Name}[]: {e.Message}", position);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or OverflowException or IndexOutOfRangeException or KeyNotFoundException or RegexMatchTimeoutException)
        {
            throw new MetaExpressionException($"{f.Name}[]: {e.Message}", position);
        }
    }
}
