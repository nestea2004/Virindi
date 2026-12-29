using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using System.Globalization;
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
        BuildVTank(column);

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

    private void BuildVTank(Control column)
    {
        var ctx = Engine.Context;
        if (ctx.TryModule<MaintenanceModule>() is not { } module) return;
        var s = module.Settings;
        column.AddChild(MenuKit.Heading("Virindi Tank settings"));
        var keys = MetaOptions.Supported
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        var pick = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var search = MenuKit.Field("Filter options", 135);
        var top = SocialPageKit.Row();
        top.AddChild(search);
        top.AddChild(pick);
        column.AddChild(top);
        var input = MenuKit.Field("Value", 125);
        var flag = new OptionButton();
        flag.AddItem("Off");
        flag.AddItem("On");
        var info = MenuKit.Text("", MenuKit.Muted);
        info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        string Key() => pick.Selected < 0 ? "" : pick.GetItemText(pick.Selected);
        void ShowValue()
        {
            string key = Key();
            string value = MetaOptions.Get(ctx, key) ?? "";
            flag.Visible = MetaOptions.IsBoolean(key);
            input.Visible = !flag.Visible;
            flag.Select(value == "True" ? 1 : 0);
            input.Text = value;
            info.Text = key switch
            {
                "" => "No matching setting",
                "ManaChargesWhenOff" => "Uses charges and stones even after you stop LifeTank.",
                "AutoCram" => "Moves loose items into side packs when idle.",
                "AutoCraftItems" => "Uses carried ingredients to make configured supplies when idle.",
                "AutoStack" => "Combines matching stacks in your packs.",
                "UseDispelItems" => "Consumes a Gem of Stillness or Condensed Dispel Potion when vulnerable.",
                "DebuffSelectionMethod" => "1 prefers higher spell level. 2 prefers higher casting skill or wand spellcraft.",
                "PetRefillCount-Idle" or "PetRefillCount-Normal" => "Use an Encapsulated Spirit at or below this many charges. −1 disables refills, 0 means empty.",
                "RandomHelperBuffs" => "Casts helpful spells on nearby players while idle.",
                "CastDispelSelf" => "Cast Dispel Life Magic Self when vulnerable.",
                "SplitPeas" => "Use a splitting tool on peas for the listed spell components. Set SpellCompMin thresholds.",
                "RechargeBoostAmount" => "Extra vital points to recover after switching to magic for recharge.",
                "BuffWithUntrained-Creature" or "BuffWithUntrained-Item" or "BuffWithUntrained-Life" =>
                    "Above this character level, buffs of this school aren't cast unless it is trained. 1000 means always cast.",
                "ArrowheadFletchDiffExcessThreshold" => "Fletch only when your skill is this far above the recipe's difficulty. Any arrowhead is tried until you apply a value.",
                "DoorIDRange" => "Identifies doors within this range when OpenDoors is on. VTank map units, 240 metres each. 0 turns it off.",
                "DoorLockpickDiffExcessThreshold" => "With OpenDoors on, uses lockpicks on doors when your skill is this far above their difficulty. Locked doors are left alone until you apply a value.",
                "UseHealersHeart" => "Heals fellows with a carried Healer's Heart before Heal Other. Healing fellows (DoHelp) must be on.",
                "JumpOutWandCasting" => "Jumps right after using the Healer's Heart, so the heal goes out at once.",
                "SummonPets" => "List your summoning devices below. Separate exact names with |.",
                "BuffProfile-Prots" or "BuffProfile-Banes" => "Choose elements using B P S A L F C, for example BPS.",
                "BuffProfile_Prots" => "0 unchanged, 1 custom, 2 all, 3 none, 4 B, 5 BPS, 6 BPSA, 7 ALFC, 8 BPSAC",
                "BuffProfile_Banes" => "0 unchanged, 1 custom, 2 all, 3 none, 4 B, 5 BPS, 6 BPSA, 7 BPSAC, 8 ALFC",
                "UseArcs" => "1 never, 2 at range (ArcRange), 3 always",
                "UseSpecialAmmo" => "Prefers carried ammunition of the target's element. 0 none, 1 Raider, 2 bought with a special currency, 3 both.",
                "AllowDebuffFallback" => "When a wall hides the target, still casts a debuff that isn't a projectile.",
                "UseProjectileAwareness" => "Only shoots or casts at what no wall hides.",
                "SpellRangeFudge" => "Works out how far your spells reach and stays this many metres inside it. Applying any value turns it on.",
                _ when MetaOptions.IsDistance(key) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    => $"VTank map units. Current distance is {d * 240:0.##} metres.",
                _ => "Use Apply to change the active LifeTank profile."
            };
        }
        void Filter(string query)
        {
            pick.Clear();
            foreach (var k in keys.Where(k => k.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))) pick.AddItem(k);
            if (pick.ItemCount > 0) pick.Select(0);
            ShowValue();
        }
        void Apply()
        {
            string k = Key();
            if (k.Length == 0) return;
            string v = MetaOptions.IsBoolean(k) ? (flag.Selected == 1).ToString() : input.Text.Trim();
            if (!MetaOptions.Set(ctx, k, v)) { info.Text = "Value out of range or module unavailable."; return; }
            Changed();
            ShowValue();
            info.Text = $"Applied {k} = {MetaOptions.Get(ctx, k)}. " + info.Text;
        }
        search.TextChanged += Filter;
        pick.ItemSelected += _ => ShowValue();
        input.TextSubmitted += _ => Apply();
        var actions = SocialPageKit.Row();
        actions.AddChild(input);
        actions.AddChild(flag);
        actions.AddChild(MenuKit.Button("Apply", Apply));
        actions.AddChild(MenuKit.Button("Read current", ShowValue, low: true));
        column.AddChild(actions);
        column.AddChild(info);
        Filter("");
        var pets = MenuKit.Field("Exact pet device names, separated by |");
        pets.Text = string.Join(" | ", s.PetDevices);
        pets.TooltipText = "Only these carried devices may be used when SummonPets is on.";
        pets.FocusExited += () =>
        {
            s.PetDevices = pets.Text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            Changed();
        };
        column.AddChild(pets);
        if (ctx.TryModule<ComponentModule>() is { } supplies)
            column.AddChild(BuffsUi.NameList("Spell components to replenish", supplies.Settings.Components,
                names => supplies.Settings.Components = names, Changed, "Prismatic Taper, Diamond Scarab"));
        column.AddChild(MenuKit.Check("Use imported buff food and gems", s.UseBuffConsumables, on =>
            { s.UseBuffConsumables = on; Changed(); }));
    }

    public override void Refresh()
    {
        _stats.Text = string.Join('\n', Stats.Summary());
        _reason.Text = Safety.LastReason is { } r ? "Last stopped: " + r : "";
    }
}
