using AcClient.Core.Automation.VTank.Expressions;

namespace AcClient.Core.Tests.Automation.VTank.Expressions;

/// <summary>Lines the real VTank rejects without UtilityBelt's engine; Virindi's must take them.</summary>
public class UserReportedExpressionTests
{
    [Theory]
    [InlineData("vitae[]>10")]
    [InlineData("getqueststatus[`stipendtimer_0812`]==1")]
    [InlineData("$Nalicana==0")]
    [InlineData("$Nalicana==1")]
    public void Parses(string expression) => Assert.True(MetaExpressionEngine.TryParse(expression, out _, out var error), error);

    [Fact]
    public void An_unset_variable_is_zero()
    {
        var engine = new MetaExpressionEngine();
        Assert.True(engine.IsTrue(engine.Evaluate("$Nalicana==0")));
        Assert.False(engine.IsTrue(engine.Evaluate("$Nalicana==1")));
        engine.Evaluate("setvar[Nalicana,1]");
        Assert.True(engine.IsTrue(engine.Evaluate("$Nalicana==1")));
        Assert.Null(engine.LastError);
    }
}
