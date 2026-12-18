using System.Globalization;
using System.Text;

namespace AcClient.Core.Automation.VTank.Expressions;

internal enum TokenKind
{
    Number, Text, Function, Variable, Operator,
    LBracket, RBracket, LBrace, RBrace, LParen, RParen, Comma, Colon, Semicolon, End,
}

internal readonly record struct Token(TokenKind Kind, string Text, int Position, double Number = 0, char Sigil = '\0')
{
    public override string ToString() => Kind switch
    {
        TokenKind.End => "the end",
        TokenKind.Text => "text \"" + Text + "\"",
        TokenKind.Function => Text + "[",
        TokenKind.Variable => Sigil + Text,
        _ => "'" + Text + "'",
    };
}

/// <summary>
/// Splits an expression into tokens, with VTank/UtilityBelt's reading of text:
/// <list type="bullet">
/// <item>A name followed at once by '[' is a function call: <c>getvar[x]</c>, <c>getplayer[]</c>.</item>
/// <item>Other words are text without quotes: letters, digits, '_', spaces, and the punctuation
/// <c>' . ? " !</c> (a '!' not followed by '='), '-' between two letters (<c>Mid-Stakes</c>), and ','
/// outside any brackets (chat lines like <c>\/t +$name+, hello</c>). Spaces at the end of such text are
/// dropped unless a '+' follows (<c>\/vt nav load +$route</c> keeps its space).</item>
/// <item>A backslash makes the next character part of the text, whatever it is: <c>\/vt</c>, <c>\,</c>.</item>
/// <item>Backtick strings take everything up to the closing backtick; inside them only <c>\`</c> and
/// <c>\\</c> are escapes, so regular expressions keep their backslashes.</item>
/// <item>Numbers: <c>12</c>, <c>1.5</c>, <c>.5</c>, <c>0x1F</c>. Digits run straight into letters
/// (<c>2nd</c>) are text.</item>
/// <item><c>$name</c>, <c>@name</c> and <c>&amp;name</c> are variables (memory, per character, per server);
/// '&amp;' right after a value is the bitwise operator instead (<c>&amp;a==1&amp;&amp;&amp;b==1</c>).</item>
/// </list>
/// </summary>
internal sealed class MetaLexer
{
    private readonly string _s;
    private int _p;
    private int _depth;
    private bool _afterValue;

    public MetaLexer(string source) => _s = source;

    public static List<Token> Tokenize(string source)
    {
        var lexer = new MetaLexer(source);
        var list = new List<Token>();
        Token t;
        do { t = lexer.Next(); list.Add(t); } while (t.Kind != TokenKind.End);
        return list;
    }

    private Token Next()
    {
        while (_p < _s.Length && char.IsWhiteSpace(_s[_p])) _p++;
        int start = _p;
        if (_p >= _s.Length) return new Token(TokenKind.End, "", start);
        var t = Read(start);
        _afterValue = t.Kind is TokenKind.Number or TokenKind.Text or TokenKind.Variable or TokenKind.RBracket or TokenKind.RBrace or TokenKind.RParen;
        return t;
    }

    private Token Read(int start)
    {
        char c = _s[_p];
        switch (c)
        {
            case '[': _p++; _depth++; return new Token(TokenKind.LBracket, "[", start);
            case ']': _p++; _depth = Math.Max(0, _depth - 1); return new Token(TokenKind.RBracket, "]", start);
            case '{': _p++; _depth++; return new Token(TokenKind.LBrace, "{", start);
            case '}': _p++; _depth = Math.Max(0, _depth - 1); return new Token(TokenKind.RBrace, "}", start);
            case '(': _p++; _depth++; return new Token(TokenKind.LParen, "(", start);
            case ')': _p++; _depth = Math.Max(0, _depth - 1); return new Token(TokenKind.RParen, ")", start);
            case ';': _p++; return new Token(TokenKind.Semicolon, ";", start);
            case ':': _p++; return new Token(TokenKind.Colon, ":", start);
            case ',' when _depth > 0: _p++; return new Token(TokenKind.Comma, ",", start);
            case '`': return Backtick(start);
            case '$' or '@' when IsNameChar(Peek(1)): return Variable(start);
            case '&' when !_afterValue && IsNameChar(Peek(1)): return Variable(start);
        }
        if (char.IsDigit(c) || (c == '.' && char.IsDigit(Peek(1)))) return NumberOrText(start);
        if (IsTextStart(c)) return Word(start);
        return Operator(start);
    }

    private char Peek(int ahead) => _p + ahead < _s.Length ? _s[_p + ahead] : '\0';

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private bool IsTextStart(char c) =>
        char.IsLetter(c) || c is '_' or '\\' or '\'' or '"' or '?' || (c == ',' && _depth == 0) || (c == '!' && Peek(1) != '=');

    private Token Variable(int start)
    {
        char sigil = _s[_p++];
        int nameStart = _p;
        while (_p < _s.Length && IsNameChar(_s[_p])) _p++;
        return new Token(TokenKind.Variable, _s[nameStart.._p], start, Sigil: sigil);
    }

    private Token Backtick(int start)
    {
        _p++;
        var sb = new StringBuilder();
        while (true)
        {
            if (_p >= _s.Length) throw new MetaExpressionException("A backtick string is not closed (missing `)", start);
            char c = _s[_p++];
            if (c == '`') break;
            if (c == '\\' && _p < _s.Length && _s[_p] is '`' or '\\') { sb.Append(_s[_p++]); continue; }
            sb.Append(c);
        }
        if (_p < _s.Length && (IsNameChar(_s[_p]) || _s[_p] is '\\' or '`'))
        {
            // `al`-`Jurma`, `x`y: text run together is one piece of text.
            var rest = Word(_p, continuing: true);
            return new Token(TokenKind.Text, sb + rest.Text, start);
        }
        return new Token(TokenKind.Text, sb.ToString(), start);
    }

    private Token NumberOrText(int start)
    {
        if (_s[_p] == '0' && Peek(1) is 'x' or 'X' && Uri.IsHexDigit(Peek(2)))
        {
            _p += 2;
            int hs = _p;
            while (_p < _s.Length && Uri.IsHexDigit(_s[_p])) _p++;
            if (!(_p < _s.Length && IsNameChar(_s[_p])))
                return new Token(TokenKind.Number, _s[start.._p], start, long.Parse(_s.AsSpan(hs, _p - hs), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            _p = start;
            return Word(start);
        }
        while (_p < _s.Length && char.IsDigit(_s[_p])) _p++;
        if (_p < _s.Length && _s[_p] == '.' && char.IsDigit(Peek(1)))
        {
            _p++;
            while (_p < _s.Length && char.IsDigit(_s[_p])) _p++;
        }
        int after = _p;
        while (after < _s.Length && _s[after] is ' ' or '\t') after++;
        if (after < _s.Length && (char.IsLetter(_s[after]) || _s[after] == '_' || (after == _p && _s[after] == '\\')))
        {
            _p = start; // "2nd", "4 Corners timer": text
            return Word(start);
        }
        return new Token(TokenKind.Number, _s[start.._p], start, double.Parse(_s.AsSpan(start, _p - start), NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    private Token Word(int start, bool continuing = false)
    {
        // A function: a plain name with '[' right after it.
        if (!continuing && (char.IsLetter(_s[_p]) || _s[_p] == '_'))
        {
            int e = _p;
            while (e < _s.Length && IsNameChar(_s[e])) e++;
            if (e < _s.Length && _s[e] == '[')
            {
                var name = _s[_p..e];
                _p = e;
                return new Token(TokenKind.Function, name, start);
            }
        }
        var sb = new StringBuilder();
        int keep = 0; // length of sb without trailing unescaped spaces
        while (_p < _s.Length)
        {
            char c = _s[_p];
            if (c == '\\')
            {
                if (_p + 1 >= _s.Length) throw new MetaExpressionException("A '\\' at the end has nothing to escape", _p);
                sb.Append(_s[_p + 1]);
                _p += 2;
                keep = sb.Length;
                continue;
            }
            if (c == '`')
            {
                sb.Append(Backtick(_p).Text);
                keep = sb.Length;
                continue;
            }
            bool take = IsNameChar(c) || c is ' ' or '\t' or '\'' or '"' or '?' or '.' || (char.IsControl(c) && c is not ('\r' or '\n'))
                || (c == '!' && Peek(1) != '=')
                || (c == ',' && _depth == 0)
                || (c == '-' && sb.Length > 0 && char.IsLetter(sb[^1]) && char.IsLetter(Peek(1)));
            if (!take) break;
            sb.Append(c);
            _p++;
            if (c is not (' ' or '\t')) keep = sb.Length;
        }
        if (keep < sb.Length)
        {
            int q = _p;
            while (q < _s.Length && char.IsWhiteSpace(_s[q])) q++;
            bool plusFollows = q < _s.Length && _s[q] == '+';
            if (!plusFollows) sb.Length = keep;
        }
        return new Token(TokenKind.Text, sb.ToString(), start);
    }

    private static readonly string[] Operators =
        ["==", "!=", "<=", ">=", "<<", ">>", "&&", "||", "<", ">", "+", "-", "*", "/", "%", "#", "~", "&", "|", "^", "="];

    private Token Operator(int start)
    {
        foreach (var op in Operators)
        {
            if (string.CompareOrdinal(_s, _p, op, 0, op.Length) == 0)
            {
                _p += op.Length;
                return new Token(TokenKind.Operator, op, start);
            }
        }
        throw new MetaExpressionException($"Unexpected character '{_s[_p]}' (escape it with a backslash, or put the text in `backticks`)", start);
    }
}
