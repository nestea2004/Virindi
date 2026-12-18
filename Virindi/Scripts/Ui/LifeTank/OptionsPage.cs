using AcClient.Core.Automation.Options;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's Options tab: the macro HUD, the counters, and the safety stops (LifeTank's logout
/// conditions: low on components, pyreals, arrows or kits, deaths, time), which stop the macro
/// and can log out to character select. The game is never closed.
/// </summary>
public partial class OptionsPage : LifeTankPage
{
    public override string Title => "Options";
    public override int Order => 80;

    private OptionsModule Opts => Engine.Module<OptionsModule>();
    private SafetyModule Safety => Engine.Module<SafetyModule>();
    private StatsModule Stats => Engine.Module<StatsModule>();
    private SafetySettings S => Safety.Settings;

    private Label _stats = null!, _reason = null!;

    protected override void Build(Control content)
    {
        var column = SocialPageKit.Column(content);

        column.AddChild(MenuKit.Heading("Macro HUD"));
        // One switch a line (side by side they ran past the window's edge), the reset beside the first.
        var hud = SocialPageKit.Row();
        var showHud = MenuKit.Check("Show the macro HUD (state, kills, xp/hour, next rebuff)", Opts.Settings.EnableHUD, on => { Opts.Settings.EnableHUD = on; Changed(); });
        showHud.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        hud.AddChild(showHud);
        var resetPlaces = MenuKit.Button("Reset positions", () =>
        {
            Opts.Settings.MacroHudX = Opts.Settings.MacroHudY = -1;
            Opts.Settings.MiniRemoteX = Opts.Settings.MiniRemoteY = -1;
            Changed();
        }, low: true);
        resetPlaces.TooltipText = "Put the macro HUD and the mini remote back where they start";
        hud.AddChild(resetPlaces);
        column.AddChild(hud);
        column.AddChild(MenuKit.Check("Show the mini remote (switches for on, buff, combat, navigate, loot, meta)", Opts.Settings.EnableMiniRemote, on => { Opts.Settings.EnableMiniRemote = on; Changed(); }));

        column.AddChild(MenuKit.Heading("Stats"));
        var stats = SocialPageKit.Row();
        stats.AddChild(_stats = MenuKit.Text("", MenuKit.Ink));
        _stats.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var reset = MenuKit.Button("Reset stats", () => { Stats.Reset(); Refresh(); }, low: true);
        reset.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        stats.AddChild(reset);
        column.AddChild(stats);

        column.AddChild(MenuKit.Heading("Stop the macro when..."));
        column.AddChild(SocialPageKit.CheckNumber("I have died", S.LogoutOnDeath, on => { S.LogoutOnDeath = on; Changed(); },
            S.MaxDeaths, 1, 100, v => { S.MaxDeaths = (int)v; Changed(); }, "time(s)"));
        var comps = SocialPageKit.CheckNumber("Fewer than", S.LogoutOnTapers, on => { S.LogoutOnTapers = on; Changed(); },
            S.MinComponents, 0, 100000, v => { S.MinComponents = (int)v; Changed(); });
        var compName = MenuKit.Field("Prismatic Taper", 220);
        compName.Text = S.ComponentName;
        compName.FocusExited += () => { S.ComponentName = compName.Text.Trim(); Changed(); };
        compName.TextSubmitted += _ => { S.ComponentName = compName.Text.Trim(); Changed(); };
        comps.AddChild(compName);
        column.AddChild(comps);
        column.AddChild(SocialPageKit.CheckNumber("Fewer than", S.LogoutOnPyreals, on => { S.LogoutOnPyreals = on; Changed(); },
            S.MinPyreals, 0, 10000000, v => { S.MinPyreals = (int)v; Changed(); }, "pyreals carried"));
        column.AddChild(SocialPageKit.CheckNumber("Fewer than", S.LogoutOnArrows, on => { S.LogoutOnArrows = on; Changed(); },
            S.MinArrows, 0, 100000, v => { S.MinArrows = (int)v; Changed(); }, "arrows (archers)"));
        column.AddChild(MenuKit.Check("Out of healing kits", S.LogoutOnKits, on => { S.LogoutOnKits = on; Changed(); }));
        column.AddChild(SocialPageKit.CheckNumber("It has run for", S.LogoutOnTime, on => { S.LogoutOnTime = on; Changed(); },
            S.MaxHours, 0, 240, v => { S.MaxHours = v; Changed(); }, "hours"));

        column.AddChild(MenuKit.Heading("Then"));
        column.AddChild(MenuKit.Check("Log out to character select (the game stays open)", S.LogOut, on => { S.LogOut = on; Changed(); }));
        column.AddChild(SocialPageKit.CheckNumber("Cast a spell before logging out, spell id", S.LogoutCastSpell, on => { S.LogoutCastSpell = on; Changed(); },
            S.LogoutSpellId, 0, 100000, v => { S.LogoutSpellId = (uint)v; Changed(); }, "(1635 Lifestone Recall, 2645 Portal Recall)"));
        column.AddChild(_reason = MenuKit.Text("", MenuKit.Warning));
        Refresh();
    }

    public override void Refresh()
    {
        _stats.Text = string.Join('\n', Stats.Summary());
        _reason.Text = Safety.LastReason is { } r ? "Last stopped: " + r : "";
    }
}
