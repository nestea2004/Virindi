namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>One step of running an expression: the engine, and the lambda values ($0, $1, $2) in force.</summary>
internal sealed class MetaRun(MetaExpressionEngine engine)
{
    public MetaExpressionEngine Engine { get; } = engine;
    private readonly List<Dictionary<string, object>> _locals = new();
    public int Depth;

    public bool TryLocal(string name, out object value)
    {
        for (int i = _locals.Count - 1; i >= 0; i--)
            if (_locals[i].TryGetValue(name, out value!)) return true;
        value = MetaValue.Zero;
        return false;
    }

    public IDisposable PushLocals(Dictionary<string, object> locals)
    {
        _locals.Add(locals);
        return new Pop(_locals);
    }

    private sealed class Pop(List<Dictionary<string, object>> list) : IDisposable
    {
        public void Dispose() => list.RemoveAt(list.Count - 1);
    }
}

/// <summary>A parsed expression. Run it with <see cref="MetaExpressionEngine.Run"/>.</summary>
public abstract class MetaNode
{
    protected MetaNode(int position) => Position = position;
    public int Position { get; }
    internal abstract object Eval(MetaRun run);

    /// <summary>Every function name called in this expression (for checks and reports).</summary>
    public virtual IEnumerable<string> Functions => [];
}

internal sealed class LiteralNode(object value, int position) : MetaNode(position)
{
    public object Value { get; } = value;
    internal override object Eval(MetaRun run) => Value;
}

internal sealed class SequenceNode(List<MetaNode> items, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run)
    {
        object last = MetaValue.Zero;
        foreach (var item in items) last = item.Eval(run);
        return last;
    }
    public override IEnumerable<string> Functions => items.SelectMany(i => i.Functions);
}

internal sealed class CallNode(string name, List<MetaNode> args, int position) : MetaNode(position)
{
    public string Name { get; } = name;
    public List<MetaNode> Args { get; } = args;

    internal override object Eval(MetaRun run)
    {
        var values = new object[Args.Count];
        for (int i = 0; i < values.Length; i++) values[i] = Args[i].Eval(run);
        return run.Engine.Call(run, Name, values, Position);
    }

    public override IEnumerable<string> Functions => Args.SelectMany(a => a.Functions).Prepend(Name);
}

internal sealed class VariableNode(char sigil, string? name, CallNode? computed, int position) : MetaNode(position)
{
    public char Sigil { get; } = sigil;

    public string NameIn(MetaRun run) => name ?? MetaValue.ToText(computed!.Eval(run));

    internal override object Eval(MetaRun run)
    {
        var n = NameIn(run);
        if (Sigil == '$' && run.TryLocal(n, out var local)) return local;
        return run.Engine.Variables.Scope(Sigil).Get(n);
    }

    public override IEnumerable<string> Functions => computed?.Functions ?? [];
}

internal sealed class AssignNode(VariableNode target, MetaNode value, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run)
    {
        var name = target.NameIn(run);
        var v = value.Eval(run);
        run.Engine.Variables.Scope(target.Sigil).Set(name, v);
        return v;
    }
    public override IEnumerable<string> Functions => target.Functions.Concat(value.Functions);
}

internal sealed class AndNode(MetaNode left, MetaNode right, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run) => MetaValue.Bool(MetaValue.IsTrue(left.Eval(run)) && MetaValue.IsTrue(right.Eval(run)));
    public override IEnumerable<string> Functions => left.Functions.Concat(right.Functions);
}

internal sealed class OrNode(MetaNode left, MetaNode right, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run) => MetaValue.Bool(MetaValue.IsTrue(left.Eval(run)) || MetaValue.IsTrue(right.Eval(run)));
    public override IEnumerable<string> Functions => left.Functions.Concat(right.Functions);
}

internal sealed class UnaryNode(string op, MetaNode operand, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run)
    {
        var v = operand.Eval(run);
        return op switch
        {
            "-" => -MetaValue.ToNumber(v, "The value after '-'"),
            "+" => MetaValue.ToNumber(v, "The value after '+'"),
            _ => (double)~Bits(v, "~"),
        };
    }

    internal static long Bits(object v, string op) => (long)MetaValue.ToNumber(v, $"A value of '{op}'");
    public override IEnumerable<string> Functions => operand.Functions;
}

internal sealed class BinaryNode(string op, MetaNode left, MetaNode right, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run)
    {
        var a = left.Eval(run);
        var b = right.Eval(run);
        switch (op)
        {
            case "==": return MetaValue.Bool(MetaValue.Equal(a, b));
            case "!=": return MetaValue.Bool(!MetaValue.Equal(a, b));
            case "#": return MetaValue.Bool(run.Engine.IsMatch(MetaValue.ToText(b), run.Engine.Text(a)));
            case "+":
                if (a is double x && b is double y) return x + y;
                return run.Engine.Text(a) + run.Engine.Text(b);
        }
        if (op is "&" or "|" or "^" or "<<" or ">>")
        {
            long p = UnaryNode.Bits(a, op), q = UnaryNode.Bits(b, op);
            return (double)(op switch
            {
                "&" => p & q,
                "|" => p | q,
                "^" => p ^ q,
                "<<" => p << (int)q,
                _ => p >> (int)q,
            });
        }
        double l = MetaValue.ToNumber(a, $"The left side of '{op}'"), r = MetaValue.ToNumber(b, $"The right side of '{op}'");
        return op switch
        {
            "-" => l - r,
            "*" => l * r,
            "/" => r == 0 ? throw new MetaExpressionException("Division by zero", Position) : l / r,
            "%" => r == 0 ? throw new MetaExpressionException("Remainder of division by zero", Position) : l % r,
            "<" => MetaValue.Bool(l < r),
            ">" => MetaValue.Bool(l > r),
            "<=" => MetaValue.Bool(l <= r),
            ">=" => MetaValue.Bool(l >= r),
            _ => throw new MetaExpressionException($"Unknown operator '{op}'", Position),
        };
    }

    public override IEnumerable<string> Functions => left.Functions.Concat(right.Functions);
}

internal sealed class IndexNode(MetaNode target, MetaNode index, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run)
    {
        var t = target.Eval(run);
        var i = index.Eval(run);
        switch (t)
        {
            case MetaList list:
            {
                int n = Wrap(MetaValue.ToNumber(i, "A list index"), list.Items.Count);
                return n >= 0 && n < list.Items.Count ? list.Items[n] : throw new MetaExpressionException($"List index {MetaValue.ToText(i)} is outside the list (it has {list.Items.Count})", Position);
            }
            case MetaDict dict:
                return dict.Items.TryGetValue(MetaValue.ToText(i), out var v) ? v : throw new MetaExpressionException($"The dictionary has no key \"{MetaValue.ToText(i)}\"", Position);
            case string s:
            {
                int n = Wrap(MetaValue.ToNumber(i, "A text index"), s.Length);
                return n >= 0 && n < s.Length ? s[n].ToString() : throw new MetaExpressionException($"Text index {MetaValue.ToText(i)} is outside the text (length {s.Length})", Position);
            }
            default:
                throw new MetaExpressionException($"Only lists, dictionaries and text take {{index}}, not {MetaValue.Describe(t)}", Position);
        }
    }

    internal static int Wrap(double index, int count)
    {
        int n = (int)Math.Truncate(index);
        return n < 0 ? n + count : n;
    }

    public override IEnumerable<string> Functions => target.Functions.Concat(index.Functions);
}

internal sealed class SliceNode(MetaNode target, MetaNode? from, MetaNode? to, int position) : MetaNode(position)
{
    internal override object Eval(MetaRun run)
    {
        var t = target.Eval(run);
        int count = t switch
        {
            string s => s.Length,
            MetaList l => l.Items.Count,
            _ => throw new MetaExpressionException($"Only text and lists can be sliced with {{a:b}}, not {MetaValue.Describe(t)}", Position),
        };
        int a = from is null ? 0 : Clamp(IndexNode.Wrap(MetaValue.ToNumber(from.Eval(run), "A slice start"), count), count);
        int b = to is null ? count : Clamp(IndexNode.Wrap(MetaValue.ToNumber(to.Eval(run), "A slice end"), count), count);
        if (b < a) b = a;
        return t is string str ? str[a..b] : new MetaList(((MetaList)t).Items.GetRange(a, b - a));
    }

    private static int Clamp(int i, int count) => Math.Clamp(i, 0, count);

    public override IEnumerable<string> Functions =>
        target.Functions.Concat(from?.Functions ?? []).Concat(to?.Functions ?? []);
}
