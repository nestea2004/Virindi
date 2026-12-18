using AcClient.Core.Automation.FellowCommands;

namespace AcClient.Core.Automation.Options;

/// <summary>
/// LifeTank's chat commands (Commands.bas), typed as "/lt &lt;command&gt;": start, stop, pause,
/// resume, mode, type, rebuff, show, hud, stats, reset, coords, playerinfo, listadd, profile, ...
/// Commands other modules add come through <see cref="IMacroCommandHandler"/>. The UI fills in the
/// hooks it provides (window, HUD, profiles); output goes to <see cref="Print"/>.
/// </summary>
public sealed class MacroCommands
{
    private readonly BotEngine _engine;

    public MacroCommands(BotEngine engine, Action<string> print)
    {
        _engine = engine;
        Print = print;
        // A VirindiTank meta's "/lt ..." chat lines run here.
        if (engine.TryModule<VTank.Meta.MetaModule>() is { } meta) meta.LifeTankCommand = Run;
    }

    /// <summary>Where answers go (the chat window).</summary>
    public Action<string> Print { get; set; }

    /// <summary>"/lt show": toggles the LifeTank window.</summary>
    public Action? ToggleWindow { get; set; }

    /// <summary>"/lt hud": toggles the macro HUD.</summary>
    public Action? ToggleHud { get; set; }
    /// <summary>"/lt mini": toggles the mini remote.</summary>
    public Action? ToggleMini { get; set; }

    /// <summary>"/lt profile save|load|delete name" and "/lt profile list": the profile store, when there is one.</summary>
    public IProfileStore? Profiles { get; set; }

    /// <summary>Called after a command changed settings, so they are saved.</summary>
    public Action? SettingsChanged { get; set; }

    public const string Usage = "LifeTank Commands : /lt <cmd> [<arg1>, ... <argN>]  (/lt help)";

    /// <summary>Runs "/lt <paramref name="line"/>" (everything after "/lt ").</summary>
    public void Run(string line)
    {
        var args = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (args.Count == 0) { Help(); return; }
        string verb = args[0].ToLowerInvariant();
        args.RemoveAt(0);
        string rest = string.Join(' ', args);
        var ctx = _engine.Context;

        switch (verb)
        {
            case "start" or "on": _engine.Start(); Print(StateLine()); break;
            case "stop" or "off": _engine.Stop(); Print(StateLine()); break;
            case "pause": if (!_engine.Running) Print("The macro is not running."); else { _engine.Pause(); Print(StateLine()); } break;
            case "resume": if (!_engine.Paused) Print("The macro is not paused."); else { _engine.Resume(); Print(StateLine()); } break;
            case "toggle":
                if (_engine.Running) _engine.Stop(); else _engine.Start();
                Print(StateLine());
                break;
            case "state" or "status": Print(StateLine()); break;

            case "mode":
                if (args.Count == 0 || !Enum.TryParse<MacroMode>(args[0], true, out var mode))
                    Print($"Mode is {_engine.Macro.Mode}. Use: /lt mode normal|rebuff|survive");
                else { _engine.Macro.Mode = mode; Changed(); Print("Mode: " + mode); }
                break;
            case "type" or "combat":
                if (args.Count == 0 || !Enum.TryParse<CombatType>(args[0], true, out var type))
                    Print($"Combat type is {_engine.Macro.CombatType}. Use: /lt type melee|archer|caster");
                else { _engine.Macro.CombatType = type; Changed(); Print("Combat type: " + type); }
                break;

            case "rebuff" or "forcerebuff":
                if (_engine.Modules.OfType<IRebuffTimer>().FirstOrDefault() is { } buffer) { buffer.ForceRebuff(); Print("Forcing rebuff..."); }
                else if (!TryModules(ctx, verb, args)) Print("There is no buff module to rebuff with.");
                break;

            case "show" or "window": if (ToggleWindow is null) Print("No LifeTank window here."); else ToggleWindow(); break;
            case "hud":
                if (_engine.TryModule<OptionsModule>() is { } options && args.Count > 0 && args[0].ToLowerInvariant() is "on" or "off")
                { options.Settings.EnableHUD = args[0].Equals("on", StringComparison.OrdinalIgnoreCase); Changed(); }
                else if (ToggleHud is not null) ToggleHud();
                else if (_engine.TryModule<OptionsModule>() is { } o) { o.Settings.EnableHUD = !o.Settings.EnableHUD; Changed(); }
                break;

            case "mini" or "remote":
                if (_engine.TryModule<OptionsModule>() is { } opts && args.Count > 0 && args[0].ToLowerInvariant() is "on" or "off")
                { opts.Settings.EnableMiniRemote = args[0].Equals("on", StringComparison.OrdinalIgnoreCase); Changed(); }
                else if (ToggleMini is not null) ToggleMini();
                else if (_engine.TryModule<OptionsModule>() is { } om) { om.Settings.EnableMiniRemote = !om.Settings.EnableMiniRemote; Changed(); }
                break;

            case "stats" or "xp" or "showxp":
                if (_engine.TryModule<StatsModule>() is { } stats) foreach (var l in stats.Summary()) Print(l);
                break;
            case "reset" or "resetstats":
                _engine.TryModule<StatsModule>()?.Reset();
                Print("Stats reset.");
                break;

            case "coords" or "loc" or "location":
                if (ctx.Host.Player?.Position is { } p) Print($"Coords: {p}  - Dungeon: {(p.IsIndoors ? "yes" : "no")}");
                else Print("Not in the world.");
                break;
            case "playerinfo":
                Print("--- LifeTank Player Info ---");
                Print("Name: " + (ctx.Host.Player?.Name ?? "?"));
                Print($"GUID: {ctx.Host.PlayerGuid ?? 0} (0x{ctx.Host.PlayerGuid ?? 0:X8})");
                Print($"Level: {ctx.Host.SocialLevel}  Total xp: {MacroFormat.Xp(ctx.Host.SocialTotalXp)}");
                if (ctx.Host.SocialFellowship is { } f) Print($"Fellowship: {f.Name} ({f.Members.Count} members)");
                break;

            case "listadd":
                if (rest == "") Print("Need a name to add to list");
                else if (_engine.TryModule<FellowCommandModule>() is { } fellow) { Print($"Adding {rest} to Auto Fellow List"); fellow.List.Add(rest); }
                break;
            case "listremove":
                if (rest == "") Print("Need a name to remove from the list");
                else _engine.TryModule<FellowCommandModule>()?.List.Remove(rest, tell: false);
                break;
            case "list":
                Print("Auto-Fellow list: " + (_engine.TryModule<FellowCommandModule>()?.List.Describe() ?? "none"));
                break;
            case "fellow":
                if (ctx.Host.SocialFellowship is not { } fs) { Print("You are not in a fellowship."); break; }
                Print($"Fellowship {fs.Name}:");
                foreach (var m in fs.Members) Print((m.Guid == fs.Leader ? "Leader: " : "- ") + m.Name + $" (level {m.Level})");
                break;

            case "ar:" or "ar":
                if (_engine.TryModule<AutoResponseModule>() is { } ar)
                {
                    Print("Testing AR code with: " + rest);
                    Print(ar.Match(rest) is { } i
                        ? "Matches rule " + (i + 1) + ": " + AutoResponseModule.Expand(ar.Settings.Rules[i].Response, rest, ctx.Host.Player?.Name ?? "you")
                        : "No rule matches.");
                }
                break;

            case "profile" or "profiles": Profile(args); break;

            case "help" or "?": Help(); break;
            default:
                if (!TryModules(ctx, verb, args)) Print($"Unknown command /lt {verb}. Type /lt help for the list.");
                break;
        }
    }

    private bool TryModules(BotContext ctx, string verb, IReadOnlyList<string> args)
    {
        foreach (var handler in _engine.Modules.OfType<IMacroCommandHandler>())
        {
            try { if (handler.TryCommand(ctx, verb, args, Print)) return true; }
            catch (Exception e) { Print("Error: " + e.Message); return true; }
        }
        return false;
    }

    private void Profile(List<string> args)
    {
        if (Profiles is null) { Print("Profiles are not available here."); return; }
        string sub = args.Count > 0 ? args[0].ToLowerInvariant() : "list";
        string name = string.Join(' ', args.Skip(1));
        switch (sub)
        {
            case "list":
                var names = Profiles.List();
                Print(names.Count == 0 ? "No saved profiles." : "Profiles: " + string.Join(", ", names));
                break;
            case "save" when name != "":
                Print(Profiles.Save(name) ? $"Saved profile \"{name}\"." : $"Couldn't save profile \"{name}\".");
                break;
            case "load" when name != "":
                Print(Profiles.Load(name) ? $"Loaded profile \"{name}\"." : $"No profile named \"{name}\".");
                break;
            case "delete" when name != "":
                Print(Profiles.Delete(name) ? $"Deleted profile \"{name}\"." : $"No profile named \"{name}\".");
                break;
            default:
                Print("Use: /lt profile list | save name | load name | delete name");
                break;
        }
    }

    private string StateLine() =>
        "LifeTank: " + (!_engine.Running ? "Off" : _engine.Paused ? "Paused" : _engine.State.ToString())
        + $" ({_engine.Macro.Mode}, {_engine.Macro.CombatType})";

    private void Changed() => SettingsChanged?.Invoke();

    private void Help()
    {
        Print(Usage);
        foreach (var line in new[]
        {
            "- start | stop | pause | resume | toggle : run the macro",
            "- mode normal|rebuff|survive : how the macro runs",
            "- type melee|archer|caster : how the character fights",
            "- rebuff : rebuff now",
            "- show : show/hide the LifeTank window;  hud [on|off] : the macro HUD;  mini [on|off] : the mini remote",
            "- stats : time, kills, xp/hour;  reset : start the counters again",
            "- coords : current coords;  playerinfo : local player information",
            "- listadd <name> | listremove <name> | list : the Auto-Fellow list;  fellow : list the fellowship",
            "- ar: <text> : test the auto-responses",
            "- profile list|save|load|delete <name> : named profiles",
        }) Print(line);
        foreach (var handler in _engine.Modules.OfType<IMacroCommandHandler>())
            foreach (var line in handler.CommandHelp) Print("- " + line);
    }
}

/// <summary>Named profiles (LifeTank's profile manager): the whole macro's settings under a name.</summary>
public interface IProfileStore
{
    IReadOnlyList<string> List();
    bool Save(string name);
    bool Load(string name);
    bool Delete(string name);
}
