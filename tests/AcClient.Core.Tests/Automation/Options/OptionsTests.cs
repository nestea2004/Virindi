using AcClient.Core.Automation;
using AcClient.Core.Automation.FellowCommands;
using AcClient.Core.Automation.Options;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Social;
using Xunit;

namespace AcClient.Core.Tests.Automation.Options;

public class CommandTests
{
    [Theory]
    [InlineData("/lt start", "start")]
    [InlineData("/LT mode rebuff", "mode rebuff")]
    [InlineData("/lifetank", "")]
    public void Lt_lines_parse_as_LifeTank_commands(string input, string text)
    {
        var c = ChatCommand.Parse(input)!;
        Assert.Equal(ChatCommandKind.LifeTank, c.Kind);
        Assert.Equal(text, c.Text);
    }

    private sealed class Buffer : BotModule, IRebuffTimer, IMacroCommandHandler
    {
        public override MacroState State => MacroState.Rebuff;
        public override int Priority => 70;
        public int Forced;
        public TimeSpan? NextRebuffIn => TimeSpan.FromMinutes(3);
        public void ForceRebuff() => Forced++;
        public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
        {
            if (verb != "buffs") return false;
            reply("3 buffs");
            return true;
        }
        public IEnumerable<string> CommandHelp => ["buffs : list the buffs"];
    }

    [Fact]
    public void Commands_run_the_macro()
    {
        var host = new FakeBotHost();
        var buffer = new Buffer();
        var engine = new BotEngine(host, [buffer, new StatsModule(), new FellowCommandModule(), new OptionsModule()]);
        var said = new List<string>();
        var lt = new MacroCommands(engine, said.Add);

        lt.Run("start");
        Assert.True(engine.Running);
        lt.Run("pause");
        Assert.True(engine.Paused);
        lt.Run("resume");
        Assert.False(engine.Paused);
        lt.Run("mode survive");
        Assert.Equal(MacroMode.Survive, engine.Macro.Mode);
        lt.Run("type archer");
        Assert.Equal(CombatType.Archer, engine.Macro.CombatType);
        lt.Run("rebuff");
        Assert.Equal(1, buffer.Forced);
        lt.Run("buffs");
        Assert.Contains("3 buffs", said);
        lt.Run("listadd Some Body");
        Assert.True(engine.Module<FellowCommandModule>().List.IsOnList("Some Body"));
        lt.Run("hud off");
        Assert.False(engine.Module<OptionsModule>().Settings.EnableHUD);
        lt.Run("bogus");
        Assert.Contains(said, s => s.StartsWith("Unknown command /lt bogus"));
        lt.Run("help");
        Assert.Contains("- buffs : list the buffs", said);
        lt.Run("stop");
        Assert.False(engine.Running);
        lt.Run("profile list");
        Assert.Contains("Profiles are not available here.", said);
    }
}

public class StatsTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    [Fact]
    public void Experience_per_hour_and_time_to_level()
    {
        var host = new FakeBotHost { SocialTotalXp = 1_000_000, SocialLevel = 50, SocialXpToNextLevel = 600_000 };
        var stats = new StatsModule();
        var engine = new BotEngine(host, [stats]);
        engine.Tick(T0);                       // stopped: counts xp but not time
        engine.Start();
        for (int s = 1; s <= 1800; s++)       // half an hour, 1 second ticks, 200 xp a second
        {
            host.SocialTotalXp += 200;
            engine.Tick(T0.AddSeconds(s));
        }
        Assert.Equal(TimeSpan.FromMinutes(30), stats.TimeRunning);
        Assert.Equal(360_000, stats.XpEarned);
        Assert.Equal(720_000, stats.XpPerHour, 0);
        Assert.Equal(720_000, stats.FiveMinXpPerHour, 0);
        Assert.Equal(50, stats.TimeUntilLevel!.Value.TotalMinutes, 1);

        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouKilled, "You killed the drudge!"));
        Assert.Equal(1, stats.Kills);
        stats.Reset();
        Assert.Equal(0, stats.Kills);
        Assert.Equal(0, stats.XpEarned);
        Assert.Equal(TimeSpan.Zero, stats.TimeRunning);
    }

    [Fact]
    public void Formats()
    {
        Assert.Equal("1,234,567 xp", MacroFormat.Xp(1234567));
        Assert.Equal("2h 05m 09s", MacroFormat.Time(new TimeSpan(2, 5, 9)));
        Assert.Equal("4m 02s", MacroFormat.Time(new TimeSpan(0, 4, 2)));
        Assert.Equal("12s", MacroFormat.Time(TimeSpan.FromSeconds(12)));
    }
}

public class SafetyTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    private static WorldObject Carried(FakeBotHost host, uint guid, string name, int stack, EquipMask valid = 0)
    {
        var o = new WorldObject(guid) { Name = name, ContainerId = FakeBotHost.Me };
        o.Details.StackSize = stack;
        o.Details.ValidLocations = valid;
        return host.Add(o);
    }

    [Fact]
    public void Running_low_on_components_stops_and_logs_out()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var engine = new BotEngine(host, [safety, new StatsModule()]);
        safety.Settings.LogoutOnTapers = true;
        safety.Settings.MinComponents = 50;
        safety.Settings.LogOut = true;
        var tapers = Carried(host, 0x70000001, "Prismatic Taper", 80);
        // in a side pack too
        var pack = new WorldObject(0x70000009) { Name = "Pack", ContainerId = FakeBotHost.Me };
        pack.Details.ItemsCapacity = 24;
        host.Add(pack);
        host.Add(new WorldObject(0x7000000A) { Name = "Prismatic Taper", ContainerId = pack.Guid });

        engine.Start();
        engine.Tick(T0);
        Assert.True(engine.Running);
        Assert.Equal(81, CarriedItems.Count(host, "prismatic taper"));

        tapers.Details.StackSize = 10;
        engine.Tick(T0.AddSeconds(6));
        Assert.False(engine.Running);
        Assert.Contains("LogOut Running out of Prismatic Taper (11)", host.Sent);
    }

    [Fact]
    public void Arrows_count_only_for_archers_and_pyreals_by_the_coin()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var engine = new BotEngine(host, [safety]);
        safety.Settings.LogoutOnArrows = true;
        safety.Settings.MinArrows = 100;
        Carried(host, 0x70000002, "Arrow", 20, EquipMask.MissileAmmo);
        Carried(host, 0x70000003, "Pyreal", 500);
        engine.Start();
        engine.Tick(T0);
        Assert.Null(safety.MustLogOut(engine.Context)); // a melee character
        engine.Macro.CombatType = CombatType.Archer;
        Assert.Equal("Running out of arrows (20)", safety.MustLogOut(engine.Context));

        safety.Settings.LogoutOnArrows = false;
        safety.Settings.LogoutOnPyreals = true;
        safety.Settings.MinPyreals = 1000;
        Assert.Equal("Running out of pyreals (500)", safety.MustLogOut(engine.Context));
        engine.Tick(T0.AddSeconds(6));
        Assert.False(engine.Running);
        Assert.DoesNotContain(host.Sent, s => s.StartsWith("LogOut")); // only stops unless told to log out
    }

    [Fact]
    public void Dying_stops_the_macro()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var engine = new BotEngine(host, [safety]);
        safety.Settings.LogoutOnDeath = true;
        safety.Settings.MaxDeaths = 2;
        engine.Macro.StopOnDeath = false;
        engine.Start();
        engine.Tick(T0);
        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, "You died!"));
        Assert.True(engine.Running);
        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, "You died!"));
        Assert.False(engine.Running);
        Assert.Equal("Died 2 times", safety.LastReason);

        // A fresh run counts again; with "stop when I die" the first death stops it.
        safety.Settings.LogoutOnDeath = false;
        engine.Macro.StopOnDeath = true;
        engine.Start();
        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, "You died!"));
        Assert.False(engine.Running);
    }

    [Fact]
    public void One_death_limit_stands_for_both_of_LifeTanks_options()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var engine = new BotEngine(host, [safety]);
        Assert.Equal(1, safety.DeathLimit(engine.Macro)); // "stop when I die" is on to begin with
        safety.SetDeathLimit(engine.Macro, 0);
        Assert.Equal(0, safety.DeathLimit(engine.Macro));
        safety.SetDeathLimit(engine.Macro, 3);
        Assert.Equal((3, false), (safety.DeathLimit(engine.Macro), engine.Macro.StopOnDeath));
        safety.SetDeathLimit(engine.Macro, 1);
        Assert.Equal((1, false), (safety.DeathLimit(engine.Macro), safety.Settings.LogoutOnDeath));

        safety.Settings.LogOut = true;
        engine.Start();
        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, "You died!"));
        Assert.False(engine.Running);
        Assert.Contains(host.Sent, s => s.StartsWith("LogOut"));
    }

    [Fact]
    public void Another_modules_stop_goes_the_way_chosen_for_all_stops()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var engine = new BotEngine(host, [safety]);
        safety.Settings.LogOut = safety.Settings.LogoutCastSpell = true;
        engine.Start();
        engine.Tick(T0);
        SafetyModule.StopFor(engine.Context, safety, "Out of arrows");
        SafetyModule.StopFor(engine.Context, safety, "Out of arrows");
        Assert.True(engine.Running); // the last spell comes first
        for (int i = 1; i < 40 && engine.Running; i++) engine.Tick(T0.AddSeconds(i));
        Assert.False(engine.Running);
        Assert.Equal("Out of arrows", safety.LastReason);
        Assert.Single(host.Sent, s => s.Contains("Cast", StringComparison.OrdinalIgnoreCase) && s.Contains("1635"));
        Assert.Single(host.Sent, s => s.StartsWith("LogOut"));
    }

    [Fact]
    public void Out_of_kits_looks_for_the_kits_the_healer_uses()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var healing = new AcClient.Core.Automation.Buffs.HealingModule();
        var engine = new BotEngine(host, [safety, healing]);
        healing.Settings.HealItems = ["Treated Bandage"];
        safety.Settings.LogoutOnKits = true;
        Carried(host, 0x70000002, "Treated Bandage", 1);
        engine.Tick(T0);
        Assert.Null(safety.MustLogOut(engine.Context));
        healing.Settings.HealItems = ["Peerless Healing Kit"];
        Assert.Equal("Out of healing items", safety.MustLogOut(engine.Context));
    }

    [Fact]
    public void Time_limit_casts_the_logout_spell_first()
    {
        var host = new FakeBotHost();
        var safety = new SafetyModule();
        var stats = new StatsModule();
        var engine = new BotEngine(host, [safety, stats]);
        safety.Settings.LogoutOnTime = true;
        safety.Settings.MaxHours = 1;
        safety.Settings.LogOut = true;
        safety.Settings.LogoutCastSpell = true;
        safety.Settings.LogoutSpellId = 1635;
        engine.Start();
        var t = T0;
        for (int i = 0; i <= 3600; i += 30) engine.Tick(t = T0.AddSeconds(i));
        engine.Tick(t = t.AddSeconds(6));      // the check fires: the spell comes first
        engine.Tick(t = t.AddSeconds(0.5));    // takes control, magic mode
        Assert.Contains("CombatMode Magic", host.Sent);
        engine.Tick(t = t.AddSeconds(1.5));
        Assert.Contains("Cast 1635", host.Sent);
        Assert.True(engine.Running);
        engine.Tick(t = t.AddSeconds(13));
        Assert.False(engine.Running);
        Assert.Contains(host.Sent, s => s.StartsWith("LogOut Ran for 1h"));
    }
}

public class MessageLogTests
{
    [Fact]
    public void Tells_public_and_fellowship_chat_are_kept_as_chosen()
    {
        var host = new FakeBotHost();
        var options = new OptionsModule();
        _ = new BotEngine(host, [options]);
        host.TellMe("Bob", "hi");
        host.FellowSays("Ann", "inc");
        host.Say(new ChatLine(ChatMessageType.Speech, "Carl", "wts stuff"));
        host.Say(new ChatLine(ChatMessageType.Speech, "Tester", "my own words"));
        host.Say(new ChatLine(ChatMessageType.System, "", "system line"));
        Assert.Equal([MessageLogKind.Tell, MessageLogKind.Fellowship, MessageLogKind.Public], options.Messages.Select(m => m.Kind));

        options.Settings.MonitorPublic = false;
        host.Say(new ChatLine(ChatMessageType.Speech, "Carl", "again"));
        Assert.Equal(3, options.Messages.Count);
        options.ClearMessages();
        Assert.Empty(options.Messages);
    }
}
