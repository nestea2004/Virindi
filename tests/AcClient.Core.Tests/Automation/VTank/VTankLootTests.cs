using System.Numerics;
using System.Text;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;
using Xunit;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Automation.VTank;

public class VTankLootTests(ITestOutputHelper output)
{
    // ------------------------------------------------------------------ writing sample profiles

    private static string Req(int type, params string[] lines)
    {
        int length = lines.Sum(l => Encoding.UTF8.GetByteCount(l) + 2);
        return $"{length}\r\n" + string.Concat(lines.Select(l => l + "\r\n"));
    }

    private static string Rule(string name, int action, string keep, params (int Type, string[] Data)[] reqs)
    {
        var sb = new StringBuilder();
        sb.Append(name).Append("\r\n\r\n");
        sb.Append("0;").Append(action);
        foreach (var r in reqs) sb.Append(';').Append(r.Type);
        sb.Append("\r\n");
        if (action == 10) sb.Append(keep).Append("\r\n");
        foreach (var r in reqs) sb.Append(Req(r.Type, r.Data));
        return sb.ToString();
    }

    private static (int, string[]) R(int type, params string[] data) => (type, data);

    private static string Profile(params string[] rules) =>
        $"UTL\r\n1\r\n{rules.Length}\r\n" + string.Concat(rules) +
        "SalvageCombine\r\n" + Req(0, "1", "1-6, 7-8, 9, 10", "2", "64", "1-10", "61", "1-7,8,9,10", "0");

    private static readonly string Sample = Profile(
        Rule("Off rule", 1, "", R(7, "11"), R(9999, "true")),
        Rule("Majors", 1, "", R(0, "Major|Epic"), R(9999, "false")),
        Rule("Heavy loot", 1, "", R(3, "250", "28"), R(7, "2")),
        Rule("Steel", 2, "", R(12, "64", "131"), R(7, "1")),
        Rule("Two keys", 10, "2", R(1, "^Legendary Key$", "1")),
        Rule("Lockpicker", 1, "", R(1000, "300", "23"), R(1, "Intricate", "1")));

    private static readonly Func<uint, string?> Names = id => id switch { 1 => "Major Strength", 2 => "Blood Drinker VI", 3 => "Minor Blood Thirst", _ => null };

    private static uint _next = 0x80020000;

    private static (WorldObject Obj, ItemAppraisal A) Item(string name, ItemType type, Action<ItemAppraisal>? props = null, uint material = 0, float work = 5)
    {
        var o = new WorldObject(_next++) { Name = name, Type = type };
        o.Details.Value = 100;
        o.Details.Burden = 50;
        o.Details.Workmanship = work;
        o.Details.MaterialType = material;
        var a = new ItemAppraisal { Guid = o.Guid, Success = true };
        props?.Invoke(a);
        return (o, a);
    }

    // ------------------------------------------------------------------ reading

    [Fact]
    public void Reads_rules_requirements_keep_counts_and_salvage_combine()
    {
        var p = VTankLootProfile.Parse(Sample);

        Assert.Empty(p.Warnings);
        Assert.False(p.Truncated);
        Assert.Equal(6, p.Rules.Count);
        Assert.True(p.Rules[0].Disabled);
        Assert.False(p.Rules[1].Disabled);
        Assert.Equal(VTankLootRuleType.LongValKeyGE, p.Rules[2].Requirements[0].Type);
        Assert.Equal(28u, p.Rules[2].Requirements[0].Key(1));
        Assert.Equal("ArmorLevel >= 250", p.Rules[2].Requirements[0].Describe());
        Assert.Equal("Material == Steel", p.Rules[3].Requirements[0].Describe());
        Assert.Equal(VTankLootAction.KeepUpTo, p.Rules[4].Action);
        Assert.Equal(2, p.Rules[4].KeepCount);
        Assert.Equal("Keep 2", p.Rules[4].ActionText);

        var c = Assert.IsType<VTankSalvageCombine>(p.SalvageCombine);
        Assert.Equal(new (int, int)[] { (1, 10) }, c.RangesFor(64));
        Assert.Equal(new (int, int)[] { (1, 7), (8, 8), (9, 9), (10, 10) }, c.RangesFor(61));
        Assert.Equal(new (int, int)[] { (1, 6), (7, 8), (9, 9), (10, 10) }, c.RangesFor(20));
    }

    [Fact]
    public void A_profile_that_ends_early_keeps_what_it_has()
    {
        string cut = Sample[..Sample.IndexOf("Intricate", StringComparison.Ordinal)];
        var p = VTankLootProfile.Parse(cut);
        Assert.True(p.Truncated);
        Assert.Equal(6, p.Rules.Count);
        Assert.Null(p.SalvageCombine);
        Assert.Throws<FormatException>(() => VTankLootProfile.Parse("nope\r\n"));
    }

    [Fact]
    public void Every_real_profile_reads_to_its_end()
    {
        var files = VTankFiles.All("*.utl").ToList();
        if (files.Count == 0) return;
        int rules = 0, truncated = 0, withCombine = 0, blocked = 0, disabled = 0;
        var unsupported = new Dictionary<string, int>();
        var probe = new VTankLootEvaluator(new VTankLootProfile()) { Character = new FakeBotHost.FakeLootCharacter() };
        var (obj, a) = Item("Probe Sword", ItemType.MeleeWeapon, x => { x.Ints[Prop.Int.ArmorLevel] = 1; x.Spells.Add(2); }, material: 64);
        var view = new LootItem(obj, a, Names);
        foreach (string file in files)
        {
            var p = VTankLootProfile.Load(file);
            rules += p.Rules.Count;
            if (p.Truncated) truncated++;
            else Assert.True(p.Warnings.Count == 0, $"{Path.GetFileName(file)}: {string.Join("; ", p.Warnings)}");
            if (p.SalvageCombine is not null) withCombine++;
            disabled += p.Rules.Count(r => r.Disabled);
            blocked += p.Rules.Count(r => !r.Disabled && r.Unsupported.Any());
            foreach (var q in p.Rules.SelectMany(r => r.Requirements))
            {
                Assert.False(string.IsNullOrEmpty(q.Describe()));
                probe.Match(q, view);
                if (!q.Supported) unsupported[q.Type.ToString()] = unsupported.GetValueOrDefault(q.Type.ToString()) + 1;
            }
        }
        output.WriteLine($"{files.Count} profiles, {rules} rules, {truncated} cut short, {withCombine} with SalvageCombine, {disabled} rules disabled, {blocked} enabled rules this client can't check");
        foreach (var (type, n) in unsupported.OrderByDescending(kv => kv.Value)) output.WriteLine($"  unsupported {type}: {n}");
        Assert.True(truncated <= 2);
        Assert.True(rules > 0);
    }

    // ------------------------------------------------------------------ deciding

    [Fact]
    public void The_first_rule_that_matches_decides_and_disabled_rules_are_skipped()
    {
        var vt = new VTankLootEvaluator(VTankLootProfile.Parse(Sample)) { Character = new FakeBotHost.FakeLootCharacter() };

        // A gem would match the disabled rule; nothing else wants it.
        var (gem, gemA) = Item("Agate", ItemType.Gem);
        Assert.False(vt.Decide(new LootItem(gem, gemA, Names)).Loot);

        // Spells need an appraisal: the "Majors" rule waits for it.
        var (plate, plateA) = Item("Plate", ItemType.Armor, x => x.Ints[Prop.Int.ArmorLevel] = 300);
        var waiting = vt.Decide(new LootItem(plate, null, Names));
        Assert.True(waiting.NeedsAppraisal);
        Assert.Equal("Majors", waiting.Rule!.Name);
        var heavy = vt.Decide(new LootItem(plate, plateA, Names));
        Assert.Equal("Heavy loot", heavy.Rule!.Name);
        Assert.Equal(VTankLootAction.Keep, heavy.Action);
        Assert.True(heavy.Loot);

        plateA.Spells.Add(1);
        Assert.Equal("Majors", vt.Decide(new LootItem(plate, plateA, Names)).Rule!.Name);

        // Never appraised (final): unknown values read as 0.
        var (axe, _) = Item("Steel Axe", ItemType.MeleeWeapon, material: 64);
        var salvage = vt.Decide(new LootItem(axe, null, Names), final: true);
        Assert.Equal(VTankLootAction.Salvage, salvage.Action);
        Assert.Equal("Steel", salvage.Rule!.Name);
    }

    [Fact]
    public void Keep_up_to_counts_what_is_carried_and_character_rules_read_the_character()
    {
        var me = new FakeBotHost.FakeLootCharacter();
        int carried = 0;
        var vt = new VTankLootEvaluator(VTankLootProfile.Parse(Sample)) { Character = me, CarriedMatching = _ => carried };

        var (key, keyA) = Item("Legendary Key", ItemType.Key);
        var item = new LootItem(key, keyA, Names);
        Assert.True(vt.Decide(item).Loot);
        carried = 2;
        var full = vt.Decide(item);
        Assert.False(full.Loot);
        Assert.Equal("Two keys", full.Rule!.Name);

        var (pick, pickA) = Item("Intricate Lockpick", ItemType.Misc);
        Assert.False(vt.Decide(new LootItem(pick, pickA, Names)).Loot);
        me.Buffed[23] = 320;
        Assert.Equal("Lockpicker", vt.Decide(new LootItem(pick, pickA, Names)).Rule!.Name);
    }

    [Fact]
    public void Missile_and_tinked_damage_rules_are_worked_out()
    {
        // LootSnob's "Xbow (Max 385)": a 2.65 modifier and +22 elemental make 77.
        var (bow, a) = Item("Heavy Crossbow", ItemType.MissileWeapon, x => x.Ints[Prop.Int.ElementalDamageBonus] = 22);
        var xbow = new LootItem(bow, a.WithProfiles(weapon: new WeaponProfile(2, 30, 47, 0, 0, 2.65, 0, 0, 1)), Names);
        Assert.Equal(77, VTankBuffedValues.MissileDamage(xbow), 6);

        // No tinks left: the damage over time is 74 x (0.9 x 0.8 + 0.2), under Blood Drinker's 24.
        var (sword, b) = Item("Sword", ItemType.MeleeWeapon, x => { x.Ints[131] = 60; x.Ints[171] = 10; x.Ints[179] = 1; x.Floats[Prop.Float.WeaponDefense] = 1.15; });
        var done = new LootItem(sword, b.WithProfiles(weapon: new WeaponProfile(1, 30, 44, 50, 0.4, 0, 0, 0, 1.17)), Names);
        Assert.Equal(-1, VTankBuffedValues.MissileDamage(done));
        Assert.Equal(74 * 0.92, VTankBuffedValues.TinkedDamage(done), 6);
        Assert.False(VTankBuffedValues.ReachesTargets(done, 60, 1.17, 1.17)); // defence is 2 short

        // Three tinks: two bring defence up, the last goes on damage (iron: 75 x 0.92; granite: 74 x 0.956).
        b.Ints[171] = 7;
        Assert.True(VTankBuffedValues.ReachesTargets(done, 74 * 0.956, 1.17, 1.17));
        Assert.False(VTankBuffedValues.ReachesTargets(done, 74 * 0.956 + 0.01, 1.17, 1.17));
        Assert.True(VTankLootRequirement.Create(2001, ["77"]).Supported);
    }

    [Fact]
    public void Decal_keys_and_object_classes_map_onto_the_item()
    {
        var (bow, a) = Item("Yumi", ItemType.MissileWeapon, x =>
        {
            x.Ints[Prop.Int.WieldDifficulty] = 375;
            x.Floats[Prop.Float.WeaponDefense] = 1.18;
            x.Spells.Add(2);
            x.Spells.Add(3);
        });
        bow.WeenieClassId = 363;
        bow.Details.IconOverlayId = 0x06006C37;
        a = a.WithProfiles(weapon: new WeaponProfile(2, 30, 47, 50, 0.4, 2.1, 0, 0, 1.15));
        var item = new LootItem(bow, a, Names);

        Assert.Equal(VTankObjectClass.MissileWeapon, VTankLootKeys.ObjectClass(item));
        Assert.Equal(363, VTankLootKeys.Long(item, VTankLootKeys.Type));
        Assert.Equal(0x6C37, VTankLootKeys.Long(item, VTankLootKeys.IconOverlay));
        Assert.Equal(375, VTankLootKeys.Long(item, 160));
        Assert.Equal(50, VTankLootKeys.Long(item, VTankLootKeys.MaxDamage));
        Assert.Equal(1.15, VTankLootKeys.Double(item, VTankLootKeys.AttackBonus));
        Assert.Equal(2.1, VTankLootKeys.Double(item, VTankLootKeys.DamageBonus));
        Assert.Equal(1.18, VTankLootKeys.Double(item, 29));
        Assert.Equal(2, VTankLootKeys.Long(item, VTankLootKeys.SpellCount));
        // Blood Drinker VI (+20) and Minor Blood Thirst (+2).
        Assert.Equal(72, VTankBuffedValues.Long(item, VTankLootKeys.MaxDamage));
        Assert.Equal(72 * 0.8, VTankBuffedValues.MedianDamage(item), 6);

        // Before the appraisal only the header is known.
        var bare = new LootItem(bow, null);
        Assert.Equal(363, VTankLootKeys.Long(bare, VTankLootKeys.Type));
        Assert.Null(VTankLootKeys.Long(bare, 160));
        Assert.Null(VTankLootKeys.Double(bare, 29));

        var salvage = new WorldObject(1) { Name = "Salvaged Steel", Type = ItemType.TinkeringMaterial };
        Assert.Equal(VTankObjectClass.Salvage, VTankLootKeys.ObjectClass(salvage, salvage.Type));
        var wand = new WorldObject(2) { Name = "Orb", Type = ItemType.Caster };
        Assert.Equal(VTankObjectClass.WandStaffOrb, VTankLootKeys.ObjectClass(wand, wand.Type));
        // Palette slots are the object's sub-palettes in order.
        var coat = new WorldObject(4) { Name = "Amuli Coat", Type = ItemType.Armor };
        coat.Appearance = new AcClient.Core.World.Appearance.ObjDesc
        {
            SubPalettes = [new(0x04000100, 0, 8), new(0x04000692, 8, 8)],
        };
        var vt = new VTankLootEvaluator(new VTankLootProfile());
        Assert.Equal(VTankMatch.Yes, vt.Match(VTankLootRequirement.Create(17, ["1", "1682"]), new LootItem(coat, null)));
        Assert.Equal(VTankMatch.No, vt.Match(VTankLootRequirement.Create(17, ["0", "1682"]), new LootItem(coat, null)));

        var kit = new WorldObject(3) { Name = "Healing Kit", Type = ItemType.Misc, DescriptionFlags = ObjectDescriptionFlags.Healer };
        Assert.Equal(VTankObjectClass.HealingKit, VTankLootKeys.ObjectClass(kit, kit.Type));
    }

    // ------------------------------------------------------------------ in the loot and salvage modules

    private const uint Corpse = 0x80001000;

    [Fact]
    public void The_loot_module_follows_the_profile_and_salvages_by_its_ranges()
    {
        string path = Path.Combine(Path.GetTempPath(), $"virindi-vtank-{Guid.NewGuid():N}.utl");
        File.WriteAllText(path, Sample);
        try
        {
            var host = new FakeBotHost();
            var loot = new LootModule();
            var salvager = new SalvageModule();
            var engine = new BotEngine(host, new BotModule[] { loot, salvager });
            loot.Settings.EnableLooting = true;
            loot.Settings.UseVTankProfile = true;
            loot.Settings.VTankProfilePath = path;
            salvager.Settings.EnableSalvage = true;
            salvager.Settings.SalvagerFrequency = 2;
            engine.Start();
            Assert.NotNull(loot.Profile);
            Assert.Null(loot.ProfileError);

            var now = new DateTime(2026, 1, 1);
            void Run(double seconds) { for (double t = 0; t < seconds; t += 0.1) { now = now.AddSeconds(0.1); engine.Tick(now); } }

            var ust = host.Carry(new WorldObject(0x80005000) { Name = "Ust", Type = ItemType.TinkeringTool });
            host.Add(new WorldObject(Corpse)
            {
                Name = "Corpse of Drudge", Type = ItemType.Container, DescriptionFlags = ObjectDescriptionFlags.Corpse,
                Position = new Position(0xA9B40011, new Vector3(14, 10, 0), Quaternion.Identity),
            });
            Run(0.3);
            var corpseA = new ItemAppraisal { Guid = Corpse, Success = true };
            corpseA.Strings[Prop.Str.LongDesc] = "Killed by Tester.";
            host.RaiseAppraisal(corpseA);
            Run(1.5);

            var (mace, maceA) = Item("Steel Mace", ItemType.MeleeWeapon, material: 64, work: 9);
            var (axe, axeA) = Item("Steel Axe", ItemType.MeleeWeapon, material: 64, work: 3);
            var (junk, junkA) = Item("Leather Cap", ItemType.Armor, x => x.Ints[Prop.Int.ArmorLevel] = 40);
            host.AddToContainer(Corpse, mace);
            host.AddToContainer(Corpse, axe);
            host.AddToContainer(Corpse, junk);
            host.Open(Corpse);
            Run(0.6);
            // The "Majors" rule needs spells: everything is appraised first.
            Assert.Contains($"Appraise {mace.Guid:X}", host.Sent);
            Assert.Contains($"Appraise {junk.Guid:X}", host.Sent);
            host.RaiseAppraisal(maceA);
            host.RaiseAppraisal(axeA);
            host.RaiseAppraisal(junkA);
            for (int i = 0; i < 2; i++)
            {
                Run(0.3);
                var move = host.Sent.Last(s => s.StartsWith("Move"));
                host.PutInPack(move.Contains(mace.Guid.ToString("X")) ? mace.Guid : axe.Guid);
            }
            Run(0.5);
            Assert.DoesNotContain($"Move {junk.Guid:X} to {FakeBotHost.Me:X}", host.Sent);
            Assert.Contains(engine.LogLines, l => l.Text.Contains("VTank Salvage: Steel"));
            Assert.Equal(2, salvager.Pending.Count);

            // Steel combines 1-10 in this profile: both go in one bag.
            Run(11);
            var salvage = Assert.Single(host.Sent, s => s.StartsWith("Salvage"));
            Assert.Contains(mace.Guid.ToString("X"), salvage);
            Assert.Contains(axe.Guid.ToString("X"), salvage);
            Assert.StartsWith($"Salvage {ust.Guid:X} ", salvage);
        }
        finally { File.Delete(path); }
    }
}
