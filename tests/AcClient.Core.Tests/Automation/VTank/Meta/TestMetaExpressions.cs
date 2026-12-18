using System.Globalization;
using AcClient.Core.Automation.VTank.Meta;

namespace AcClient.Core.Tests.Automation.VTank.Meta;

/// <summary>
/// A tiny stand-in for the expression engine, for tests only: statements split by ";",
/// getvar[n], setvar[n,v], a==b, numbers and `text`. The real engine replaces it.
/// </summary>
public sealed class TestMetaExpressions : IMetaExpressions, IMetaVariables
{
    public Dictionary<string, object> Vars { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Evaluated { get; } = new();

    public void SetVariable(string name, object value) => Vars[name] = value;

    public object Evaluate(string expression)
    {
        Evaluated.Add(expression);
        object result = 0.0;
        foreach (var statement in expression.Split(';')) result = One(statement.Trim());
        return result;
    }

    public bool IsTrue(object value) => value switch
    {
        double d => d != 0,
        bool b => b,
        string s => s.Length > 0 && s != "0" && !s.Equals("false", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private object One(string e)
    {
        int eq = e.IndexOf("==", StringComparison.Ordinal);
        if (eq >= 0) return Text(One(e[..eq].Trim())) == Text(One(e[(eq + 2)..].Trim())) ? 1.0 : 0.0;
        if (e.StartsWith("getvar[", StringComparison.OrdinalIgnoreCase) && e.EndsWith(']'))
            return Vars.TryGetValue(e[7..^1].Trim(), out var v) ? v : 0.0;
        if (e.StartsWith("setvar[", StringComparison.OrdinalIgnoreCase) && e.EndsWith(']'))
        {
            var parts = e[7..^1].Split(',', 2);
            return Vars[parts[0].Trim()] = One(parts.Length > 1 ? parts[1].Trim() : "0");
        }
        if (e.Length >= 2 && e[0] == '`' && e[^1] == '`') return e[1..^1];
        if (double.TryParse(e, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
        return e;
    }

    private static string Text(object v) => v is double d ? d.ToString(CultureInfo.InvariantCulture) : v.ToString() ?? "";
}
