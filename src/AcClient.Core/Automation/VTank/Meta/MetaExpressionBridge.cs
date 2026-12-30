using AcClient.Core.Automation.VTank.Expressions;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>
/// Plugs the expression engine (VTank's language with UtilityBelt's functions) into the meta
/// runner: the game through <see cref="BotHostMetaWorld"/>, the meta's state and VTank options
/// through <see cref="IMetaControl"/>, and kept variables (<c>@name</c> per character,
/// <c>&amp;name</c> per server) in JSON files under the user's application data folder.
/// The engine is made once the character is known, and again for another character.
/// </summary>
public sealed class MetaExpressionBridge : IMetaExpressions, IMetaVariables, IMetaExpressionHost, IMetaControl
{
    /// <summary>Where kept variables go (…\AppData\Roaming\Virindi).</summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Virindi");

    private BotContext? _ctx;
    private MetaModule? _meta;
    private MetaExpressionEngine? _engine;
    private string _for = "";

    public void Attach(BotContext ctx, MetaModule meta)
    {
        _ctx = ctx;
        _meta = meta;
    }

    /// <summary>The engine for the character logged in (one without kept variables before login).</summary>
    public MetaExpressionEngine Engine
    {
        get
        {
            string who = _ctx is null ? "" : $"{_ctx.Host.ExprWorldName}/{_ctx.Host.Sheet.Name}";
            if (_engine is not null && who == _for) return _engine;
            _for = who;
            MetaVariables variables;
            if (_ctx is { } ctx && ctx.Host.Sheet.Name is { Length: > 0 } name)
            {
                string server = ctx.Host.ExprWorldName is { Length: > 0 } s ? s : "server";
                variables = new MetaVariables(JsonFileMetaVariableStore.ForCharacter(Folder, server, name), JsonFileMetaVariableStore.ForServer(Folder, server));
            }
            else variables = new MetaVariables();
            var world = _ctx is null ? null : new BotHostMetaWorld(_ctx.Host);
            _engine = new MetaExpressionEngine(world, variables, this, line => _ctx?.Engine.Log("Meta", line, BotLogLevel.Warning));
            return _engine;
        }
    }

    public object Evaluate(string expression) => Engine.Evaluate(expression);
    public bool IsTrue(object value) => Engine.IsTrue(value);
    public void SetVariable(string name, object value) => Engine.Variables.Memory.Set(name, value);

    /// <summary>Runs <c>delayexec</c> work that is due (the meta module calls this every pass).</summary>
    public void Tick() => _engine?.Tick();

    // IMetaControl: the meta runner's state and VTank options, for vtgetmetastate and friends.
    public bool LegacyQuestStatus => _meta?.Settings.LegacyQuestStatus ?? false;
    public string MetaState => _meta?.CurrentState ?? "";
    public MetaViews? Views => _meta?.Views;
    public bool GiveProfile(string profile, string target) => _ctx is not null && _meta?.GiveProfile(_ctx, profile, target) == true;
    public IReadOnlyList<string> OtherClients => _meta?.Link?.Others() ?? [];

    public bool SetMetaState(string state)
    {
        if (_meta?.Meta is not { } meta || !meta.States.Contains(state, StringComparer.OrdinalIgnoreCase)) return false;
        _meta.SetState(state, "vtsetmetastate");
        return true;
    }

    public string? GetUbOption(string name) => _meta?.GetUbOption(name);
    public bool SetUbOption(string name, string value) => _ctx is not null && _meta?.SetUbOption(_ctx, name, value) == true;

    public string? GetSetting(string name) => _ctx is null || _meta is null ? null : _meta.GetOption(_ctx, name);

    public bool SetSetting(string name, string value)
    {
        if (_ctx is null || _meta is null) return false;
        return _meta.SetOption(_ctx, name, value);
    }
}
