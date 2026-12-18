using System.Globalization;
using AcClient.Core.World;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>A library function: its name, how many arguments it takes, and what it does.</summary>
internal sealed record MetaFunction(string Name, int Min, int Max, Func<MetaCall, object> Body, bool Supported = true);

/// <summary>One call of a function: its arguments, read with the helpers, and the engine and game.</summary>
internal sealed class MetaCall(MetaExpressionEngine engine, MetaRun run, string name, object[] args)
{
    public MetaExpressionEngine Engine { get; } = engine;
    public MetaRun Run { get; } = run;
    public string Name { get; } = name;
    public object[] Args { get; } = args;
    public int Count => Args.Length;

    public IMetaWorld World => Engine.World ?? throw new MetaExpressionException("needs the game, and none is connected");

    public object Arg(int i) => Args[i];
    public bool Has(int i) => i < Args.Length;

    public double Num(int i) => MetaValue.ToNumber(Args[i], $"argument {i + 1}");
    public double Num(int i, double otherwise) => Has(i) ? Num(i) : otherwise;
    public int Int(int i) => (int)Math.Truncate(Num(i));
    public int Int(int i, int otherwise) => Has(i) ? Int(i) : otherwise;
    public uint UInt(int i) => unchecked((uint)(long)Math.Truncate(Num(i)));
    public string Str(int i) => Engine.Text(Args[i]);
    public string Str(int i, string otherwise) => Has(i) ? Str(i) : otherwise;
    public bool Bool(int i) => MetaValue.IsTrue(Args[i]);

    public MetaObject Obj(int i) => Args[i] as MetaObject
        ?? throw new MetaExpressionException($"argument {i + 1} must be a world object, not {MetaValue.Describe(Args[i])}");

    /// <summary>The world object an argument names, or null when it is no longer known.</summary>
    public WorldObject? Wo(int i)
    {
        var o = Obj(i);
        return World.Find(o.Id);
    }

    public MetaList List(int i) => Args[i] as MetaList
        ?? throw new MetaExpressionException($"argument {i + 1} must be a list, not {MetaValue.Describe(Args[i])}");

    public MetaDict Dict(int i) => Args[i] as MetaDict
        ?? throw new MetaExpressionException($"argument {i + 1} must be a dictionary, not {MetaValue.Describe(Args[i])}");

    public MetaCoordinates Coords(int i) => Args[i] switch
    {
        MetaCoordinates c => c,
        string s => MetaFunctions.ParseCoordinates(s) ?? throw new MetaExpressionException($"argument {i + 1} is not coordinates: \"{s}\""),
        _ => throw new MetaExpressionException($"argument {i + 1} must be coordinates, not {MetaValue.Describe(Args[i])}"),
    };

    public MetaStopwatch Watch(int i) => Args[i] as MetaStopwatch
        ?? throw new MetaExpressionException($"argument {i + 1} must be a stopwatch, not {MetaValue.Describe(Args[i])}");

    /// <summary>Runs a lambda (text) with $0, $1 and $2 set.</summary>
    public object Lambda(string expression, object index, object item, object? third = null)
    {
        var locals = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["0"] = index, ["1"] = item };
        if (third is not null) locals["2"] = third;
        return Engine.Nested(Run, expression, locals);
    }
}

/// <summary>
/// UtilityBelt's expression functions. Names ignore case. This part: variables, logic, maths, text,
/// lists, dictionaries, stopwatches and dates; the game functions are in MetaFunctions.Game.cs.
/// </summary>
internal static partial class MetaFunctions
{
    public static readonly Dictionary<string, MetaFunction> Table = Build();

    private static Dictionary<string, MetaFunction> Build()
    {
        var t = new Dictionary<string, MetaFunction>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, int min, int max, Func<MetaCall, object> body) => t[name] = new MetaFunction(name, min, max, body);
        void No(string name, int min = 0, int max = int.MaxValue) => t[name] = new MetaFunction(name, min, max, _ => MetaValue.Zero, Supported: false);
        Core(Add);
        Game(Add, No);
        return t;
    }

    private static void Core(Action<string, int, int, Func<MetaCall, object>> add)
    {
        const int Many = int.MaxValue;

        // ---- variables: $ memory, @ persistent (per character), & global (per server)
        foreach (var (infix, sigil) in new[] { ("", '$'), ("p", '@'), ("g", '&') })
        {
            char s = sigil;
            add($"test{infix}var", 1, 1, c => MetaValue.Bool(c.Engine.Variables.Scope(s).Has(c.Str(0))));
            add($"get{infix}var", 1, 1, c => c.Engine.Variables.Scope(s).Get(c.Str(0)));
            add($"set{infix}var", 2, 2, c => { c.Engine.Variables.Scope(s).Set(c.Str(0), c.Arg(1)); return c.Arg(1); });
            add($"touch{infix}var", 1, 1, c => MetaValue.Bool(c.Engine.Variables.Scope(s).Touch(c.Str(0))));
            add($"clear{infix}var", 1, 1, c => MetaValue.Bool(c.Engine.Variables.Scope(s).Clear(c.Str(0))));
            add($"clearall{infix}vars", 0, 0, c => { c.Engine.Variables.Scope(s).ClearAll(); return MetaValue.True; });
        }

        // ---- logic
        add("istrue", 1, 1, c => MetaValue.Bool(c.Bool(0)));
        add("isfalse", 1, 1, c => MetaValue.Bool(!c.Bool(0)));
        add("iif", 3, 3, c => c.Bool(0) ? c.Arg(1) : c.Arg(2));
        add("ifthen", 2, 3, c => c.Bool(0) ? c.Engine.Nested(c.Run, c.Str(1)) : c.Has(2) ? c.Engine.Nested(c.Run, c.Str(2)) : MetaValue.Zero);
        add("exec", 1, 1, c => c.Engine.Nested(c.Run, c.Str(0)));
        add("delayexec", 2, 2, c =>
        {
            var expression = c.Str(1);
            MetaExpressionEngine.Parse(expression); // a mistake shows now, not later
            c.Engine.Delay(c.Num(0), expression);
            return MetaValue.True;
        });
        add("getobjectinternaltype", 1, 1, c => (double)MetaValue.TypeCode(c.Arg(0)));

        // ---- maths
        add("abs", 1, 1, c => Math.Abs(c.Num(0)));
        add("floor", 1, 1, c => Math.Floor(c.Num(0)));
        add("ceiling", 1, 1, c => Math.Ceiling(c.Num(0)));
        add("round", 1, 2, c => Math.Round(c.Num(0), Math.Clamp(c.Int(1, 0), 0, 15), MidpointRounding.AwayFromZero));
        add("sqrt", 1, 1, c => Math.Sqrt(c.Num(0)));
        add("sin", 1, 1, c => Math.Sin(c.Num(0)));
        add("cos", 1, 1, c => Math.Cos(c.Num(0)));
        add("tan", 1, 1, c => Math.Tan(c.Num(0)));
        add("asin", 1, 1, c => Math.Asin(c.Num(0)));
        add("acos", 1, 1, c => Math.Acos(c.Num(0)));
        add("atan", 1, 1, c => Math.Atan(c.Num(0)));
        add("atan2", 2, 2, c => Math.Atan2(c.Num(0), c.Num(1)));
        add("sinh", 1, 1, c => Math.Sinh(c.Num(0)));
        add("cosh", 1, 1, c => Math.Cosh(c.Num(0)));
        add("tanh", 1, 1, c => Math.Tanh(c.Num(0)));
        add("randint", 2, 2, c =>
        {
            int lo = c.Int(0), hi = c.Int(1);
            return hi <= lo ? lo : (double)c.Engine.Random.Next(lo, hi);
        });

        // ---- text
        add("strlen", 1, 1, c => (double)c.Str(0).Length);
        add("cstr", 1, 1, c => c.Str(0));
        add("tostring", 1, 1, c => c.Str(0));
        add("cnumber", 1, 1, c => MetaValue.IsNumber(c.Arg(0), out double n) ? n : 0.0);
        add("cstrf", 2, 2, c =>
        {
            try { return c.Num(0).ToString(c.Str(1), CultureInfo.InvariantCulture); }
            catch (FormatException) { throw new MetaExpressionException($"\"{c.Str(1)}\" is not a number format"); }
        });
        add("hexstr", 1, 1, c => ((long)c.Num(0)).ToString("X", CultureInfo.InvariantCulture));
        add("ord", 1, 1, c => c.Str(0) is { Length: > 0 } s ? (double)s[0] : 0.0);
        add("chr", 1, 1, c => ((char)c.Int(0)).ToString());
        add("getregexmatch", 2, 2, c =>
        {
            var m = c.Engine.Regex(c.Str(1)).Match(c.Str(0));
            return m.Success ? m.Value : "";
        });

        // ---- lists ($0 index, $1 item, $2 accumulator / second item in lambdas)
        add("listcreate", 0, Many, c => new MetaList(c.Args));
        add("listfromrange", 2, 2, c =>
        {
            int a = c.Int(0), b = c.Int(1);
            if (Math.Abs((long)b - a) > 1_000_000) throw new MetaExpressionException("the range is too long");
            var l = new MetaList();
            for (int i = a; a <= b ? i <= b : i >= b; i += a <= b ? 1 : -1) l.Items.Add((double)i);
            return l;
        });
        add("listadd", 2, 2, c => { c.List(0).Items.Add(c.Arg(1)); return c.Arg(0); });
        add("listinsert", 3, 3, c =>
        {
            var l = c.List(0);
            int i = Math.Clamp(IndexNode.Wrap(c.Num(2), l.Items.Count), 0, l.Items.Count);
            l.Items.Insert(i, c.Arg(1));
            return l;
        });
        add("listremove", 2, 2, c =>
        {
            var l = c.List(0);
            int i = l.Items.FindIndex(x => MetaValue.Equal(x, c.Arg(1)));
            if (i >= 0) l.Items.RemoveAt(i);
            return l;
        });
        add("listremoveat", 2, 2, c =>
        {
            var l = c.List(0);
            int i = ListIndex(l, c.Num(1));
            l.Items.RemoveAt(i);
            return l;
        });
        add("listgetitem", 2, 2, c => { var l = c.List(0); return l.Items[ListIndex(l, c.Num(1))]; });
        add("listcontains", 2, 2, c => MetaValue.Bool(c.List(0).Items.Any(x => MetaValue.Equal(x, c.Arg(1)))));
        add("listindexof", 2, 2, c => (double)c.List(0).Items.FindIndex(x => MetaValue.Equal(x, c.Arg(1))));
        add("listlastindexof", 2, 2, c => (double)c.List(0).Items.FindLastIndex(x => MetaValue.Equal(x, c.Arg(1))));
        add("listcopy", 1, 1, c => new MetaList(c.List(0).Items));
        add("listreverse", 1, 1, c => new MetaList(Enumerable.Reverse(c.List(0).Items)));
        add("listpop", 1, 2, c =>
        {
            var l = c.List(0);
            if (l.Items.Count == 0) throw new MetaExpressionException("the list is empty");
            int i = c.Has(1) ? ListIndex(l, c.Num(1)) : l.Items.Count - 1;
            var v = l.Items[i];
            l.Items.RemoveAt(i);
            return v;
        });
        add("listcount", 1, 1, c => (double)c.List(0).Items.Count);
        add("listclear", 1, 1, c => { c.List(0).Items.Clear(); return c.Arg(0); });
        add("listfilter", 2, 2, c =>
        {
            var l = c.List(0);
            var e = c.Str(1);
            var result = new MetaList();
            for (int i = 0; i < l.Items.Count; i++)
                if (MetaValue.IsTrue(c.Lambda(e, (double)i, l.Items[i]))) result.Items.Add(l.Items[i]);
            return result;
        });
        add("listmap", 2, 2, c =>
        {
            var l = c.List(0);
            var e = c.Str(1);
            var result = new MetaList();
            for (int i = 0; i < l.Items.Count; i++) result.Items.Add(c.Lambda(e, (double)i, l.Items[i]));
            return result;
        });
        add("listreduce", 2, 2, c =>
        {
            // $2 starts as the first item and becomes each result; $1 is the next item, $0 its index.
            var l = c.List(0);
            var e = c.Str(1);
            if (l.Items.Count == 0) return MetaValue.Zero;
            object acc = l.Items[0];
            for (int i = 1; i < l.Items.Count; i++) acc = c.Lambda(e, (double)i, l.Items[i], acc);
            return acc;
        });
        add("listsort", 1, 2, c =>
        {
            var items = c.List(0).Items.ToList();
            Comparison<object> compare = c.Has(1)
                ? (a, b) => Math.Sign(MetaValue.ToNumber(c.Lambda(c.Str(1), 0.0, a, b), "the sort expression's result"))
                : Natural;
            return new MetaList(MergeSort(items, compare));
        });

        // ---- dictionaries
        add("dictcreate", 0, Many, c =>
        {
            if (c.Count % 2 != 0) throw new MetaExpressionException("takes keys and values in pairs");
            var d = new MetaDict();
            for (int i = 0; i < c.Count; i += 2) d.Items[c.Str(i)] = c.Arg(i + 1);
            return d;
        });
        add("dictgetitem", 2, 2, c => c.Dict(0).Items.TryGetValue(c.Str(1), out var v) ? v : MetaValue.Zero);
        add("dictadditem", 3, 3, c =>
        {
            var d = c.Dict(0);
            bool had = d.Items.ContainsKey(c.Str(1));
            d.Items[c.Str(1)] = c.Arg(2);
            return MetaValue.Bool(!had);
        });
        add("dicthaskey", 2, 2, c => MetaValue.Bool(c.Dict(0).Items.ContainsKey(c.Str(1))));
        add("dictremovekey", 2, 2, c => MetaValue.Bool(c.Dict(0).Items.Remove(c.Str(1))));
        add("dictkeys", 1, 1, c => new MetaList(c.Dict(0).Items.Keys));
        add("dictvalues", 1, 1, c => new MetaList(c.Dict(0).Items.Values));
        add("dictsize", 1, 1, c => (double)c.Dict(0).Items.Count);
        add("dictclear", 1, 1, c => { c.Dict(0).Items.Clear(); return c.Arg(0); });
        add("dictcopy", 1, 1, c =>
        {
            var d = new MetaDict();
            foreach (var (k, v) in c.Dict(0).Items) d.Items[k] = v;
            return d;
        });

        // ---- stopwatches
        add("stopwatchcreate", 0, 0, _ => new MetaStopwatch());
        add("stopwatchstart", 1, 1, c => { c.Watch(0).Start(); return c.Arg(0); });
        add("stopwatchstop", 1, 1, c => { c.Watch(0).Stop(); return c.Arg(0); });
        add("stopwatchelapsedseconds", 1, 1, c => c.Watch(0).ElapsedSeconds);

        // ---- real time
        add("getunixtime", 0, 0, c => (double)new DateTimeOffset(DateTime.SpecifyKind(c.Engine.Clock(), DateTimeKind.Utc)).ToUnixTimeSeconds());
        add("getdatetimeutc", 0, 1, c => FormatDate(c.Engine.Clock(), c.Str(0, "")));
        add("getdatetimelocal", 0, 1, c => FormatDate(c.Engine.Clock().ToLocalTime(), c.Str(0, "")));
    }

    private static int ListIndex(MetaList l, double index)
    {
        int i = IndexNode.Wrap(index, l.Items.Count);
        if (i < 0 || i >= l.Items.Count) throw new MetaExpressionException($"index {MetaValue.FormatNumber(index)} is outside the list (it has {l.Items.Count})");
        return i;
    }

    private static string FormatDate(DateTime at, string format)
    {
        try { return at.ToString(format.Length == 0 ? "G" : format, CultureInfo.InvariantCulture); }
        catch (FormatException) { throw new MetaExpressionException($"\"{format}\" is not a date format"); }
    }

    /// <summary>Numbers before text; numbers by value, text ignoring case, anything else as text.</summary>
    private static int Natural(object a, object b)
    {
        bool na = MetaValue.IsNumber(a, out double x), nb = MetaValue.IsNumber(b, out double y);
        if (na && nb) return x.CompareTo(y);
        if (na != nb) return na ? -1 : 1;
        return string.Compare(MetaValue.ToText(a), MetaValue.ToText(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A stable sort that tolerates comparisons that aren't consistent (a lambda's), unlike List.Sort.</summary>
    private static List<object> MergeSort(List<object> items, Comparison<object> compare)
    {
        if (items.Count <= 1) return items;
        int mid = items.Count / 2;
        var left = MergeSort(items.GetRange(0, mid), compare);
        var right = MergeSort(items.GetRange(mid, items.Count - mid), compare);
        var result = new List<object>(items.Count);
        int i = 0, j = 0;
        while (i < left.Count && j < right.Count) result.Add(compare(right[j], left[i]) < 0 ? right[j++] : left[i++]);
        result.AddRange(left.Skip(i));
        result.AddRange(right.Skip(j));
        return result;
    }
}
