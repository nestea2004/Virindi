using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Macros;
using AcClient.Core.Automation.Options;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using Xunit;

namespace AcClient.Core.Tests.Automation.MagTools;

/// <summary>An engine with only the modules a test names, and a clock it moves.</summary>
internal sealed class MacroKit
{
    public FakeBotHost Host { get; } = new();
    public BotEngine Engine { get; }
    public DateTime Now { get; private set; } = new(2026, 12, 17, 9, 59, 30, DateTimeKind.Utc);

    public MacroKit(params BotModule[] modules)
    {
        Host.Stance = CombatMode.NonCombat;
        // The engine loads settings from a profile: start from the ones the test set.
        var profile = new BotProfile();
        foreach (var m in modules) m.SaveSettings(profile);
        Engine = new BotEngine(Host, modules, profile);
        Engine.Logged += l => { if (l.Level == BotLogLevel.Error) throw new Xunit.Sdk.XunitException(l.Module + ": " + l.Text); };
    }

    public void Run(TimeSpan time, double step = 0.25)
    {
        var end = Now + time;
        while (Now < end) { Now += TimeSpan.FromSeconds(step); Engine.Tick(Now); }
    }

    public List<string> Chat => Host.Sent.Where(s => s.StartsWith("Chat ")).Select(s => s[5..]).ToList();

    public WorldObject Carry(uint guid, string name, ItemType type = ItemType.Misc) =>
        Host.Add(new WorldObject(guid) { Name = name, Type = type, ContainerId = FakeBotHost.Me });
}

public class LoginActionsTests
{
    [Fact]
    public void Runs_login_lines_then_login_complete_lines_one_at_a_time()
    {
        var login = new LoginActionsModule();
        login.Settings.OnLogin = ["/f Hello", "@hom"];
        login.Settings.OnLoginComplete = ["/mt jump"];
        int opened = 0;
        login.OpenMainPackRequested += () => opened++;
        var kit = new MacroKit(login);
        kit.Host.PlayerGuid = null;
        kit.Run(TimeSpan.FromSeconds(1));
        Assert.Empty(kit.Chat);

        kit.Host.PlayerGuid = FakeBotHost.Me;
        kit.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal(["/f Hello"], kit.Chat);
        kit.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(["/f Hello", "@hom"], kit.Chat);
        Assert.Equal(0, opened);
        kit.Run(TimeSpan.FromSeconds(5));
        Assert.Equal(["/f Hello", "@hom", "/mt jump"], kit.Chat);
        Assert.Equal(1, opened);
        kit.Run(TimeSpan.FromSeconds(30));
        Assert.Equal(3, kit.Chat.Count); // once per login
    }

    [Fact]
    public void A_new_login_runs_them_again_and_logging_out_drops_the_rest()
    {
        var login = new LoginActionsModule();
        login.Settings.OnLogin = ["one", "two", "three"];
        login.Settings.SecondsBetween = 2;
        var kit = new MacroKit(login);
        kit.Run(TimeSpan.FromSeconds(0.5));
        kit.Host.PlayerGuid = null;
        kit.Run(TimeSpan.FromSeconds(10));
        Assert.Equal(["one"], kit.Chat);
        kit.Host.PlayerGuid = FakeBotHost.Me;
        kit.Run(TimeSpan.FromSeconds(10));
        Assert.Equal(["one", "one", "two", "three"], kit.Chat);
    }
}

public class PeriodicCommandsTests
{
    [Theory]
    [InlineData(60, 0, 600, true)]   // 10:00, every hour
    [InlineData(60, 0, 630, false)]
    [InlineData(60, 30, 630, true)]  // every half past
    [InlineData(15, 5, 620, true)]
    [InlineData(15, 5, 621, false)]
    public void Due_by_interval_and_offset(int interval, int offset, int minute, bool due) =>
        Assert.Equal(due, new PeriodicCommand { Command = "x", IntervalMinutes = interval, OffsetMinutes = offset }.DueAt(minute));

    [Fact]
    public void Runs_once_when_its_minute_comes()
    {
        var periodic = new PeriodicCommandsModule { LocalTime = t => t };
        periodic.Settings.Commands = [new PeriodicCommand { Command = "/mt cast 1", IntervalMinutes = 60 }, new PeriodicCommand { Command = "off", IntervalMinutes = 1, Enabled = false }];
        var kit = new MacroKit(periodic); // 09:59:30
        kit.Run(TimeSpan.FromSeconds(20));
        Assert.Empty(kit.Chat);
        kit.Run(TimeSpan.FromSeconds(60)); // past 10:00
        Assert.Equal(["/mt cast 1"], kit.Chat);
        kit.Run(TimeSpan.FromMinutes(30));
        Assert.Single(kit.Chat);
    }
}

public class LogOutOnDeathTests
{
    [Fact]
    public void Logs_out_on_death_when_on()
    {
        var module = new LogOutOnDeathModule();
        var kit = new MacroKit(module);
        kit.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, ""));
        Assert.DoesNotContain(kit.Host.Sent, s => s.StartsWith("LogOut"));
        module.Settings.Enabled = true;
        kit.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, ""));
        Assert.Contains(kit.Host.Sent, s => s.StartsWith("LogOut"));
    }

    [Fact]
    public void Leaves_it_to_LifeTank_when_its_safety_logs_out_anyway()
    {
        var module = new LogOutOnDeathModule();
        var safety = new SafetyModule();
        var kit = new MacroKit(module, safety);
        module.Settings.Enabled = true;
        safety.Settings.LogoutOnDeath = safety.Settings.LogOut = true;
        kit.Engine.Start();
        kit.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouDied, ""));
        Assert.Single(kit.Host.Sent, s => s.StartsWith("LogOut"));
    }
}

public class AutoConfirmTests
{
    [Theory]
    [InlineData("You determine that you have a 100 percent chance to succeed.", 100)]
    [InlineData("You determine that you have a 33.5 percent chance to succeed.", 33.5)]
    public void Reads_the_chance(string text, double chance) => Assert.Equal(chance, AutoConfirmModule.ChanceOf(text));

    [Fact]
    public void Says_yes_only_at_the_chance_asked_for()
    {
        var confirm = new AutoConfirmModule();
        var kit = new MacroKit(confirm);
        var sure = new ConfirmationRequest(ConfirmationKind.Craft, 7, "You determine that you have a 100 percent chance to succeed.");
        kit.Host.RaiseConfirmation(sure);
        Assert.Empty(kit.Host.Sent); // off by default
        confirm.Settings.AutoYesOnCraft = true;
        kit.Host.RaiseConfirmation(sure);
        kit.Host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.Craft, 8, "You determine that you have a 90 percent chance to succeed."));
        kit.Host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.Fellowship, 9, "Join?"));
        Assert.Equal(["Confirm 7 yes"], kit.Host.Sent);
    }

    [Fact]
    public void Reads_and_answers_the_server_messages()
    {
        var w = new PacketWriter(64);
        w.Write(FakeBotHost.Me).Write(1u).Write(ConfirmationRequest.RequestEvent).Write((uint)ConfirmationKind.Craft).Write(42u).WriteString16L("You determine that you have a 100 percent chance to succeed.");
        var request = ConfirmationRequest.TryRead(new GameMessage(Opcode.GameEvent, w.ToArray()));
        Assert.Equal(new ConfirmationRequest(ConfirmationKind.Craft, 42, "You determine that you have a 100 percent chance to succeed."), request);

        var answer = ConfirmationRequest.Response(3, request!, true).Reader();
        answer.ReadUInt32(); // sequence
        Assert.Equal(ConfirmationRequest.ResponseAction, answer.ReadUInt32());
        Assert.Equal((uint)ConfirmationKind.Craft, answer.ReadUInt32());
        Assert.Equal(42u, answer.ReadUInt32());
        Assert.Equal(1u, answer.ReadUInt32());
    }
}

public class IdleActionsTests
{
    [Fact]
    public void Reveals_aetheria_when_idle_in_peace()
    {
        var kit = new MacroKit(new IdleActionsModule());
        kit.Carry(0x100, "Aetheria Mana Stone", ItemType.Gem);
        kit.Carry(0x200, "Coalesced Aetheria", ItemType.Gem);
        kit.Host.Stance = CombatMode.Melee;
        kit.Run(TimeSpan.FromSeconds(10));
        Assert.Empty(kit.Host.Sent);
        kit.Host.Stance = CombatMode.NonCombat;
        kit.Run(TimeSpan.FromSeconds(5));
        Assert.Contains("UseWith 100 200", kit.Host.Sent);
    }

    [Fact]
    public void Aetheria_that_will_not_be_revealed_is_left_alone_and_the_next_tried()
    {
        var kit = new MacroKit(new IdleActionsModule());
        kit.Carry(0x100, "Aetheria Mana Stone", ItemType.Gem);
        kit.Carry(0x200, "Coalesced Aetheria", ItemType.Gem);
        kit.Carry(0x201, "Coalesced Aetheria", ItemType.Gem);
        kit.Run(TimeSpan.FromSeconds(120));
        Assert.Equal(IdleActionsModule.MostTries, kit.Host.Sent.Count(s => s == "UseWith 100 200"));
        Assert.Equal(IdleActionsModule.MostTries, kit.Host.Sent.Count(s => s == "UseWith 100 201"));
    }

    [Fact]
    public void Carves_hearts_only_with_lockpick_trained_and_says_yes_to_it()
    {
        var idle = new IdleActionsModule();
        var confirm = new AutoConfirmModule();
        idle.Settings.CarveHearts = true;
        idle.Settings.RevealAetheria = false;
        var kit = new MacroKit(idle, confirm);
        kit.Carry(0x100, "Intricate Carving Tool");
        kit.Carry(0x200, "Mukkir Heart");
        kit.Run(TimeSpan.FromSeconds(5));
        Assert.Empty(kit.Host.Sent);
        kit.Host.Training[IdleActionsModule.LockpickSkill] = SkillTraining.Trained;
        kit.Run(TimeSpan.FromSeconds(5));
        Assert.Contains("UseWith 100 200", kit.Host.Sent);
        kit.Host.RaiseConfirmation(new ConfirmationRequest(ConfirmationKind.Craft, 5, "You determine that you have a 75 percent chance to succeed."));
        Assert.Contains("Confirm 5 yes", kit.Host.Sent);
    }

    [Fact]
    public void Rings_keys_away_from_chests_and_takes_them_off_near_one()
    {
        var idle = new IdleActionsModule();
        idle.Settings.RingKeys = idle.Settings.DeringKeys = true;
        var kit = new MacroKit(idle);
        var ring = kit.Carry(0x300, "Burning Sands Keyring");
        kit.Host.Appraisals[0x300] = new ItemAppraisal { Guid = 0x300, Success = true };
        kit.Host.Appraisals[0x300].Ints[IdleActionsModule.UsesRemainingProperty] = 50;
        var key = kit.Carry(0x400, "Aged Legendary Key", ItemType.Key);
        kit.Run(TimeSpan.FromSeconds(5));
        Assert.Contains("UseWith 300 400", kit.Host.Sent);

        kit.Host.Sent.Clear();
        kit.Host.Remove(key.Guid);
        kit.Host.Appraisals[0x300].Ints[IdleActionsModule.KeysHeldProperty] = 3;
        kit.Carry(0x100, "Intricate Carving Tool");
        kit.Host.Add(new WorldObject(0x500) { Name = "Legendary Chest", Position = kit.Host.Player!.Position });
        kit.Run(TimeSpan.FromSeconds(5));
        Assert.Contains("UseWith 100 300", kit.Host.Sent);
    }
}

public class OneTouchHealTests
{
    private static MacroKit Kit(out OneTouchHealModule heal)
    {
        heal = new OneTouchHealModule();
        var kit = new MacroKit(heal);
        var sheet = kit.Host.Sheet;
        sheet.VitalRanks[0] = 100; sheet.VitalRanks[1] = sheet.VitalRanks[2] = 100;
        sheet.VitalCurrent[0] = 60; sheet.VitalCurrent[1] = sheet.VitalCurrent[2] = 100;
        return kit;
    }

    [Fact]
    public void Applies_the_most_used_kit_when_trained()
    {
        var kit = Kit(out var heal);
        kit.Host.Training[OneTouchHealModule.HealingSkill] = SkillTraining.Trained;
        kit.Host.LootCharacter.Buffed[(int)OneTouchHealModule.HealingSkill] = 200;
        var a = kit.Carry(0x10, "Healing Kit"); a.DescriptionFlags = ObjectDescriptionFlags.Healer; a.Details.Structure = 40;
        var b = kit.Carry(0x11, "Healing Kit"); b.DescriptionFlags = ObjectDescriptionFlags.Healer; b.Details.Structure = 5;
        heal.Heal(kit.Engine.Context);
        Assert.Contains($"UseWith 11 {FakeBotHost.Me:X}", kit.Host.Sent);
    }

    [Fact]
    public void Eats_healing_food_when_the_kit_cannot_cover_it_or_untrained()
    {
        var kit = Kit(out var heal);
        var a = kit.Carry(0x10, "Healing Kit"); a.DescriptionFlags = ObjectDescriptionFlags.Healer;
        kit.Carry(0x20, "Cooked Meat", ItemType.Food);
        heal.Heal(kit.Engine.Context);
        Assert.Contains("Use 20", kit.Host.Sent);
    }

    [Fact]
    public void Does_nothing_at_full_health()
    {
        var kit = Kit(out var heal);
        kit.Host.Sheet.VitalCurrent[0] = 100;
        Assert.Equal("Health is full", heal.Heal(kit.Engine.Context));
        Assert.Empty(kit.Host.Sent);
    }
}
