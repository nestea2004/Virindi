using System.Globalization;
using System.Text;
using AcClient.Core.World.Map;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>A world object as an expression value: its id. Functions look it up again when they use it.</summary>
public sealed record MetaObject(uint Id)
{
    public override string ToString() => $"0x{Id:X8}";
}

/// <summary>A list value (listcreate[...]). Lists are passed by reference, as in UtilityBelt.</summary>
public sealed class MetaList(IEnumerable<object>? items = null)
{
    public List<object> Items { get; } = items is null ? new() : new(items);
}

/// <summary>A dictionary value (dictcreate[...]). Keys are text and are compared ignoring case.</summary>
public sealed class MetaDict
{
    public Dictionary<string, object> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A map position: north/south and east/west in map units, height in map units (240 m each), like VTank.</summary>
public sealed record MetaCoordinates(double NorthSouth, double EastWest, double Z = 0)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(NorthSouth):0.0##}{(NorthSouth >= 0 ? 'N' : 'S')}, {Math.Abs(EastWest):0.0##}{(EastWest >= 0 ? 'E' : 'W')}");

    /// <summary>Metres between two positions, flat (ignoring height) or with height.</summary>
    public double DistanceTo(MetaCoordinates other, bool withZ)
    {
        double dx = (EastWest - other.EastWest) * MapCoordinates.MetresPerUnit, dy = (NorthSouth - other.NorthSouth) * MapCoordinates.MetresPerUnit;
        double dz = withZ ? (Z - other.Z) * MapCoordinates.MetresPerUnit : 0;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

/// <summary>A stopwatch (stopwatchcreate[]): counts seconds while running.</summary>
public sealed class MetaStopwatch
{
    private readonly System.Diagnostics.Stopwatch _watch = new();
    public void Start() => _watch.Start();
    public void Stop() => _watch.Stop();
    public bool Running => _watch.IsRunning;
    public double ElapsedSeconds => _watch.Elapsed.TotalSeconds;
}

/// <summary>
/// The rules values follow: what counts as true, how values compare, add and print.
/// <para>
/// Values are numbers (always <see cref="double"/>; true and false are 1 and 0), text, world objects
/// (<see cref="MetaObject"/>; a lookup that finds nothing gives the number 0), lists, dictionaries,
/// coordinates and stopwatches.
/// </para>
/// <para>
/// Truth (<see cref="IsTrue"/>): a number is true unless it is 0 (or not a number). Text that reads as a
/// number counts as that number; "true"/"false" count as 1/0 (any case); empty text is false; any other
/// text is true. Objects, lists, dictionaries, coordinates and stopwatches are true. No value is false.
/// UB's istrue[]/isfalse[] use these rules too.
/// </para>
/// </summary>
public static class MetaValue
{
    public static readonly object True = 1.0, False = 0.0, Zero = 0.0;

    public static object Bool(bool b) => b ? True : False;

    /// <summary>Puts a host value into expression form: numbers become doubles, bools 1/0, null 0.</summary>
    public static object From(object? value) => value switch
    {
        null => Zero,
        double => value,
        bool b => Bool(b),
        int i => (double)i,
        uint u => (double)u,
        long l => (double)l,
        ulong ul => (double)ul,
        float f => (double)f,
        short s => (double)s,
        ushort us => (double)us,
        byte by => (double)by,
        sbyte sb => (double)sb,
        decimal m => (double)m,
        _ => value,
    };

    public static bool IsTrue(object? value) => value switch
    {
        null => false,
        double d => d != 0 && !double.IsNaN(d),
        string s => TryNumber(s, out double n) ? n != 0 : s.Length > 0 && !s.Equals("false", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    /// <summary>Reads text as a number the way expressions write them: invariant culture, or hex 0x...; also true/false.</summary>
    public static bool TryNumber(string text, out double value)
    {
        var t = text.Trim();
        if (t.Length == 0) { value = 0; return false; }
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && t.Length > 2
            && long.TryParse(t.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex))
        { value = hex; return true; }
        if (t.Equals("true", StringComparison.OrdinalIgnoreCase)) { value = 1; return true; }
        if (t.Equals("false", StringComparison.OrdinalIgnoreCase)) { value = 0; return true; }
        if (char.IsLetter(t[0]) && !t.Equals("Infinity", StringComparison.Ordinal)) { value = 0; return false; } // "NaN", "e5" are text
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A value as a number; text that does not read as one is an error naming <paramref name="what"/>.</summary>
    public static double ToNumber(object? value, string what = "value") => value switch
    {
        double d => d,
        string s when TryNumber(s, out double n) => n,
        null => 0,
        _ => throw new MetaExpressionException($"{what} must be a number, not {Describe(value)}"),
    };

    public static bool IsNumber(object? value, out double number)
    {
        switch (value)
        {
            case double d: number = d; return true;
            case string s when TryNumber(s, out number): return true;
            default: number = 0; return false;
        }
    }

    /// <summary>
    /// == : numbers compare as numbers (text that reads as a number counts as one, so `4` == 4);
    /// text compares ignoring case; objects by id; coordinates by value; lists and dictionaries by identity.
    /// Anything else, including a number against text that is not a number, is unequal.
    /// </summary>
    public static bool Equal(object? a, object? b)
    {
        if (a is double || b is double)
            return IsNumber(a, out double x) && IsNumber(b, out double y) && x == y;
        return (a, b) switch
        {
            (string s, string t) => (TryNumber(s, out double x) && TryNumber(t, out double y)) ? x == y : string.Equals(s, t, StringComparison.OrdinalIgnoreCase),
            (MetaObject o, MetaObject p) => o.Id == p.Id,
            (MetaCoordinates c, MetaCoordinates d) => c == d,
            (null, null) => true,
            _ => ReferenceEquals(a, b),
        };
    }

    /// <summary>A value as text: numbers in invariant culture (1, 1.5), objects by name when <paramref name="name"/> knows it.</summary>
    public static string ToText(object? value, Func<uint, string?>? name = null) => value switch
    {
        null => "",
        string s => s,
        double d => FormatNumber(d),
        MetaObject o => name?.Invoke(o.Id) ?? o.ToString(),
        MetaList l => "[" + string.Join(",", l.Items.Select(i => ToText(i, name))) + "]",
        MetaDict dict => "{" + string.Join(",", dict.Items.Select(kv => kv.Key + ":" + ToText(kv.Value, name))) + "}",
        MetaCoordinates c => c.ToString(),
        MetaStopwatch w => FormatNumber(w.ElapsedSeconds),
        _ => value.ToString() ?? "",
    };

    public static string FormatNumber(double d)
    {
        if (double.IsPositiveInfinity(d)) return "Infinity";
        if (double.IsNegativeInfinity(d)) return "-Infinity";
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>UB's getobjectinternaltype[]: 0 none, 1 number, 3 text, 7 world object; ours beyond: 8 list, 9 dictionary, 10 coordinates, 11 stopwatch.</summary>
    public static int TypeCode(object? value) => value switch
    {
        null => 0,
        double => 1,
        string => 3,
        MetaObject => 7,
        MetaList => 8,
        MetaDict => 9,
        MetaCoordinates => 10,
        MetaStopwatch => 11,
        _ => 0,
    };

    public static string Describe(object? value) => value switch
    {
        null => "nothing",
        double d => "number " + FormatNumber(d),
        string s => "text \"" + (s.Length > 40 ? s[..40] + "…" : s) + "\"",
        MetaObject o => "object " + o,
        MetaList => "a list",
        MetaDict => "a dictionary",
        MetaCoordinates c => "coordinates " + c,
        MetaStopwatch => "a stopwatch",
        _ => value.GetType().Name,
    };

    /// <summary>Text with the characters an expression would read specially escaped, so it reads back as the same text.</summary>
    public static string Quote(string text)
    {
        var sb = new StringBuilder("`");
        foreach (char c in text) { if (c is '`' or '\\') sb.Append('\\'); sb.Append(c); }
        return sb.Append('`').ToString();
    }
}

/// <summary>A problem reading or running an expression. The message says what and where.</summary>
public sealed class MetaExpressionException(string message, int position = -1) : Exception(message)
{
    /// <summary>Where in the expression (0-based), or -1 when not known.</summary>
    public int Position { get; } = position;
}
