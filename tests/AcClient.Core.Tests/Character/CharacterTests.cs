using AcClient.Core.Dat;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Character;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Character;

/// <summary>Opens the retail portal dat (read-only) once, if it exists.</summary>
public sealed class CharacterDatFixture : IDisposable
{
    public static readonly string Folder = TestDats.Folder;

    public CharacterDatFixture()
    {
        string portal = Path.Combine(Folder, "client_portal.dat");
        if (!File.Exists(portal)) return;
        Portal = new DatDatabase(portal);
    }

    public DatDatabase? Portal { get; }

    public void Dispose() => Portal?.Dispose();
}

public class CharacterDatTests(CharacterDatFixture dats, ITestOutputHelper output) : IClassFixture<CharacterDatFixture>
{
    [Fact]
    public void An_item_beyond_the_character_says_what_it_needs()
    {
        Assert.Equal("You can't use Olthoi Leggings: your level is too low. It needs Level 180.",
            AcClient.Core.World.Interaction.WeenieErrors.WieldRefusal(0x0420, "Olthoi Leggings", ["Level 180"]));
        Assert.Null(AcClient.Core.World.Interaction.WeenieErrors.WieldRefusal(0x0426, "Ring", []));
    }

    [Fact]
    public void Leggings_that_stop_below_a_bare_chest_get_the_waist_drawn()
    {
        if (!File.Exists(TestDats.File("client_portal.dat"))) return;
        using var portal = new AcClient.Core.Dat.DatDatabase(TestDats.File("client_portal.dat"));
        var models = new AcClient.Core.Dat.Models.ModelLibrary(portal);
        var moves = new AcClient.Core.Dat.Animation.AnimationLibrary(portal);
        var setup = models.GetSetup(0x0200196D)!;
        var pose = new AcClient.Core.Dat.Animation.AnimationSequencer(moves.GetMotionTable(0x09000001), moves.GetAnimation, setup.RestingFrames.ToList()).Pose;
        uint Filler(params (int Part, uint Gfx)[] worn)
        {
            var parts = setup.Parts.ToArray();
            foreach (var (part, gfx) in worn) parts[part] = gfx;
            return AcClient.Core.World.Appearance.WaistGap.Filler(setup, parts, pose, models.GetGfxObj);
        }
        Assert.Equal(setup.Parts[0], Filler((0, 0x010041CDu)));  // these leggings over a bare chest
        Assert.Equal(0u, Filler());                             // nothing worn
        Assert.Equal(0u, Filler((0, 0x01001A19u)));             // leggings that reach it
    }

    [Fact]
    public void The_sheet_follows_a_level_change_after_login()
    {
        var stats = new CharacterStats();
        var sheet = new AcClient.Core.World.CharacterSheet { Level = 275, Endurance = 100 };
        stats.SetPropertyInt(CharacterStats.PropLevel, 95);
        stats.SetAttribute(AttributeId.Endurance, 10, 100, 0);
        Assert.True(sheet.Follow(stats));
        Assert.Equal(95, sheet.Level);
        Assert.Equal(110u, sheet.Endurance);
        Assert.False(sheet.Follow(stats));
    }

    [Fact]
    public void SkillTable_parses_real_dat()
    {
        if (dats.Portal is null) return;
        var table = SkillTable.Load(dats.Portal);
        Assert.NotNull(table);
        foreach (var s in table!.Skills.Values.OrderBy(s => s.Id))
            output.WriteLine($"{s.Id,3} {s.Name,-24} icon {s.IconId:X8} cost {s.TrainedCost}/{s.SpecializedCost} min {s.MinLevel} cat {s.Category} {s.Formula.Describe()}  [{s.Formula}]");

        Assert.True(table.Count >= 35);
        var melee = table.Get(6)!; // Melee Defense
        Assert.Equal("Melee Defense", melee.Name);
        Assert.Equal(AttributeId.Quickness, melee.Formula.Attr1 == AttributeId.Quickness ? melee.Formula.Attr1 : melee.Formula.Attr2);
        Assert.Equal(3u, melee.Formula.Z);
        Assert.Equal(0x06u, table.Get(6)!.IconId >> 24);
        Assert.Equal("Run", table.Get(24)!.Name);
        Assert.Equal(AttributeId.Quickness, table.Get(24)!.Formula.Attr1);
        Assert.True(table.Get(24)!.UsableUntrained);
    }

    [Fact]
    public void XpTable_parses_real_dat()
    {
        if (dats.Portal is null) return;
        var xp = XpTable.Load(dats.Portal);
        Assert.NotNull(xp);
        output.WriteLine($"attribute {xp!.Attribute.Count} vital {xp.Vital.Count} trained {xp.TrainedSkill.Count} spec {xp.SpecializedSkill.Count} level {xp.Level.Count}");
        output.WriteLine($"attr: {string.Join(", ", xp.Attribute.Take(12))} ... {xp.Attribute[^1]}");
        output.WriteLine($"level: {string.Join(", ", xp.Level.Take(12))} ... {xp.Level[^1]}");
        output.WriteLine($"credits: {string.Join(", ", xp.LevelSkillCredits.Take(40))}");

        Assert.Equal(191, xp.Attribute.Count);   // ranks 0..190
        Assert.Equal(197, xp.Vital.Count);       // 0..196
        Assert.Equal(209, xp.TrainedSkill.Count); // 0..208
        Assert.Equal(227, xp.SpecializedSkill.Count); // 0..226
        Assert.Equal(276, xp.Level.Count);       // levels 0..275
        Assert.Equal(0u, xp.Attribute[0]);
        for (int i = 1; i < xp.Attribute.Count; i++) Assert.True(xp.Attribute[i] >= xp.Attribute[i - 1]);
        Assert.Equal(0ul, xp.Level[1]);
        Assert.Equal(191_226_310_247ul, xp.Level[275]);
    }

    [Fact]
    public void Costs_follow_the_cumulative_tables()
    {
        if (dats.Portal is null) return;
        var rules = CharacterRules.Load(dats.Portal)!;
        var stats = new CharacterStats();
        stats.SetAttribute(AttributeId.Strength, 10, 50, rules.Xp.Attribute[10]);
        var str = stats.Attribute(AttributeId.Strength);
        Assert.Equal(rules.Xp.Attribute[11] - rules.Xp.Attribute[10], rules.AttributeCost(str));
        Assert.Equal(rules.Xp.Attribute[20] - rules.Xp.Attribute[10], rules.AttributeCost(str, 10));

        // Part-way XP (spent more than the rank needs) is credited.
        stats.SetAttribute(AttributeId.Strength, 10, 50, rules.Xp.Attribute[10] + 5);
        Assert.Equal(rules.Xp.Attribute[11] - rules.Xp.Attribute[10] - 5, rules.AttributeCost(str));

        // At the cap there is nothing to buy; +10 near the cap is clamped.
        int max = rules.AttributeMaxRank;
        stats.SetAttribute(AttributeId.Strength, (uint)max, 10, rules.Xp.Attribute[max]);
        Assert.Null(rules.AttributeCost(str));
        stats.SetAttribute(AttributeId.Strength, (uint)max - 3, 10, rules.Xp.Attribute[max - 3]);
        Assert.Equal(rules.Xp.Attribute[max] - rules.Xp.Attribute[max - 3], rules.AttributeCost(str, 10));

        // Untrained skills cannot be raised but can be trained for their credit cost.
        stats.SetSkill(14, 0, SkillTraining.Untrained, 0, 0, 0, 0);
        Assert.Null(rules.SkillCost(stats.Skill(14)));
        Assert.Equal(4, rules.TrainCost(stats.Skill(14))); // Arcane Lore
        stats.SetSkill(24, 0, SkillTraining.Untrained, 0, 0, 0, 0);
        Assert.Null(rules.TrainCost(stats.Skill(24))); // Run costs nothing: always trained
        stats.SetSkill(24, 3, SkillTraining.Specialized, rules.Xp.SpecializedSkill[3], 10, 0, 0);
        Assert.Equal(rules.Xp.SpecializedSkill[4] - rules.Xp.SpecializedSkill[3], rules.SkillCost(stats.Skill(24)));
        Assert.Null(rules.TrainCost(stats.Skill(24)));

        // Run = Quickness; base = formula + init + ranks.
        stats.SetAttribute(AttributeId.Quickness, 0, 100, 0);
        Assert.Equal(100u + 10 + 3, stats.SkillBase(24, rules.Skill(24)));
        stats.SkillBonuses[24] = 25;
        Assert.Equal(138u, stats.SkillBuffed(24, rules.Skill(24)));

        // Level bar.
        stats.Level = 2;
        stats.TotalXp = (long)rules.Xp.Level[2] + 10;
        var (into, span) = rules.LevelProgress(stats);
        Assert.Equal(10, into);
        Assert.Equal((long)(rules.Xp.Level[3] - rules.Xp.Level[2]), span);
    }

    [Fact]
    public void Levels_go_on_past_275_on_DreamWeave_only()
    {
        if (dats.Portal is null) return;
        var rules = CharacterRules.Load(dats.Portal)!;
        // A level 344 there: the server asks 2,512,986,244 more, as its own plugin reads it.
        var stats = new CharacterStats { Level = 344, TotalXp = 600_303_541_190 };
        Assert.Equal(0, rules.LevelProgress(stats).Span); // DreamWeave's total doesn't fit the other chart
        stats.LevelsGoOn = true;
        var (into, span) = rules.LevelProgress(stats);
        Assert.Equal(2_512_986_244, span - into);
        // Up to 275 nothing changes.
        Assert.Equal(rules.Xp.LevelProgress(100, 50_000_000), rules.Xp.LevelProgress(100, 50_000_000, goOn: true));
    }

    [Fact]
    public void Levels_past_275_show_when_level_and_total_fit_the_endless_chart()
    {
        if (dats.Portal is null) return;
        var rules = CharacterRules.Load(dats.Portal)!;
        // Infinite Leaftide's published chart.
        var chart = AcClient.Core.Servers.EndlessLevels.Levels(rules.Xp.Level)!;
        Assert.Equal(1510, chart.Length - 1);
        Assert.Equal(194_665_023_376ul, chart[276]);
        Assert.Equal(67_914_060_543_182ul, chart[674]);
        Assert.Equal(68_881_506_915_652ul, chart[675]);

        var stats = new CharacterStats { Level = 674, TotalXp = 68_201_048_151_680 };
        var (into, span) = rules.LevelProgress(stats);
        Assert.Equal(680_458_763_972, span - into);
        Assert.Equal(0.297, into / (double)span, 3);
        Assert.Equal(0, rules.XpPastTable(stats));

        // A total that doesn't fit the level: only what was earned past 275.
        stats.TotalXp = 5_000_000_000_000;
        Assert.Equal((0, 0), rules.LevelProgress(stats));
        Assert.Equal(5_000_000_000_000 - 191_226_310_247, rules.XpPastTable(stats));
        // So do levels whose totals a long can't hold.
        stats.Level = 1600;
        stats.TotalXp = long.MaxValue;
        Assert.Equal((0, 0), rules.LevelProgress(stats));
        Assert.Equal(long.MaxValue - 191_226_310_247, rules.XpPastTable(stats));
        stats.TotalXp = long.MinValue; // wrapped round
        Assert.Equal(0, rules.XpPastTable(stats));

        // The cap on an ordinary server is still the maximum level.
        stats.Level = 275;
        stats.TotalXp = 191_226_310_247;
        Assert.Equal((0, 0), rules.LevelProgress(stats));
        Assert.Equal(0, rules.XpPastTable(stats));
        // Still 275, but earning toward 276.
        stats.TotalXp += 1_000;
        Assert.Equal((1_000, 3_438_713_129), rules.LevelProgress(stats));
    }

    [Theory]
    [InlineData("play.acdreamweave.com", null, true)]
    [InlineData("PLAY.ACDREAMWEAVE.COM.", "", true)]
    [InlineData("127.0.0.1", "DreamWeave", true)]
    [InlineData("notacdreamweave.com", "Coldeve", false)]
    [InlineData(null, null, false)]
    public void DreamWeave_is_known_by_address_or_name(string? host, string? world, bool there) =>
        Assert.Equal(there, AcClient.Core.Servers.DreamWeave.Is(host, world));
}

public class CharacterMessageTests
{
    private static GameMessage Message(uint opcode, Action<PacketWriter> body)
    {
        var w = new PacketWriter();
        body(w);
        return new GameMessage((Opcode)opcode, w.ToArray());
    }

    /// <summary>A PlayerDescription the way ACE writes it, up to and including the skills, then spells to show they are left alone.</summary>
    internal static GameMessage PlayerDescription()
    {
        var w = new PacketWriter();
        w.Write(0x5000_0001u).Write(7u).Write(0x13u); // event header
        w.Write(0x1u | 0x80 | 0x2 | 0x4 | 0x10 | 0x8 | 0x40 | 0x20); // property tables
        w.Write(1u); // weenie type
        // int
        w.Write((ushort)5).Write((ushort)64);
        w.Write(25u).Write(42);          // level
        w.Write(24u).Write(12);          // available credits
        w.Write(23u).Write(60);          // total credits
        w.Write(188u).Write(3);          // heritage Sho
        w.Write(261u).Write(17);         // title
        // int64
        w.Write((ushort)2).Write((ushort)64);
        w.Write(1u).Write(5_000_000ul);  // total xp
        w.Write(2u).Write(123_456ul);    // unassigned
        // bool
        w.Write((ushort)1).Write((ushort)32).Write(10u).Write(1u);
        // double
        w.Write((ushort)1).Write((ushort)32).Write(5u).Write(1.5);
        // string
        w.Write((ushort)2).Write((ushort)32);
        w.Write(1u).WriteString16L("Tester");
        w.Write(5u).WriteString16L("Some Title");
        // did, iid
        w.Write((ushort)1).Write((ushort)32).Write(1u).Write(0x02000001u);
        w.Write((ushort)1).Write((ushort)32).Write(2u).Write(0x5000_0002u);
        // position: count 1, type, cell + xyz + quaternion
        w.Write((ushort)1).Write((ushort)16).Write(14u).Write(0xA9B4001Fu).Write(1f).Write(2f).Write(3f).Write(1f).Write(0f).Write(0f).Write(0f);

        w.Write(0x1u | 0x2 | 0x100); // vectors: attribute, skill, spell
        w.Write(1u);                 // has health
        w.Write(0x1FFu);             // all attributes and vitals
        for (uint a = 1; a <= 6; a++) w.Write(a * 10).Write(10 + a).Write(a * 1000); // ranks, start, xp
        w.Write(5u).Write(0u).Write(500u).Write(80u);    // health
        w.Write(6u).Write(0u).Write(600u).Write(150u);   // stamina
        w.Write(7u).Write(0u).Write(700u).Write(90u);    // mana
        w.Write((ushort)3).Write((ushort)32);            // skills
        WriteSkill(w, 6, 20, SkillTraining.Specialized, 9999, 10);
        WriteSkill(w, 24, 5, SkillTraining.Trained, 777, 5);
        WriteSkill(w, 14, 0, SkillTraining.Untrained, 0, 0);
        w.Write((ushort)1).Write((ushort)64).Write(1635u).Write(2f); // a spell
        return new GameMessage(Opcode.GameEvent, w.ToArray());
    }

    internal static void WriteSkill(PacketWriter w, uint id, ushort ranks, SkillTraining training, uint xp, uint init)
    {
        w.Write(id).Write(ranks).Write((ushort)1).Write((uint)training).Write(xp).Write(init).Write(0u).Write(0.0);
    }

    [Fact]
    public void PlayerDescription_fills_the_sheet()
    {
        var stats = new CharacterStats();
        int changes = 0;
        stats.CharacterChanged += () => changes++;
        Assert.True(CharacterMessages.Apply(PlayerDescription(), stats));
        Assert.Equal(1, changes);
        Assert.True(stats.Loaded);
        Assert.Equal("Tester", stats.Name);
        Assert.Equal(42, stats.Level);
        Assert.Equal(12, stats.SkillCredits);
        Assert.Equal(60, stats.TotalSkillCredits);
        Assert.Equal(3, stats.Heritage);
        Assert.Equal(17, stats.TitleId);
        Assert.Equal(5_000_000, stats.TotalXp);
        Assert.Equal(123_456, stats.UnassignedXp);

        var quick = stats.Attribute(AttributeId.Quickness);
        Assert.Equal(30u, quick.Ranks);
        Assert.Equal(13u, quick.Start);
        Assert.Equal(3000u, quick.XpSpent);
        Assert.Equal(43u, quick.Base);
        var end = stats.Attribute(AttributeId.Endurance).Base; // 20 + 12 = 32
        Assert.Equal(5u, stats.Vital(VitalId.Health).Ranks);
        Assert.Equal(80u, stats.Vital(VitalId.Health).Current);
        Assert.Equal(end / 2 + 5, stats.VitalMax(VitalId.Health));
        Assert.Equal(end + 6, stats.VitalMax(VitalId.Stamina));
        Assert.Equal(stats.Attribute(AttributeId.Self).Base + 7, stats.VitalMax(VitalId.Mana));

        Assert.Equal(3, stats.Skills.Count);
        var md = stats.Skills[6];
        Assert.Equal((ushort)20, md.Ranks);
        Assert.Equal(SkillTraining.Specialized, md.Training);
        Assert.Equal(9999u, md.XpSpent);
        Assert.Equal(10u, md.InitLevel);
        Assert.Equal(SkillTraining.Untrained, stats.Skills[14].Training);

        // Melee defense = (Quickness 43 + Coordination 54) / 3 + init + ranks.
        var info = new SkillInfo(6, "Melee Defense", "", 0, 10, 20, 0, 0, 1,
            new SkillFormula(0, 1, 1, 3, AttributeId.Quickness, AttributeId.Coordination), 0, 0, 0);
        uint expected = (uint)Math.Round((43 + 54) / 3.0, MidpointRounding.AwayFromZero) + 10 + 20;
        Assert.Equal(expected, stats.SkillBase(6, info));
    }

    [Fact]
    public void Update_messages_change_the_sheet()
    {
        var stats = new CharacterStats();
        CharacterMessages.Apply(PlayerDescription(), stats);
        int changes = 0;
        stats.CharacterChanged += () => changes++;

        Assert.True(CharacterMessages.Apply(Message(0x02E3, w => w.Write((byte)3).Write(2u).Write(77u).Write(12u).Write(55555u)), stats));
        Assert.Equal(77u, stats.Attribute(AttributeId.Endurance).Ranks);
        Assert.Equal(55555u, stats.Attribute(AttributeId.Endurance).XpSpent);

        Assert.True(CharacterMessages.Apply(Message(0x02E7, w => w.Write((byte)3).Write(3u).Write(9u).Write(0u).Write(901u).Write(140u)), stats));
        Assert.Equal(9u, stats.Vital(VitalId.Stamina).Ranks);
        Assert.Equal(140u, stats.Vital(VitalId.Stamina).Current);

        Assert.True(CharacterMessages.Apply(Message(0x02E9, w => w.Write((byte)3).Write(2u).Write(33u)), stats));
        Assert.Equal(33u, stats.Vital(VitalId.Health).Current);

        var skill = Message(0x02DD, w => { w.Write((byte)9); WriteSkill(w, 14, 0, SkillTraining.Trained, 0, 5); });
        Assert.Equal(1 + 32, skill.Payload.Length);
        Assert.True(CharacterMessages.Apply(skill, stats));
        Assert.Equal(SkillTraining.Trained, stats.Skills[14].Training);
        Assert.Equal(5u, stats.Skills[14].InitLevel);

        Assert.True(CharacterMessages.Apply(Message(0x02CD, w => w.Write((byte)1).Write(24u).Write(4)), stats));
        Assert.Equal(4, stats.SkillCredits);
        Assert.True(CharacterMessages.Apply(Message(0x02CD, w => w.Write((byte)1).Write(25u).Write(43)), stats));
        Assert.Equal(43, stats.Level);
        Assert.False(CharacterMessages.Apply(Message(0x02CD, w => w.Write((byte)1).Write(999u).Write(43)), stats));

        Assert.True(CharacterMessages.Apply(Message(0x02CF, w => w.Write((byte)1).Write(2u).Write(9_000_000_000ul)), stats));
        Assert.Equal(9_000_000_000, stats.UnassignedXp);
        Assert.True(CharacterMessages.Apply(Message(0x02CF, w => w.Write((byte)1).Write(1u).Write(10_000_000_000ul)), stats));
        Assert.Equal(10_000_000_000, stats.TotalXp);

        Assert.Equal(8, changes);

        // Unrelated or truncated messages are ignored.
        Assert.False(CharacterMessages.Apply(Message(0xF748, w => w.Write(1u)), stats));
        Assert.False(CharacterMessages.Apply(Message(0x02E3, w => w.Write((byte)3).Write(2u)), stats));
    }

    [Fact]
    public void Raise_and_train_payloads()
    {
        static uint[] Words(GameMessage m) =>
            Enumerable.Range(0, m.Payload.Length / 4).Select(i => BitConverter.ToUInt32(m.Payload, i * 4)).ToArray();

        var a = CharacterMessages.RaiseAttribute(5, AttributeId.Focus, 1234);
        Assert.Equal(Opcode.GameAction, a.Opcode);
        Assert.Equal(new uint[] { 5, 0x45, 5, 1234 }, Words(a));
        Assert.Equal(new uint[] { 6, 0x44, 3, 999 }, Words(CharacterMessages.RaiseVital(6, VitalId.Stamina, 999)));
        Assert.Equal(new uint[] { 7, 0x46, 24, 50000 }, Words(CharacterMessages.RaiseSkill(7, 24, 50000)));
        Assert.Equal(new uint[] { 8, 0x47, 14, 6 }, Words(CharacterMessages.TrainSkill(8, 14, 6)));
    }
}
