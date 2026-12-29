using AcClient.Core.Automation.VTank.Expressions;

namespace AcClient.Core.Tests.Automation.VTank.Expressions;

/// <summary>The language itself: reading, precedence, text, variables, indexing, errors.</summary>
public class ExpressionLanguageTests
{
    private readonly MetaExpressionEngine _engine = new();
    private readonly List<string> _log = new();

    public ExpressionLanguageTests() => _engine.Log = _log.Add;

    private object Eval(string e)
    {
        Assert.True(_engine.TryEvaluate(e, out var v, out var error), error);
        return v;
    }

    private double Num(string e) => Assert.IsType<double>(Eval(e));
    private string Text(string e) => Assert.IsType<string>(Eval(e));

    private string Error(string e)
    {
        Assert.False(_engine.TryEvaluate(e, out _, out var error), "expected an error from: " + e);
        return error!;
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1.5", 1.5)]
    [InlineData(".5", 0.5)]
    [InlineData("0x1F", 31)]
    [InlineData("0xff", 255)]
    [InlineData("-3", -3)]
    [InlineData("--3", 3)]
    [InlineData("+4", 4)]
    [InlineData("  7  ", 7)]
    public void Numbers(string e, double expected) => Assert.Equal(expected, Num(e));

    [Theory]
    [InlineData("1+2*3", 7)]
    [InlineData("(1+2)*3", 9)]
    [InlineData("10-4-3", 3)]
    [InlineData("2*3%4", 2)]
    [InlineData("12/4/3", 1)]
    [InlineData("-2*-3", 6)]
    [InlineData("1+2==3", 1)]
    [InlineData("3==1+2", 1)]
    [InlineData("1<2==1", 1)]
    [InlineData("1<<2+1", 8)]
    [InlineData("1+1<<2", 8)]
    [InlineData("6&3", 2)]
    [InlineData("6|3", 7)]
    [InlineData("6^3", 5)]
    [InlineData("~0", -1)]
    [InlineData("1|2&0", 1)]
    [InlineData("1^1|1", 1)]
    [InlineData("4|1==1", 5)]
    [InlineData("0||1&&0", 0)]
    [InlineData("1||0&&0", 1)]
    [InlineData("1==1&&2==2", 1)]
    [InlineData("1==2||2==2", 1)]
    [InlineData("1<2&&2<3", 1)]
    [InlineData("3>=3", 1)]
    [InlineData("3<=2", 0)]
    [InlineData("3!=2", 1)]
    [InlineData("7%3", 1)]
    [InlineData("256>>4", 16)]
    [InlineData("getcharvital_base_missing==0||1", 1)]
    public void Precedence_is_C_like(string e, double expected) => Assert.Equal(expected, Num(e));

    [Fact]
    public void Statements_give_the_last_value()
    {
        Assert.Equal(3.0, Num("1;2;3"));
        Assert.Equal(2.0, Num("$a=1;$b=$a+1;$b"));
        Assert.Equal(1.0, Num("1;"));
    }

    [Fact]
    public void Bare_words_are_text()
    {
        Assert.Equal("hello world", Text("hello world"));
        Assert.Equal("Drudge Ravener", Text("cstr[Drudge Ravener]"));
        Assert.Equal("Mid-Stakes Gambling Token", Text("cstr[Mid-Stakes Gambling Token]"));
        Assert.Equal("2nd floor", Text("2nd floor"));
        Assert.Equal("gearknight_0513", Text("cstr[gearknight_0513]"));
        Assert.Equal("Aerbax's Citadel", Text("Aerbax's Citadel"));
        Assert.Equal("RidgeExpert", Text("cstr[ RidgeExpert ]"));
    }

    [Fact]
    public void Backslash_escapes_any_character()
    {
        Assert.Equal("/vt nav load x", Text(@"\/vt nav load x"));
        Assert.Equal("a,b", Text(@"cstr[a\,b]"));
        Assert.Equal("I'm sorry, really!", Text(@"I\'m sorry\, really\!"));
        Assert.Equal("[1]", Text(@"\[1\]"));
        Assert.Equal("a b", Text(@"a\ b"));
    }

    [Fact]
    public void Backticks_take_everything_and_keep_backslashes()
    {
        Assert.Equal("/vt nav load ", Text("`/vt nav load `"));
        Assert.Equal("a,b;c[d]", Text("`a,b;c[d]`"));
        Assert.Equal(@"\d+", Text(@"`\d+`"));
        Assert.Equal("tick`s", Text(@"`tick\`s`"));
        Assert.Equal("", Text("``"));
        Assert.Contains("not closed", Error("`abc"));
    }

    [Fact]
    public void Trailing_spaces_are_kept_only_before_a_plus()
    {
        _engine.Variables.Memory.Set("route", "Hunt");
        Assert.Equal("/vt nav load Hunt", Text(@"\/vt nav load +$route"));
        Assert.Equal(1.0, Num("$x=fw;$x==fw "));
        _engine.Variables.Memory.Set("name", "Bob");
        Assert.Equal("/t Bob, hi there", Text(@"\/t +$name+, hi there"));
    }

    [Fact]
    public void Text_and_numbers_add_as_text()
    {
        Assert.Equal("ab", Text("a+b"));
        Assert.Equal("x1", Text("x+1"));
        Assert.Equal("1x", Text("1+x"));
        Assert.Equal("Minutes 2", Text(@"Minutes\ +2"));
        Assert.Equal("1.5", Text("cstr[1.5]"));
        Assert.Equal(3.0, Num("1+2"));
    }

    [Fact]
    public void Equality_follows_VTank()
    {
        Assert.Equal(1.0, Num("abc==ABC"));
        Assert.Equal(1.0, Num("`4`==4"));
        Assert.Equal(1.0, Num("4==`4.0`"));
        Assert.Equal(0.0, Num("abc==0"));
        Assert.Equal(1.0, Num("abc!=0"));
        Assert.Equal(1.0, Num("getvar[never]==0"));
        Assert.Equal(1.0, Num("true==1"));
    }

    [Fact]
    public void Regex_match_ignores_case()
    {
        Assert.Equal(1.0, Num("Drudge Ravener#drudge"));
        Assert.Equal(1.0, Num("`Bottle of Water`#`^bottle\\s+of`"));
        Assert.Equal(0.0, Num("Drudge#`^rav`"));
        Assert.Equal(1.0, Num("setvar[action,buff];getvar[action]#buff"));
        Assert.Contains("regular expression", Error("abc#`(`"));
    }

    [Fact]
    public void Truth_follows_the_documented_rules()
    {
        Assert.True(_engine.IsTrue(1.0));
        Assert.True(_engine.IsTrue(-2.5));
        Assert.False(_engine.IsTrue(0.0));
        Assert.False(_engine.IsTrue(double.NaN));
        Assert.False(_engine.IsTrue(""));
        Assert.False(_engine.IsTrue("0"));
        Assert.False(_engine.IsTrue("false"));
        Assert.True(_engine.IsTrue("True"));
        Assert.True(_engine.IsTrue("anything"));
        Assert.True(_engine.IsTrue(new MetaList()));
        Assert.True(_engine.IsTrue(new MetaObject(5)));
        Assert.False(_engine.IsTrue(null!));
        Assert.Equal(1.0, Num("istrue[yes]"));
        Assert.Equal(1.0, Num("isfalse[0]"));
    }

    [Fact]
    public void And_and_or_stop_early()
    {
        Assert.Equal(0.0, Num("0&&setvar[x,1]"));
        Assert.Equal(0.0, Num("getvar[x]"));
        Assert.Equal(1.0, Num("1||setvar[y,1]"));
        Assert.Equal(0.0, Num("testvar[y]"));
        Assert.Equal(1.0, Num("(actiontryuseitem_missing_is_never_called==1) || 1"));
    }

    [Fact]
    public void Variables_of_three_kinds()
    {
        Assert.Equal(5.0, Num("$a=5"));
        Assert.Equal(5.0, Num("getvar[A]"));
        Assert.Equal(6.0, Num("@b=6;getpvar[b]"));
        Assert.Equal(7.0, Num("&c=7;getgvar[c]"));
        Assert.Equal(0.0, Num("$b"));
        Assert.Equal(1.0, Num("&ParadoxDone=1;&QuidioxDone=1;&ParadoxDone==1&&&QuidioxDone==1"));
        Assert.Equal(2.0, Num("$x=$y=2;$x"));
        Assert.Equal("Glendon Wood", Text("$qb_section=`Glendon Wood`;$qb_section"));
    }

    [Fact]
    public void Assignment_binds_tighter_than_and_or()
    {
        Assert.Equal(1.0, Num("$LordRank=1&&$MasterRank=1"));
        Assert.Equal(1.0, Num("$LordRank==1&&$MasterRank==1"));
        Assert.Equal(5.0, Num("$x=2+3"));
        Assert.Equal(1.0, Num("$f=0||1"));
        Assert.Equal(0.0, Num("$f"));
        Assert.Equal(7.0, Num("$g=3|4;$g"));
        Assert.Equal(1.0, Num("$h=(0||1);$h"));
        Assert.Contains("did you mean '=='", Error("getvar[x]=7"));
    }

    [Fact]
    public void Computed_variable_names()
    {
        _engine.Variables.Memory.Set("which", "target");
        _engine.Variables.Memory.Set("target", "Drudge");
        Assert.Equal("Drudge", Text("$getvar[which]"));
        Assert.Equal("Drudge", Text("getvar[getvar[which]]"));
    }

    [Fact]
    public void Variable_functions()
    {
        Assert.Equal(0.0, Num("testvar[q]"));
        Assert.Equal(0.0, Num("touchvar[q]"));
        Assert.Equal(1.0, Num("touchvar[q]"));
        Assert.Equal(1.0, Num("testvar[q]"));
        Assert.Equal(1.0, Num("clearvar[q]"));
        Assert.Equal(0.0, Num("clearvar[q]"));
        Num("setpvar[a,1];setpvar[b,2];clearallpvars[]");
        Assert.Equal(0.0, Num("testpvar[a]||testpvar[b]"));
        Assert.Equal(1.0, Num("setgvar[AerbaxPhase,`4`];getgvar[AerbaxPhase]==4"));
    }

    [Fact]
    public void Indexing_and_slices()
    {
        Assert.Equal("b", Text("listcreate[a,b,c]{1}"));
        Assert.Equal("c", Text("listcreate[a,b,c]{-1}"));
        Assert.Equal("Essence", Text("`Verdant Essence`{-7:}"));
        Assert.Equal("Verdant", Text("`Verdant Essence`{:7}"));
        Assert.Equal("erd", Text("`Verdant`{1:4}"));
        Assert.Equal("V", Text("`Verdant`{0}"));
        Assert.Equal(2.0, Num("listcount[listcreate[a,b,c,d]{1:3}]"));
        Assert.Equal(9.0, Num("dictcreate[x,9]{x}"));
        Assert.Equal(1.0, Num("$l=listcreate[1,2];$l{0}"));
        Assert.Equal("", Text("`abc`{5:}"));
        Assert.Contains("outside the list", Error("listcreate[a]{3}"));
        Assert.Contains("no key", Error("dictcreate[]{x}"));
    }

    [Fact]
    public void Errors_are_clear_and_do_not_throw()
    {
        Assert.Contains("Unknown function nosuch[]", Error("nosuch[]"));
        Assert.Contains("']' with no '['", Error("cstr[a]]+1"));
        Assert.Equal("a", Text("cstr[a]]"));                 // stray ']'s at the very end are let go
        Assert.Equal("x Seconds", Text(@"x+\ Seconds]"));
        Assert.Equal("a", Text("cstr[a"));                   // and so is one left off there
        Assert.Contains("Expected", Error("(1+2"));
        Assert.Contains("must be a number", Error("abc-1"));
        Assert.Contains("Division by zero", Error("1/0"));
        Assert.Contains("takes 2 arguments", Error("setvar[a]"));
        Assert.Contains("must be a world object", Error("wobjectgetname[0]"));
        Assert.Contains("did you mean '=='", Error("1=1"));
        Assert.Contains("Unexpected character", Error("1 $ 2"));
        Assert.Contains("needs the game", Error("getplayercoordinates[]"));

        Assert.Equal(0.0, _engine.Evaluate("nosuch[]"));
        Assert.NotNull(_engine.LastError);
        Assert.Single(_log);
        _engine.Evaluate("nosuch[]");
        Assert.Single(_log); // the same mistake is logged once
        Assert.Equal(1.0, _engine.Evaluate("1"));
        Assert.Null(_engine.LastError);
    }

    [Fact]
    public void Empty_expressions_are_zero()
    {
        Assert.Equal(0.0, Num(""));
        Assert.Equal(0.0, Num("   "));
    }

    [Fact]
    public void Function_names_ignore_case_and_need_brackets()
    {
        Assert.Equal(3.0, Num("ABS[-3]"));
        Assert.Equal("abs", Text("abs"));
    }

    [Fact]
    public void Parse_lists_the_functions_used()
    {
        var node = MetaExpressionEngine.Parse("setvar[a, getvar[b]+abs[-1]] && listcount[$l{0:1}]");
        Assert.Equal(["setvar", "getvar", "abs", "listcount"], node.Functions.ToArray());
    }

    [Fact]
    public void Nested_runs_are_limited()
    {
        Assert.Contains("deep", Error("setvar[r,`exec[getvar[r]]`];exec[getvar[r]]"));
    }
}
