namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>
/// The expression language metas use (VirindiTank's and UtilityBelt's: <c>getvar[x]==1</c>,
/// <c>setvar[n,1]</c>, ...). Supplied by the expression engine; the meta runner only asks it to
/// evaluate text and whether a result counts as true.
/// <para>
/// <see cref="MetaModule"/> picks up, by reflection, the first concrete class in this assembly
/// that implements this interface and has a parameterless constructor (or is given one through
/// <see cref="MetaModule.Expressions"/>). With none, expression conditions are false and
/// expression actions are skipped, each logged once.
/// </para>
/// </summary>
public interface IMetaExpressions
{
    /// <summary>Evaluates <paramref name="expression"/> and returns its value (a number, text, a list, ...).</summary>
    object Evaluate(string expression);

    /// <summary>Whether a value <see cref="Evaluate"/> returned counts as true (VTank: a non-zero number, "true", ...).</summary>
    bool IsTrue(object value);
}

/// <summary>
/// Optional, for an expression engine with variables: the meta runner sets
/// <c>capturegroup_&lt;name&gt;</c> after a Chat Message Capture, and the variable named by
/// Get VT Option. Without it the runner evaluates <c>setvar[name,`value`]</c> instead.
/// </summary>
public interface IMetaVariables
{
    void SetVariable(string name, object value);
}

/// <summary>Optional: the expression engine wants the game (character, objects, chat) and the meta it serves.</summary>
public interface IMetaExpressionHost
{
    void Attach(BotContext ctx, MetaModule meta);
}
