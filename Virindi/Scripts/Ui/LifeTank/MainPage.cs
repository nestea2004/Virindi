using AcClient.Core.Automation;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.Options;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's main page: how the macro runs, its panels on the screen, this session's counters, and
/// everything that stops it by itself (LifeTank's logout conditions). The game is never closed.
/// </summary>
public partial class MainPage : LifeTankPage
{
    public override string Title => "Main";
    public override int Order => 0;

    private SafetyModule Safety => Engine.Module<SafetyModule>();
    private SafetySettings S => Safety.Settings;
    private OptionsSettings Panels => Engine.Module<OptionsModule>().Settings;
    private StatsModule Stats => Engine.Module<StatsModule>();
    private Label _stats = null!, _reason = null!;
    private CheckBox _hud = null!, _mini = null!;

    private static readonly string[] StatNames =
        ["Time running", "Kills", "Deaths", "Xp earned", "Xp/hour", "Last 5 minutes", "Level", "Next level in", "Tapers used", "Platinum scarabs used", "Arrows used"];

    protected override void Build(Control content)
    {
        var (left, right) = BuffsUi.Columns(content);

        left.AddChild(MenuKit.Heading("Macro"));
        left.AddChild(BuffsUi.Choice("Mode", Enum.GetNames<MacroMode>(), (int)Engine.Macro.Mode, i => Engine.Macro.Mode = (MacroMode)i, Changed, 200));
        left.AddChild(BuffsUi.Choice("Combat type", Enum.GetNames<CombatType>(), (int)Engine.Macro.CombatType, i => Engine.Macro.CombatType = (CombatType)i, Changed, 200));

        left.AddChild(MenuKit.Heading("On the screen"));
        left.AddChild(_hud = Check("Macro HUD", Panels.EnableHUD, on => Panels.EnableHUD = on, "State, kills, xp/hour and the next rebuff (also \"/lt hud\")"));
        left.AddChild(_mini = Check("Mini remote", Panels.EnableMiniRemote, on => Panels.EnableMiniRemote = on,
            "Switches for on, buff, combat, navigate, loot and meta (also \"/lt mini\")"));
        var places = SocialPageKit.Row();
        places.AddChild(MenuKit.Button("Reset positions", () =>
        {
            Panels.MacroHudX = Panels.MacroHudY = Panels.MiniRemoteX = Panels.MiniRemoteY = -1;
            Changed();
        }, low: true));
        left.AddChild(places);

        left.AddChild(MenuKit.Heading("This session"));
        var table = SocialPageKit.Row(24);
        table.AddChild(MenuKit.Text(string.Join('\n', StatNames), MenuKit.Muted));
        table.AddChild(_stats = MenuKit.Text("", MenuKit.Ink));
        left.AddChild(table);
        var reset = SocialPageKit.Row();
        reset.AddChild(MenuKit.Button("Reset", () => { Stats.Reset(); Engine.TryModule<SupplyCounterModule>()?.Reset(); Refresh(); }, low: true));
        left.AddChild(reset);

        BuildStops(right);
        Refresh();
    }

    private void BuildStops(Control column)
    {
        column.AddChild(MenuKit.Heading("Stop the macro when..."));
        int deaths = Safety.DeathLimit(Engine.Macro), limit = Math.Max(1, deaths > 0 ? deaths : S.MaxDeaths);
        bool dying = deaths > 0;
        void Deaths() { Safety.SetDeathLimit(Engine.Macro, dying ? limit : 0); Changed(); }
        column.AddChild(SocialPageKit.CheckNumber("I have died", dying, on => { dying = on; Deaths(); },
            limit, 1, 100, v => { limit = (int)v; Deaths(); }, "time(s)"));

        var combat = Engine.Module<AcClient.Core.Automation.Combat.CombatModule>().Settings;
        column.AddChild(SocialPageKit.CheckNumber("Fewer than", S.LogoutOnArrows || combat.StopOnNoArrows,
            on => { S.LogoutOnArrows = combat.StopOnNoArrows = on; Changed(); },
            S.LogoutOnArrows || !combat.StopOnNoArrows ? S.MinArrows : 1, 1, 100000, v => { S.MinArrows = (int)v; Changed(); }, "arrows (archers)"));

        var comps = SocialPageKit.CheckNumber("Fewer than", S.LogoutOnTapers, on => { S.LogoutOnTapers = on; Changed(); },
            S.MinComponents, 0, 100000, v => { S.MinComponents = (int)v; Changed(); });
        var component = MenuKit.Field("Prismatic Taper", 40);
        component.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        component.Text = S.ComponentName;
        component.FocusExited += () => { S.ComponentName = component.Text.Trim(); Changed(); };
        component.TextSubmitted += _ => { S.ComponentName = component.Text.Trim(); Changed(); };
        comps.AddChild(component);
        column.AddChild(comps);

        column.AddChild(SocialPageKit.CheckNumber("Fewer than", S.LogoutOnPyreals, on => { S.LogoutOnPyreals = on; Changed(); },
            S.MinPyreals, 0, 10000000, v => { S.MinPyreals = (int)v; Changed(); }, "pyreals carried"));
        column.AddChild(SocialPageKit.CheckNumber("It has run for", S.LogoutOnTime, on => { S.LogoutOnTime = on; Changed(); },
            S.MaxHours, 0, 240, v => { S.MaxHours = v; Changed(); }, "hours"));
        var healing = Engine.Module<AcClient.Core.Automation.Buffs.HealingModule>().Settings;
        column.AddChild(Check("I'm out of healing kits", S.LogoutOnKits || healing.StopOnNoKits, on => S.LogoutOnKits = healing.StopOnNoKits = on,
            "None of the kits listed on the Vitals page is carried"));

        column.AddChild(MenuKit.Heading("Then"));
        column.AddChild(Check("Log out to character select", S.LogOut, on => S.LogOut = on, "The game itself stays open. Off: the macro only stops."));
        var spell = SocialPageKit.CheckNumber("Cast a spell first, id", S.LogoutCastSpell, on => { S.LogoutCastSpell = on; Changed(); },
            S.LogoutSpellId, 0, 100000, v => { S.LogoutSpellId = (uint)v; Changed(); });
        foreach (var part in spell.GetChildren().OfType<Control>())
            part.TooltipText = "1635 Lifestone Recall, 2645 Portal Recall. Cast before logging out, except when you died.";
        column.AddChild(spell);
        column.AddChild(_reason = MenuKit.Text("", MenuKit.Warning));
        _reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    public override void Refresh()
    {
        _hud.SetPressedNoSignal(Panels.EnableHUD); // "/lt hud" and "/lt mini" flip them too
        _mini.SetPressedNoSignal(Panels.EnableMiniRemote);
        var s = Stats;
        var used = Engine.TryModule<SupplyCounterModule>();
        static string Used(int n, double hour) => $"{n} ({hour:0}/hour)";
        _stats.Text = string.Join('\n', MacroFormat.Time(s.TimeRunning), s.Kills, s.Deaths, MacroFormat.Xp(s.XpEarned), MacroFormat.Xp(s.XpPerHour),
            MacroFormat.Xp(s.FiveMinXpPerHour) + "/hour", s.Level > 0 ? s.Level : "?", s.TimeUntilLevel is { } t ? MacroFormat.Time(t) : "Unknown",
            Used(used?.TapersCount ?? 0, used?.TapersHour ?? 0), Used(used?.PlatsCount ?? 0, used?.PlatsHour ?? 0), Used(used?.ArrowsCount ?? 0, used?.ArrowsHour ?? 0));
        _reason.Text = Safety.LastReason is { } r ? "Last stopped: " + r : "";
    }
}
