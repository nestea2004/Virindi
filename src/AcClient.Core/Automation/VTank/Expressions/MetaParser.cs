namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>
/// Reads an expression into a tree. Precedence, loosest first (C-like; operators on one line bind
/// equally and group left to right, except '=' which groups right to left):
/// <code>
///  1  ;                      statements; the value is the last one's
///  2  ||                     or (stops at the first true side)
///  3  &amp;&amp;                     and (stops at the first false side)
///  4  $x = ...               assignment ($x, @x, &amp;x); the value is what was assigned
///  5  |                      bitwise or
///  6  ^                      bitwise xor
///  7  &amp;                      bitwise and
///  8  ==  !=  #              equal, unequal, regex match (text # pattern, ignoring case)
///  9  &lt;  &gt;  &lt;=  &gt;=           comparisons
/// 10  &lt;&lt;  &gt;&gt;                 bit shifts
/// 11  +  -                   add / join text, subtract
/// 12  *  /  %                multiply, divide, remainder
/// 13  -  +  ~                unary minus, plus, bitwise not
/// 14  x{i}  x{a:b}           list/dictionary/text index, slice (negative counts from the end)
/// 15  numbers, text, f[...], variables, ( ... )
/// </code>
/// Assignment binds tighter than &amp;&amp; and ||, as metas expect: <c>$a=1&amp;&amp;$b=1</c> sets both, and
/// <c>$x=getvar[y]+1</c> assigns the sum. It groups right to left (<c>$a=$b=2</c>). A '=' after anything
/// but a variable is an error (usually a '==' typed as '=').
/// </summary>
internal sealed class MetaParser
{
    private readonly List<Token> _tokens;
    private int _at;

    private MetaParser(List<Token> tokens) => _tokens = tokens;

    public static MetaNode Parse(string source)
    {
        var parser = new MetaParser(MetaLexer.Tokenize(source));
        if (parser.Peek.Kind == TokenKind.End) return new LiteralNode(MetaValue.Zero, 0);
        var node = parser.Sequence();
        // Stray ']'s at the very end are let go: dozens of working metas end chat lines and setvars
        // with one ("...+\\ Seconds]", "setvar[x, none]]"), so UB evidently ignored them.
        while (parser.Peek.Kind == TokenKind.RBracket && parser._tokens.Skip(parser._at).All(t => t.Kind is TokenKind.RBracket or TokenKind.End))
            parser.Take();
        if (parser.Peek.Kind != TokenKind.End)
            throw new MetaExpressionException($"Unexpected {parser.Peek} at {parser.Peek.Position + 1}" + Hint(parser.Peek), parser.Peek.Position);
        return node;
    }

    private static string Hint(Token t) => t.Kind switch
    {
        TokenKind.RBracket => " (a ']' with no '[' to close)",
        TokenKind.RParen => " (a ')' with no '(' to close)",
        TokenKind.RBrace => " (a '}' with no '{' to close)",
        TokenKind.LBracket => " (only function names take '[': put text in `backticks`)",
        _ => "",
    };

    private Token Peek => _tokens[_at];
    private Token Take() => _tokens[_at++];

    private bool IsOp(string op) => Peek.Kind == TokenKind.Operator && Peek.Text == op;

    private Token Expect(TokenKind kind, string what)
    {
        if (Peek.Kind != kind) throw new MetaExpressionException($"Expected {what} at {Peek.Position + 1}, found {Peek}", Peek.Position);
        return Take();
    }

    private MetaNode Sequence()
    {
        var first = Assignment();
        if (Peek.Kind != TokenKind.Semicolon) return first;
        var list = new List<MetaNode> { first };
        while (Peek.Kind == TokenKind.Semicolon)
        {
            Take();
            if (Peek.Kind is TokenKind.End or TokenKind.RParen) break; // a trailing ';'
            list.Add(Assignment());
        }
        return list.Count == 1 ? first : new SequenceNode(list, first.Position);
    }

    private MetaNode Assignment()
    {
        var node = Binary(0);
        if (IsOp("="))
            throw new MetaExpressionException($"Only a variable can be assigned with '=' (at {Peek.Position + 1}); did you mean '=='?", Peek.Position);
        return node;
    }

    private static readonly string[][] Levels =
    [
        ["||"], ["&&"], ["|"], ["^"], ["&"], ["==", "!=", "#"], ["<", ">", "<=", ">="], ["<<", ">>"], ["+", "-"], ["*", "/", "%"],
    ];

    /// <summary>The level an assignment's value is read at: everything tighter than &amp;&amp;.</summary>
    private const int AssignedLevel = 2;

    private MetaNode Binary(int level)
    {
        if (level == Levels.Length) return Unary();
        var left = Binary(level + 1);
        if (level == AssignedLevel && left is VariableNode v && IsOp("="))
        {
            var eq = Take();
            left = new AssignNode(v, Binary(AssignedLevel), eq.Position);
        }
        while (Peek.Kind == TokenKind.Operator && Array.IndexOf(Levels[level], Peek.Text) >= 0)
        {
            var op = Take();
            var right = Binary(level + 1);
            left = op.Text switch
            {
                "&&" => new AndNode(left, right, op.Position),
                "||" => new OrNode(left, right, op.Position),
                _ => new BinaryNode(op.Text, left, right, op.Position),
            };
        }
        return left;
    }

    private MetaNode Unary()
    {
        if (Peek.Kind == TokenKind.Operator && Peek.Text is "-" or "+" or "~")
        {
            var op = Take();
            var operand = Unary();
            if (op.Text == "-" && operand is LiteralNode { Value: double d }) return new LiteralNode(-d, op.Position);
            return new UnaryNode(op.Text, operand, op.Position);
        }
        return Postfix(Primary());
    }

    private MetaNode Postfix(MetaNode node)
    {
        while (Peek.Kind == TokenKind.LBrace)
        {
            var brace = Take();
            MetaNode? from = null, to = null;
            bool slice = false;
            if (Peek.Kind != TokenKind.Colon) from = Assignment();
            if (Peek.Kind == TokenKind.Colon)
            {
                Take();
                slice = true;
                if (Peek.Kind != TokenKind.RBrace) to = Assignment();
            }
            Expect(TokenKind.RBrace, "'}'");
            if (!slice && from is null) throw new MetaExpressionException($"Empty index '{{}}' at {brace.Position + 1}", brace.Position);
            node = slice ? new SliceNode(node, from, to, brace.Position) : new IndexNode(node, from!, brace.Position);
        }
        return node;
    }

    private MetaNode Primary()
    {
        var t = Peek;
        switch (t.Kind)
        {
            case TokenKind.Number:
                Take();
                return new LiteralNode(t.Number, t.Position);
            case TokenKind.Text:
                Take();
                return new LiteralNode(t.Text, t.Position);
            case TokenKind.Function:
                Take();
                return new CallNode(t.Text, Arguments(), t.Position);
            case TokenKind.Variable:
                Take();
                if (Peek.Kind == TokenKind.LBracket)
                {
                    // $fn[args]: the variable whose name fn[args] gives.
                    var call = new CallNode(t.Text, Arguments(), t.Position);
                    return new VariableNode(t.Sigil, null, call, t.Position);
                }
                return new VariableNode(t.Sigil, t.Text, null, t.Position);
            case TokenKind.LParen:
            {
                Take();
                if (Peek.Kind == TokenKind.RParen) throw new MetaExpressionException($"Empty '()' at {t.Position + 1}", t.Position);
                var inner = Sequence();
                Expect(TokenKind.RParen, "')'");
                return inner;
            }
            case TokenKind.End:
                throw new MetaExpressionException("The expression ends where a value was expected", t.Position);
            default:
                throw new MetaExpressionException($"Expected a value at {t.Position + 1}, found {t}" + Hint(t), t.Position);
        }
    }

    private List<MetaNode> Arguments()
    {
        Expect(TokenKind.LBracket, "'['");
        var args = new List<MetaNode>();
        if (Peek.Kind == TokenKind.RBracket) { Take(); return args; }
        while (true)
        {
            args.Add(Sequence());
            if (Peek.Kind == TokenKind.Comma) { Take(); continue; }
            if (Peek.Kind == TokenKind.End) return args; // a ']' left off at the very end, as some metas have it
            Expect(TokenKind.RBracket, "',' or ']'");
            return args;
        }
    }
}
