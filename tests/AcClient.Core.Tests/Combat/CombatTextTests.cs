using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Map;
using Xunit;

namespace AcClient.Core.Tests.Combat;

/// <summary>Floating combat text, the alert frame's choice of lines, its de-duplication, and place banners.</summary>
public class CombatTextTests
{
    [Fact]
    public void HitsRiseOverTheTargetAndCritsAreMarked()
    {
        var e = CombatText.From(new CombatNotice(CombatNoticeKind.YouHit, "Drudge", DamageType.Slash, 0.2, 17, Critical: true))!;
        Assert.Equal("17", e.Text);
        Assert.Equal(CombatTextSide.Target, e.Side);
        Assert.Equal(CombatTextStyle.Damage, e.Style);
        Assert.True(e.Critical);
    }

    [Fact]
    public void DamageTakenAndEvadesRiseOverYou()
    {
        var hit = CombatText.From(new CombatNotice(CombatNoticeKind.YouWereHit, "Drudge", DamageType.Pierce, 0.1, 4))!;
        Assert.Equal("-4", hit.Text);
        Assert.Equal(CombatTextSide.Self, hit.Side);
        Assert.Equal(CombatTextStyle.DamageTaken, hit.Style);
        var evade = CombatText.From(new CombatNotice(CombatNoticeKind.YouEvaded, "Drudge"))!;
        Assert.Equal(("Evade", CombatTextSide.Self), (evade.Text, evade.Side));
        var theyEvaded = CombatText.From(new CombatNotice(CombatNoticeKind.TheyEvaded, "Drudge"))!;
        Assert.Equal(CombatTextSide.Target, theyEvaded.Side);
        Assert.Null(CombatText.From(new CombatNotice(CombatNoticeKind.YouKilled, "You killed the drudge!")));
    }

    [Fact]
    public void SpellDamageAndResistsAreReadFromMagicLines()
    {
        var bolt = CombatText.FromChat(new ChatLine(ChatMessageType.Magic, "", "Critical hit! You scorch Drudge Skulker for 42 points with Flame Bolt II."))!;
        Assert.Equal(("42", CombatTextSide.Target, true), (bolt.Text, bolt.Side, bolt.Critical));
        var taken = CombatText.FromChat(new ChatLine(ChatMessageType.Magic, "", "Drudge Shaman freezes you for 12 points with Frost Bolt I."))!;
        Assert.Equal(("-12", CombatTextSide.Self), (taken.Text, taken.Side));
        Assert.Equal("Resist", CombatText.FromChat(new ChatLine(ChatMessageType.Magic, "", "Drudge Skulker resists your spell"))!.Text);
        Assert.Equal(CombatTextSide.Self, CombatText.FromChat(new ChatLine(ChatMessageType.Magic, "", "You resist the spell cast by Drudge Shaman"))!.Side);
        // Melee lines come from notices, speech never counts.
        Assert.Null(CombatText.FromChat(new CombatNotice(CombatNoticeKind.YouHit, "Drudge", DamageType.Slash, 0.2, 17).ToChatLine()));
        Assert.Null(CombatText.FromChat(new ChatLine(ChatMessageType.Speech, "Bob", "You hit me for 3 points with a stick")));
    }

    [Fact]
    public void RegenerationIsNotAHeal()
    {
        Assert.Null(CombatText.Heal(new Vital(100, 200), new Vital(103, 200)));
        Assert.Equal("+40", CombatText.Heal(new Vital(100, 200), new Vital(140, 200))!.Text);
        Assert.Null(CombatText.Heal(new Vital(100, 200), new Vital(140, 240))); // a buff raised the maximum
        Assert.Null(CombatText.Heal(new Vital(0, 0), new Vital(200, 200)));     // first reading
    }

    [Fact]
    public void ExperienceNeedsAPreviousReading()
    {
        Assert.Null(CombatText.Experience(0, 5000));
        Assert.Equal("+1,250 XP", CombatText.Experience(5000, 6250)!.Text);
    }

    [Fact]
    public void WeenieErrorsAreRedAlertsAndChatterIsNot()
    {
        Assert.Equal(AlertSeverity.Error, Alerts.Classify(new ChatLine(ChatMessageType.System, "", "You're too busy!")));
        Assert.Equal(AlertSeverity.Error, Alerts.Classify(new ChatLine(ChatMessageType.System, "", "Your target is out of range!")));
        Assert.Equal(AlertSeverity.Error, Alerts.Classify(new ChatLine(ChatMessageType.System, "", "(error 0x0999)")));
        Assert.Null(Alerts.Classify(new ChatLine(ChatMessageType.System, "", "Turbine Chat is enabled.")));
        Assert.Null(Alerts.Classify(new ChatLine(ChatMessageType.System, "", "Welcome to Asheron's Call!")));
        Assert.Null(Alerts.Classify(new ChatLine(ChatMessageType.Speech, "Bob", "You're too busy!")));
        Assert.Equal(AlertSeverity.Notice, Alerts.Classify(new ChatLine(ChatMessageType.Advancement, "", "You are now level 12!")));
        Assert.Equal(AlertSeverity.Notice, Alerts.Classify(new ChatLine(ChatMessageType.WorldBroadcast, "", "The server restarts in 5 minutes.")));
    }

    [Fact]
    public void RepeatsCountUpInsteadOfStacking()
    {
        var log = new AlertLog();
        log.Push("You're too busy!", AlertSeverity.Error, 0);
        log.Push("Your spell fizzled.", AlertSeverity.Error, 0.5);
        log.Push("You're too busy!", AlertSeverity.Error, 1);
        Assert.Equal(2, log.Entries.Count);
        Assert.Equal("You're too busy! (x2)", log.Entries[0].Display);
        Assert.Equal(1f, log.Entries[0].Opacity(2));
        Assert.True(log.Entries[0].Opacity(4.5) is > 0 and < 1);
        Assert.True(log.Expire(4.6)); // the fizzle went
        Assert.Single(log.Entries);
        for (int i = 0; i < 6; i++) log.Push($"line {i}", AlertSeverity.Notice, 5);
        Assert.Equal(AlertLog.MaxLines, log.Entries.Count);
        Assert.Equal("line 5", log.Entries[0].Text);
    }

    [Fact]
    public void EnteringATownOnceGivesOneBanner()
    {
        var tracker = new PlaceTracker();
        var holtburg = Towns.All.First(t => t.Name == "Holtburg").Global;
        Assert.Null(tracker.Update(holtburg.X + 2000, holtburg.Y));
        Assert.Equal("Holtburg", tracker.Update(holtburg.X + 100, holtburg.Y)?.Name);
        Assert.Null(tracker.Update(holtburg.X + 50, holtburg.Y));
        Assert.Null(tracker.Update(holtburg.X + 650, holtburg.Y)); // past the arrival radius but not far enough to have left
        Assert.Equal("Holtburg", tracker.Current?.Name);
        Assert.Null(tracker.Update(holtburg.X + 2000, holtburg.Y));
        Assert.Null(tracker.Current);
        Assert.Equal("Holtburg", tracker.Update(holtburg.X, holtburg.Y)?.Name);
    }
}
