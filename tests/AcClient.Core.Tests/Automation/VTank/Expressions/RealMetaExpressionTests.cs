using System.Globalization;
using System.Text;
using AcClient.Core.Automation.VTank.Expressions;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation.VTank.Expressions;

/// <summary>
/// Every expression in the real .met files (the folder <see cref="VTankFiles"/> finds) must read:
/// Expression conditions (26, key 'e'), Expression and Chat Expression actions (7 and 8, key 'e')
/// and the values of Set Option actions (12, key 'v'). The few that don't are known mistakes in
/// those metas and are listed in <see cref="KnownBroken"/> with why.
/// </summary>
public class RealMetaExpressionTests(ITestOutputHelper output)
{
    /// <summary>
    /// The mistakes found in the real metas, by the error they give. Each is wrong as written (UB
    /// rejects them too), so they are expected not to read; any other failure is a bug here.
    /// </summary>
    private static readonly string[] KnownMistakes =
    [
        "with no '[' to close",       // an unescaped ']' in chat text: \/t ...\ \[secondary]\.
        "found the end",              // a missing ']' at the end: setvar[tabletA,getvar[tabletA]+1
        "did you mean '=='",          // '=' for '==' or '>=': getvar[BuffSelfSpellLevel]=7   getpvar[Quest]=>0
        "Unexpected text \",getvar",   // setvar[lumNeeded],getvar[lumNeeded]+...  (the ']' in the wrong place)
        "found '['",                  // an unescaped '[' in chat text: chatbox[\/ub usei [Normal] Portal ...]
    ];

    /// <summary>Misspelt function names in the real metas (UB doesn't know them either).</summary>
    private static readonly string[] KnownMisspellings = ["getquestktrequires"];

    public sealed record Found(string File, string Kind, string Expression);

    [Fact]
    public void Every_expression_in_the_real_metas_reads()
    {
        var all = VTankFiles.All("*.met").SelectMany(ExpressionsIn).ToList();
        if (all.Count == 0) return; // no VirindiTank folder here

        var failures = new List<(Found Found, string Error)>();
        var unknown = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unsupported = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in all)
        {
            if (!MetaExpressionEngine.TryParse(f.Expression, out var node, out var error)) { failures.Add((f, error!)); continue; }
            foreach (var name in node!.Functions)
            {
                if (!MetaExpressionEngine.IsKnownFunction(name)) unknown[name] = unknown.GetValueOrDefault(name) + 1;
                else if (!MetaExpressionEngine.IsSupportedFunction(name)) unsupported[name] = unsupported.GetValueOrDefault(name) + 1;
            }
        }

        int distinct = all.Select(f => f.Expression).Distinct().Count();
        output.WriteLine($"{all.Count} expressions ({distinct} different) in {all.Select(f => f.File).Distinct().Count()} metas; {failures.Count} don't read.");
        foreach (var (f, error) in failures.DistinctBy(x => x.Found.Expression)) output.WriteLine($"  {Path.GetFileName(f.File)} [{f.Kind}] {f.Expression}\n      -> {error}");
        output.WriteLine("Functions used that the library lacks: " + (unknown.Count == 0 ? "none" : string.Join(", ", unknown.Select(kv => $"{kv.Key} ×{kv.Value}"))));
        output.WriteLine("Functions used that give 0 here: " + (unsupported.Count == 0 ? "none" : string.Join(", ", unsupported.Select(kv => $"{kv.Key} ×{kv.Value}"))));

        var unexpected = failures.Where(x => !KnownMistakes.Any(m => x.Error.Contains(m, StringComparison.Ordinal))).ToList();
        Assert.True(unexpected.Count == 0, "Expressions that don't read:\n" + string.Join("\n", unexpected.Select(x => $"{x.Found.File} [{x.Found.Kind}] {x.Found.Expression} -> {x.Error}")));
        Assert.Empty(unknown.Keys.Except(KnownMisspellings, StringComparer.OrdinalIgnoreCase));
        Assert.True(failures.Count * 50 < all.Count, $"{failures.Count} of {all.Count} expressions don't read");
    }

    [Fact]
    public void Every_real_expression_runs_without_throwing()
    {
        var all = VTankFiles.All("*.met").SelectMany(ExpressionsIn).Select(f => f.Expression).Distinct().ToList();
        if (all.Count == 0) return;
        var host = new FakeBotHost();
        var engine = new MetaExpressionEngine(new BotHostMetaWorld(host));
        var errors = new Dictionary<string, int>();
        foreach (var e in all)
        {
            if (!MetaExpressionEngine.TryParse(e, out _, out _)) continue;
            if (engine.TryEvaluate(e, out _, out var error)) continue;
            var kind = System.Text.RegularExpressions.Regex.Replace(error!, "\"[^\"]*\"|\\d+", "…");
            errors[kind] = errors.GetValueOrDefault(kind) + 1;
        }
        engine.Tick();
        output.WriteLine($"Ran {all.Count} different expressions against an empty fake game; errors by kind:");
        foreach (var (kind, n) in errors.OrderByDescending(kv => kv.Value)) output.WriteLine($"  {n,5}  {kind}");
    }

    [Fact]
    public void The_reader_finds_expressions_in_a_small_meta()
    {
        const string Met = "1\nCondAct\n5\nCType\nAType\nCData\nAData\nState\nn\nn\nn\nn\nn\n1\n" +
            "i\n26\ni\n7\nTABLE\n2\nk\nv\nn\nn\n1\ns\ne\ns\ngetvar[a]==1\nTABLE\n2\nk\nv\nn\nn\n1\ns\ne\ns\nsetvar[a,2]\ns\nDefault\n";
        var found = ExpressionsIn("x.met", Encoding.Latin1.GetBytes(Met)).ToList();
        Assert.Equal(["getvar[a]==1", "setvar[a,2]"], found.Select(f => f.Expression).ToArray());
    }

    // ---------------------------------------------------------------- a small .met reader

    public static IEnumerable<Found> ExpressionsIn(string file) => ExpressionsIn(file, File.ReadAllBytes(file));

    public static IEnumerable<Found> ExpressionsIn(string file, byte[] bytes)
    {
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var r = new MetReader(Encoding.Latin1.GetString(bytes, start, bytes.Length - start));
        if (r.Line() != "1") yield break;
        r.Line(); // "CondAct"
        var found = new List<Found>();
        foreach (var row in r.Table())
        {
            Visit(file, 'c', row["CType"], row["CData"], found);
            Visit(file, 'a', row["AType"], row["AData"], found);
        }
        foreach (var f in found)
        {
            // Back from Latin-1 to the text VTank meant (the files are UTF-8 where they aren't ASCII).
            var text = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(f.Expression));
            yield return f with { Expression = text };
        }
    }

    private static void Visit(string file, char kind, object type, object data, List<Found> found)
    {
        int t = Convert.ToInt32(type, CultureInfo.InvariantCulture);
        var table = data as List<Dictionary<string, object>>;
        if (table is not null && ((kind == 'c' && t is 2 or 3 or 21) || (kind == 'a' && t == 3)))
        {
            foreach (var row in table)
                if (row.TryGetValue("K", out var k) && row.TryGetValue("V", out var v)) Visit(file, kind, k, v, found);
            return;
        }
        if (table is null) return;
        var kv = table.Where(row => row.ContainsKey("k") && row.ContainsKey("v"))
            .ToDictionary(row => Convert.ToString(row["k"], CultureInfo.InvariantCulture)!, row => row["v"]);
        string? Get(string key) => kv.TryGetValue(key, out var v) ? v as string : null;
        if (kind == 'c' && t == 26 && Get("e") is { } ce) found.Add(new Found(file, "condition 26", ce));
        if (kind == 'a' && t is 7 or 8 && Get("e") is { } ae) found.Add(new Found(file, $"action {t}", ae));
        if (kind == 'a' && t == 12 && Get("v") is { } sv) found.Add(new Found(file, "action 12 value", sv));
    }

    /// <summary>VTank's table text: values are a type line then the value; 'ba' is a byte count then raw bytes.</summary>
    private sealed class MetReader(string text)
    {
        private int _p;

        public string Line()
        {
            if (_p > text.Length) throw new InvalidDataException("past the end");
            int e = text.IndexOf('\n', _p);
            if (e < 0) e = text.Length;
            var line = text[_p..e].TrimEnd('\r');
            _p = e + 1;
            return line;
        }

        public object Value()
        {
            var type = Line();
            switch (type)
            {
                case "TABLE": return Table();
                case "ba":
                {
                    int n = int.Parse(Line(), CultureInfo.InvariantCulture), got = 0, s = _p;
                    // VTank counted line ends as two bytes even in files saved with bare '\n'.
                    while (got < n && _p < text.Length)
                    {
                        got += text[_p] == '\n' && (_p == 0 || text[_p - 1] != '\r') ? 2 : 1;
                        _p++;
                    }
                    return text[s.._p];
                }
                case "i":
                    return int.Parse(Line(), CultureInfo.InvariantCulture);
                default:
                    return Line();
            }
        }

        public List<Dictionary<string, object>> Table()
        {
            int columns = int.Parse(Line(), CultureInfo.InvariantCulture);
            var names = Enumerable.Range(0, columns).Select(_ => Line()).ToArray();
            for (int i = 0; i < columns; i++) Line();
            int rows = int.Parse(Line(), CultureInfo.InvariantCulture);
            var list = new List<Dictionary<string, object>>(rows);
            for (int i = 0; i < rows; i++)
            {
                var row = new Dictionary<string, object>();
                foreach (var name in names) row[name] = Value();
                list.Add(row);
            }
            return list;
        }
    }
}
