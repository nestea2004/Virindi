using AcClient.Core.Automation;
using AcClient.Core.Automation.MagTools.Combat;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Automation.MagTools;

public class MagToolsCombatTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static ChatLine Magic(string text) => new(ChatMessageType.Magic, "", text);

    [Fact]
    public void Weapon_blows_come_from_the_servers_notices()
    {
        var reader = new CombatReader();
        var hit = reader.Read(new CombatNotice(CombatNoticeKind.YouHit, "Drudge Skulker", DamageType.Fire, 0.2, 85, Critical: true), T0)!;
        Assert.True(hit.Outgoing);
        Assert.Equal(("Drudge Skulker", AttackKind.MeleeMissile, CombatElement.Fire, 85, true), (hit.Other, hit.Kind, hit.Element, hit.Damage, hit.Critical));

        var taken = reader.Read(new CombatNotice(CombatNoticeKind.YouWereHit, "Lugian", DamageType.Bludgeon, 0.1, 40, DamageLocation.Foot), T0)!;
        Assert.False(taken.Outgoing);
        Assert.Equal(CombatElement.Bludgeon, taken.Element);

        Assert.True(reader.Read(new CombatNotice(CombatNoticeKind.TheyEvaded, "Drudge Skulker"), T0)!.Failed);
        Assert.Null(reader.Read(new CombatNotice(CombatNoticeKind.YouDied, "You died."), T0));
    }

    [Theory]
    [InlineData("You scorch Annihilator for 805 points with Flame Bolt VII.", true, "Annihilator", CombatElement.Fire, 805, false)]
    [InlineData("Critical hit! You eradicate Bronze Gauntlet Knight for 743 points with Incantation of Nether Arc.", true, "Bronze Gauntlet Knight", CombatElement.Nether, 743, true)]
    [InlineData("Crystal Shard Sentinel scorches you for 47 points with Flame Arc VII.", false, "Crystal Shard Sentinel", CombatElement.Fire, 47, false)]
    [InlineData("Critical hit! Virindi Rival shocks you for 96 points with Incantation of Lightning Arc.", false, "Virindi Rival", CombatElement.Electric, 96, true)]
    [InlineData("Tendril of T'thuun depletes you for 188 points with Martyr's Hecatomb V.", false, "Tendril of T'thuun", CombatElement.Typeless, 188, false)]
    [InlineData("You lose 39 points of health due to Infernal Zefir casting Drain Health Other V on you", false, "Infernal Zefir", CombatElement.Typeless, 39, false)]
    [InlineData("You freeze Mattekar for 1,204 points with Frost Streak.", true, "Mattekar", CombatElement.Cold, 1204, false)]
    public void Spell_damage_is_read_from_chat(string text, bool outgoing, string name, CombatElement element, int damage, bool crit)
    {
        var e = new CombatReader().Read(Magic(text), T0)!;
        Assert.Equal((outgoing, name, AttackKind.Magic, element, damage, crit), (e.Outgoing, e.Other, e.Kind, e.Element, e.Damage, e.Critical));
    }

    [Fact]
    public void Resists_count_as_failed_spells_and_weapon_lines_in_chat_are_ignored()
    {
        var reader = new CombatReader();
        var mine = reader.Read(Magic("Sentient Crystal Shard resists your spell"), T0)!;
        Assert.True(mine is { Outgoing: true, Failed: true, Kind: AttackKind.Magic, Other: "Sentient Crystal Shard" });
        var theirs = reader.Read(Magic("You resist the spell cast by Remoran Corsair"), T0)!;
        Assert.True(theirs is { Outgoing: false, Failed: true, Other: "Remoran Corsair" });
        // The notice already counted this one; its echo in chat must not count twice.
        Assert.Null(reader.Read(new ChatLine(ChatMessageType.CombatSelf, "", "You slash Drudge for 30 points of slashing damage!"), T0));
        Assert.Null(reader.Read(new ChatLine(ChatMessageType.Speech, "Someone", "You scorch Annihilator for 805 points with Flame Bolt VII."), T0));
    }

    [Fact]
    public void A_kill_message_goes_to_the_opponent_it_names()
    {
        var reader = new CombatReader();
        reader.Read(new CombatNotice(CombatNoticeKind.YouHit, "Drudge", DamageType.Slash, 0.5, 20), T0);
        reader.Read(new CombatNotice(CombatNoticeKind.YouHit, "Drudge Skulker", DamageType.Slash, 0.5, 20), T0);
        var kill = reader.Read(new CombatNotice(CombatNoticeKind.YouKilled, "You flatten Drudge Skulker's body with the force of your assault!"), T0.AddSeconds(3))!;
        Assert.True(kill.KillingBlow);
        Assert.Equal("Drudge Skulker", kill.Other); // the longest name it holds, not "Drudge"
        Assert.Null(reader.Read(new CombatNotice(CombatNoticeKind.YouKilled, "You obliterate Mosswart!"), T0.AddSeconds(4)));
    }

    [Fact]
    public void Records_add_up_by_kind_and_element_with_crits_apart()
    {
        var book = new CombatBook();
        book.Add(new CombatEvent(true, "Drudge", AttackKind.MeleeMissile, CombatElement.Slash, 30));
        book.Add(new CombatEvent(true, "Drudge", AttackKind.MeleeMissile, CombatElement.Slash, 50));
        book.Add(new CombatEvent(true, "Drudge", AttackKind.MeleeMissile, CombatElement.Slash, 120, Critical: true));
        book.Add(new CombatEvent(true, "Drudge", AttackKind.MeleeMissile, CombatElement.Typeless, 0, Failed: true));
        book.Add(new CombatEvent(true, "drudge", AttackKind.Magic, CombatElement.Fire, 200));
        book.Add(new CombatEvent(false, "Drudge", AttackKind.MeleeMissile, CombatElement.Pierce, 15));
        book.Add(new CombatEvent(true, "Drudge", AttackKind.MeleeMissile, CombatElement.Typeless, 0, KillingBlow: true));

        var drudge = book.Records["DRUDGE"];
        var slash = drudge.Given.Find(AttackKind.MeleeMissile, CombatElement.Slash)!;
        Assert.Equal((3, 1, 80L, 50, 120L, 120), (slash.Attacks, slash.Crits, slash.NormalDamage, slash.MaxNormal, slash.CritDamage, slash.MaxCrit));
        Assert.Equal(40, slash.AverageNormal);
        var given = drudge.Given.Total;
        Assert.Equal((5, 1, 400L), (given.Attacks, given.Failed, given.Damage));
        Assert.Equal(200, drudge.Given.Of(AttackKind.Magic).Damage);
        Assert.Equal(15, drudge.Received.Total.Damage);
        Assert.Equal(1, drudge.Kills);
    }

    [Fact]
    public void Books_survive_a_trip_through_json()
    {
        var book = new CombatBook();
        book.Add(new CombatEvent(true, "Drudge", AttackKind.Magic, CombatElement.Cold, 99, Critical: true));
        book.AddSurge("Drudge", SurgeKind.Aetheria);
        var back = CombatBook.FromJson(book.ToJson());
        Assert.Equal(99, back.Records["drudge"].Given.Find(AttackKind.Magic, CombatElement.Cold)!.MaxCrit);
        Assert.Equal(1, back.Records["Drudge"].AetheriaSurges);
    }

    [Fact]
    public void The_module_tracks_session_lifetime_and_damage_per_second()
    {
        var host = new FakeBotHost();
        host.Sheet.Name = "Aerin";
        var tracker = new CombatTrackerModule();
        var store = new MemoryStore();
        tracker.Store = store;
        var engine = new BotEngine(host, [tracker]);
        var now = T0;
        engine.Tick(now);

        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouHit, "Drudge", DamageType.Slash, 0.3, 60));
        host.Say(Magic("You scorch Drudge for 240 points with Flame Bolt VII."));
        host.Say(Magic("Aetheria surges on Drudge with the power of Surge of Destruction!"));
        host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouWereHit, "Drudge", DamageType.Pierce, 0.1, 30));

        Assert.Equal(300, tracker.Session.Total().Given.Total.Damage);
        Assert.Equal(300, tracker.Lifetime.Total().Given.Total.Damage);
        Assert.Equal(1, tracker.Session.Records["Drudge"].AetheriaSurges);
        Assert.Equal(300 / 60.0, tracker.DamagePerSecond(true, engine.Context.Now), 3);
        Assert.Equal(30 / 60.0, tracker.DamagePerSecond(false, engine.Context.Now), 3);

        tracker.Reset(lifetime: false);
        Assert.Empty(tracker.Session.Records);
        Assert.Equal(300, tracker.Lifetime.Total().Given.Total.Damage);
        tracker.SaveLifetime();
        Assert.Equal(300, store.Books["Aerin"].Total().Given.Total.Damage);
    }

    private sealed class MemoryStore : ICombatBookStore
    {
        public Dictionary<string, CombatBook> Books { get; } = new();
        public CombatBook? Load(string character) => Books.TryGetValue(character, out var b) ? CombatBook.FromJson(b.ToJson()) : null;
        public void Save(string character, CombatBook book) => Books[character] = CombatBook.FromJson(book.ToJson());
    }
}
