using System.Globalization;
using System.Text;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>The kinds of value VirindiTank's serialized tables hold, by the code written before each value.</summary>
public enum MetaValueKind
{
    /// <summary>"i": a whole number.</summary>
    Int,
    /// <summary>"s": one line of text.</summary>
    String,
    /// <summary>"d": a number with a fraction.</summary>
    Double,
    /// <summary>"b": True or False.</summary>
    Bool,
    /// <summary>"TABLE": a nested table.</summary>
    Table,
    /// <summary>"ba": a byte count, then that many raw bytes (an embedded route, a view's XML).</summary>
    Bytes,
}

/// <summary>One value in a VirindiTank table.</summary>
public sealed record MetaValue(MetaValueKind Kind, object Value)
{
    public static MetaValue Of(long v) => new(MetaValueKind.Int, v);
    public static MetaValue Of(string v) => new(MetaValueKind.String, v);
    public static MetaValue Of(double v) => new(MetaValueKind.Double, v);
    public static MetaValue Of(bool v) => new(MetaValueKind.Bool, v);
    public static MetaValue Of(MetaTable v) => new(MetaValueKind.Table, v);
    public static MetaValue Of(byte[] v) => new(MetaValueKind.Bytes, v);

    public MetaTable? Table => Value as MetaTable;
    public byte[]? Bytes => Value as byte[];

    /// <summary>The value as a whole number (numbers, booleans and numeric text convert).</summary>
    public long Long => Value switch
    {
        long l => l,
        double d => (long)d,
        bool b => b ? 1 : 0,
        string s when long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long l) => l,
        string s when double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) => (long)d,
        _ => 0,
    };

    public int Int => unchecked((int)Long);

    /// <summary>The value as a number (VTank writes "d" numbers with a point; text and whole numbers convert).</summary>
    public double Double => Value switch
    {
        long l => l,
        double d => d,
        bool b => b ? 1 : 0,
        string s when double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) => d,
        _ => 0,
    };

    /// <summary>The value as text (numbers in invariant culture, bytes as UTF-8).</summary>
    public string Text => Value switch
    {
        string s => s,
        long l => l.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "True" : "False",
        byte[] bytes => VTankText.Decode(bytes),
        MetaTable t => $"[table {t.Columns.Count}x{t.Rows.Count}]",
        _ => "",
    };

    public override string ToString() => Kind switch
    {
        MetaValueKind.Table => Text,
        MetaValueKind.Bytes => $"[{Bytes!.Length} bytes]",
        _ => Text,
    };
}

/// <summary>
/// A VirindiTank table: named columns and rows of typed values. A meta (.met) is one such table
/// (columns CType, AType, CData, AData, State); condition and action data are nested tables,
/// mostly two columns k/v (a key and its value) or K/V (a child's type and its data).
/// </summary>
public sealed class MetaTable
{
    public List<string> Columns { get; } = new();
    /// <summary>Each column's flag line as written (VTank writes "n").</summary>
    public List<string> Flags { get; } = new();
    public List<MetaValue[]> Rows { get; } = new();

    public int Column(string name) => Columns.FindIndex(c => c.Equals(name, StringComparison.Ordinal));
    public bool Has(string name) => Column(name) >= 0;

    /// <summary>The value in <paramref name="row"/> under <paramref name="column"/>, or null.</summary>
    public MetaValue? Get(int row, string column)
    {
        int c = Column(column);
        return c < 0 || row < 0 || row >= Rows.Count ? null : Rows[row][c];
    }

    /// <summary>A k/v table as a dictionary (keys exactly as written; later rows win).</summary>
    public Dictionary<string, MetaValue> KeyValues()
    {
        var map = new Dictionary<string, MetaValue>(StringComparer.Ordinal);
        int k = Column("k"), v = Column("v");
        if (k < 0 || v < 0) return map;
        foreach (var row in Rows) map[row[k].Text] = row[v];
        return map;
    }
}

/// <summary>A .met file that doesn't read as a VirindiTank meta.</summary>
public sealed class MetaFormatException(string message) : FormatException(message);

/// <summary>
/// Reads VirindiTank's serialized table format. The file is read as bytes, not lines, because a
/// byte array ("ba") holds raw bytes that need not end at a line end (a view's XML is followed
/// straight away by the next value's type code). Lines end in CRLF; a bare LF is also accepted,
/// and inside a byte array it counts as two bytes, since VTank counted line ends as CRLF.
/// </summary>
public sealed class MetaReader
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private readonly byte[] _bytes;
    private int _at;
    private int _line = 1;

    public MetaReader(byte[] bytes)
    {
        _bytes = bytes;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) _at = 3;
    }

    /// <summary>The byte offset reached.</summary>
    public int Offset => _at;

    /// <summary>True when only blank space is left.</summary>
    public bool AtEnd
    {
        get
        {
            for (int i = _at; i < _bytes.Length; i++)
                if (_bytes[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0)) return false;
            return true;
        }
    }

    /// <summary>Reads a whole meta file: "1", the table's name ("CondAct"), then the table. Returns the name and table.</summary>
    public static (string Name, MetaTable Table) ReadFile(byte[] bytes)
    {
        var r = new MetaReader(bytes);
        string version = r.Line();
        if (version.Trim() != "1") throw r.Error($"expected \"1\" on the first line, found \"{Clip(version)}\"");
        string name = r.Line();
        var table = r.ReadTable();
        if (!r.AtEnd) throw r.Error("there is more after the meta's table");
        return (name, table);
    }

    /// <summary>A table: column count, names, one flag per column, row count, then each row's values.</summary>
    public MetaTable ReadTable() => ReadTable(0);

    private MetaTable ReadTable(int depth)
    {
        if (depth > 64) throw Error("table nesting exceeds 64 levels");
        var t = new MetaTable();
        int columns = Count("column count");
        if (columns > 4096) throw Error("too many columns");
        for (int i = 0; i < columns; i++) t.Columns.Add(Line());
        for (int i = 0; i < columns; i++) t.Flags.Add(Line());
        int rows = Count("row count");
        if ((columns == 0 && rows > 0) || (long)rows * columns > _bytes.Length - _at)
            throw Error("impossible table dimensions");
        for (int i = 0; i < rows; i++)
        {
            var row = new MetaValue[columns];
            for (int c = 0; c < columns; c++) row[c] = ReadValue(depth);
            t.Rows.Add(row);
        }
        return t;
    }

    /// <summary>One typed value: its type code line, then the value.</summary>
    public MetaValue ReadValue() => ReadValue(0);

    private MetaValue ReadValue(int depth)
    {
        string code = Line();
        switch (code)
        {
            case "i":
            {
                string s = Line();
                return long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)
                    ? MetaValue.Of(v) : throw Error($"expected a whole number, found \"{Clip(s)}\"");
            }
            case "s": return MetaValue.Of(Line());
            case "d":
            {
                string s = Line();
                return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    ? MetaValue.Of(v) : throw Error($"expected a number, found \"{Clip(s)}\"");
            }
            case "b":
            {
                string s = Line().Trim();
                return MetaValue.Of(s.Equals("True", StringComparison.OrdinalIgnoreCase) || s == "1");
            }
            case "TABLE": return MetaValue.Of(ReadTable(depth + 1));
            case "ba": return MetaValue.Of(ReadBytes(Count("byte count")));
            default: throw Error($"unknown value type \"{Clip(code)}\"");
        }
    }

    private byte[] ReadBytes(int count)
    {
        int start = _at, counted = 0;
        while (counted < count)
        {
            if (_at >= _bytes.Length) throw Error($"the file ends inside a {count}-byte array");
            byte b = _bytes[_at];
            if (b == '\n')
            {
                _line++;
                counted += _at > 0 && _bytes[_at - 1] == '\r' ? 1 : 2;
            }
            else counted++;
            _at++;
        }
        return _bytes[start.._at];
    }

    private int Count(string what)
    {
        string s = Line();
        return int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0
            ? n : throw Error($"expected a {what}, found \"{Clip(s)}\"");
    }

    /// <summary>The next line, without its line end.</summary>
    public string Line()
    {
        if (_at >= _bytes.Length) throw Error("the file ends early");
        int start = _at;
        while (_at < _bytes.Length && _bytes[_at] != '\n') _at++;
        int end = _at;
        if (_at < _bytes.Length) { _at++; _line++; }
        if (end > start && _bytes[end - 1] == '\r') end--;
        return Utf8.GetString(_bytes, start, end - start);
    }

    private MetaFormatException Error(string what) => new($"Line {_line} (byte {_at}): {what}.");

    private static string Clip(string s) => s.Length > 40 ? s[..40] + "…" : s;
}
