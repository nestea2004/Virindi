using System.Numerics;
using System.Text;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Automation.Combat;

/// <summary>Phials, weapons that debuff by themselves, and the combat settings read from VirindiTank's database.</summary>
public sealed class GrenadeTests : IDisposable
{
    private const uint Wand = 0x60000001, Phial = 0x60000002, Bow = 0x60000003, Golem = 0x80000001;
    private const uint ThrownStance = 0x80000047, BowStance = 0x8000003F, SwordStance = 0x8000003E;
    private const int Alchemy = 38;

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeBotHost _host = new();
    private readonly CombatModule _combat = new();
    private readonly MetaModule _meta = new();
    private readonly BotEngine _engine;
    private DateTime _now = new(2026, 1, 1);

    public GrenadeTests()
    {
        _engine = new BotEngine(_host, [_combat, _meta]);
        _meta.Settings.Folder = _folder;
        _host.CombatSpellTable = new[]
        {
            Spell(1, "Imperil Other I", MagicSchool.Life, 100, 1), Spell(2, "Imperil Other II", MagicSchool.Life, 100, 2),
            Spell(10, "Fire Vulnerability Other I", MagicSchool.Life, 101, 1),
            Spell(20, "Flame Bolt I", MagicSchool.War, 102, 1) with { Flags = SpellFlags.Projectile, Type = SpellType.Projectile },
            Spell(40, "Corrosion I", MagicSchool.Void, 105, 1) with { Type = SpellType.EnchantmentProjectile },
        }.ToDictionary(s => s.Id);
        _combat.Settings.Monsters.Add(new MonsterEntry { Name = "Golem", Element = DamageElement.Fire });
        _combat.Targets.MonstersChanged();
        _host.LootCharacter.Base[Alchemy] = 100;
        File.WriteAllText(Path.Combine(_folder, GameInfoDb.FileName), Database(), Encoding.UTF8);
        _host.Add(new WorldObject(Golem) { Name = "Golem", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable, Position = At(20) });
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private static Position At(float x) => new(0xA9B40011, new Vector3(x, 10, 0), Quaternion.Identity);

    private static SpellInfo Spell(uint id, string name, MagicSchool school, uint category, int level) =>
        new(id, name, "", school, 0, category, SpellFlags.Resistable, 10, (uint)(level * 50), SpellType.Enchantment, 0x10, 0, level, []);

    private static string Database()
    {
        static string Table(string name, string[] columns, params string[][] rows) =>
            string.Join("\r\n", new[] { name, columns.Length.ToString() }.Concat(columns).Concat(columns.Select(_ => "n"))
                .Append(rows.Length.ToString()).Concat(rows.SelectMany(r => r.SelectMany(v => new[] { int.TryParse(v, out _) ? "i" : "s", v })))) + "\r\n";
        return "3\r\n"
            + Table("DBVersion", ["VersionInt"], ["9"])
            + Table("GrenadeOptions", ["GrenName", "WieldReqType", "WieldReqAttribute", "WieldReqValue", "Spell", "Spellcraft"],
                ["Test Phial", "2", "38", "75", "2", "100"], ["Hot Phial", "2", "38", "75", "10", "100"], ["Hard Phial", "2", "38", "400", "2", "500"])
            + Table("AmmunitionOptions", ["AmmoName", "LauncherType", "WieldReq", "Element", "Quality", "Special", "WieldReq2Skill", "WieldReq2Value"],
                ["Raider Arrow", "5", "270", "6", "30", "1", "0", "0"], ["Currency Arrow", "5", "270", "6", "32", "2", "0", "0"],
                ["Plain Arrow", "5", "0", "6", "10", "0", "0", "0"], ["Fine Arrow", "5", "0", "6", "40", "0", "0", "0"]);
    }

    private WorldObject Item(uint guid, string name, EquipMask valid, ItemType type, bool held = false, int stack = 0, ushort ammo = 0)
    {
        var o = new WorldObject(guid) { Name = name, Type = type, ContainerId = held ? 0 : FakeBotHost.Me, WielderId = held ? FakeBotHost.Me : 0 };
        o.Details.ValidLocations = valid;
        o.Details.AmmoType = ammo;
        if (held) o.Details.CurrentWieldedLocation = valid;
        if (stack > 0) { o.Details.StackSize = stack; o.Details.MaxStackSize = 100; }
        return _host.Add(o);
    }

    private WorldObject Phials(string name = "Test Phial", int stack = 5, uint guid = Phial) => Item(guid, name, EquipMask.MissileWeapon, ItemType.MissileWeapon, stack: stack);

    private void Start(CombatType type, uint stance, params uint[] known)
    {
        _engine.Macro.CombatType = type;
        _host.CombatStance = stance;
        _host.Spellbook.Reset(known, []);
        if (type == CombatType.Caster) Item(Wand, "Wand", EquipMask.Held, ItemType.Caster, held: true);
        _engine.Start();
    }

    private void Run(double seconds = 0.1)
    {
        for (double t = 0; t < seconds - 1e-9; t += 0.1) _engine.Tick(_now = _now.AddSeconds(0.1));
    }

    private List<string> Take()
    {
        var sent = _host.Sent.ToList();
        _host.Sent.Clear();
        return sent;
    }

    private void Hands(uint guid, uint stance)
    {
        foreach (var o in _host.Objects.Where(o => o.WielderId == FakeBotHost.Me && (o.Details.CurrentWieldedLocation & WieldConflicts.Hands) != 0))
        {
            o.WielderId = 0;
            o.ContainerId = FakeBotHost.Me;
            o.Details.CurrentWieldedLocation = 0;
        }
        var item = _host.Find(guid)!;
        item.ContainerId = 0;
        item.WielderId = FakeBotHost.Me;
        item.Details.CurrentWieldedLocation = item.Details.ValidLocations;
        _host.CombatStance = stance;
    }

    private void Chat(string text, ChatMessageType type = ChatMessageType.Magic) => _host.Say(new ChatLine(type, "", text));

    /// <summary>Answers the wield and the stance, and returns once the phial is thrown.</summary>
    private void Throw(uint phial = Phial)
    {
        Run(0.3);
        Assert.Contains($"Wield {phial:X} MissileWeapon", Take());
        Hands(phial, ThrownStance);
        Run(1);
        Assert.Contains(Take(), s => s.StartsWith($"Attack {Golem:X}") && s.EndsWith("missile"));
    }

    [Fact]
    public void Everything_is_off_by_default_and_VTanks_database_is_not_even_read()
    {
        var s = new CombatSettings();
        Assert.False(s.UseGrenades || s.TrackWeaponDebuffs || s.AllowDebuffFallback);
        Assert.True(s.UseProjectileAwareness);
        Assert.Null(s.SpellRangeFudge);
        Assert.Equal(0, s.UseSpecialAmmo);

        File.WriteAllText(Path.Combine(_folder, GameInfoDb.FileName), "not a database");
        Phials();
        _combat.Settings.Imperil = true;
        Start(CombatType.Caster, CombatStances.Magic, 1, 20);
        Run();
        Assert.Contains($"Cast 1 on {Golem:X}", Take());
        Assert.DoesNotContain(_engine.LogLines, l => l.Text.Contains("Phials"));
    }

    [Fact]
    public void A_caster_throws_the_stronger_phial_then_takes_the_wand_back()
    {
        Phials();
        _combat.Settings.Imperil = _combat.Settings.UseGrenades = true;
        Start(CombatType.Caster, CombatStances.Magic, 1, 20);
        Throw();
        Assert.Null(_combat.Targets.Info(Golem).ImperiledAt); // not on the strength of the throw alone
        Chat("Test Phial cast Imperil Other II on Golem");
        _host.RaiseAttackDone();
        Assert.NotNull(_combat.Targets.Info(Golem).ImperiledAt);
        Run(0.3);
        var sent = Take();
        Assert.Contains("CancelAttack", sent); // or the server's auto-repeat throws the rest
        Assert.Contains($"Wield {Wand:X} Held", sent);
        Hands(Wand, CombatStances.Magic);
        _host.RaiseAttackDone(0x36); // the cancel's own answer
        Run(1);
        Assert.Contains($"Cast 20 on {Golem:X}", Take());
        Assert.Equal(Wand, _combat.Settings.WandGuid);
    }

    [Fact]
    public void A_fighter_throws_two_different_phials_in_a_row_then_swings_with_the_shield_still_on()
    {
        const uint sword = 0x60000010, hot = 0x60000011, shield = 0x60000012;
        Item(sword, "Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon, held: true);
        Item(shield, "Shield", EquipMask.Shield, ItemType.Armor, held: true);
        Phials();
        Phials("Hot Phial", guid: hot);
        _combat.Settings.Imperil = _combat.Settings.Vuln = _combat.Settings.UseGrenades = true;
        Start(CombatType.Melee, SwordStance);
        Throw();
        Chat("You cast Imperil Other II on Golem");
        _host.RaiseAttackDone();
        Run(0.2);
        Assert.DoesNotContain(_host.Sent, s => s.StartsWith($"Wield {sword:X}") || s.StartsWith($"Move {shield:X}"));
        Throw(hot);
        Chat("Hot Phial cast Fire Vulnerability Other I on Golem, refreshing Fire Vulnerability Other I");
        _host.RaiseAttackDone();
        Run(0.2);
        Assert.Contains($"Wield {sword:X} MeleeWeapon", Take());
        Hands(sword, SwordStance);
        Run(1);
        Assert.Contains(Take(), s => s.StartsWith($"Attack {Golem:X}") && !s.EndsWith("missile"));
        Assert.Equal(sword, _combat.Settings.WeaponGuid);
    }

    [Fact]
    public void Throws_that_never_land_stop_after_three_and_the_spell_takes_over()
    {
        Phials();
        _combat.Settings.Imperil = _combat.Settings.UseGrenades = true;
        Start(CombatType.Caster, CombatStances.Magic, 1, 20);
        Throw();
        for (int n = 0; n < CombatModule.ThrowTries; n++)
        {
            if (n > 0) { Run(1); Assert.Contains(Take(), s => s.StartsWith("Attack")); }
            Chat("Golem resists your spell");
            _host.RaiseAttackDone();
        }
        Run(0.3);
        Hands(Wand, CombatStances.Magic);
        Run(1);
        var sent = Take();
        Assert.DoesNotContain(sent, s => s.StartsWith("Attack"));
        Assert.Contains($"Cast 1 on {Golem:X}", sent);
    }

    [Fact]
    public void An_unanswered_throw_sets_the_phials_aside()
    {
        Phials();
        _combat.Settings.Imperil = _combat.Settings.UseGrenades = true;
        Start(CombatType.Caster, CombatStances.Magic, 1, 20);
        Throw();
        Run(CombatModule.ThrowTimeout.TotalSeconds + 0.3);
        Hands(Wand, CombatStances.Magic);
        Run(1);
        Assert.Contains($"Cast 1 on {Golem:X}", Take());
        _host.RaiseUseDone();
        Run(5);
        Assert.DoesNotContain(Take(), s => s.Contains(Phial.ToString("X")));
    }

    [Theory]
    [InlineData("Hard Phial", 20f, false)]  // Alchemy too low
    [InlineData("Unknown Phial", 20f, false)]
    [InlineData("Test Phial", 38f, false)]  // out of throwing range
    [InlineData("Test Phial", 20f, true)]   // a wall
    public void A_phial_that_cannot_work_is_never_readied(string name, float x, bool wall)
    {
        Phials(name);
        _host.Find(Golem)!.Position = At(x);
        if (wall) _host.BehindWalls.Add(Golem);
        _combat.Settings.Imperil = _combat.Settings.UseGrenades = _combat.Settings.AllowDebuffFallback = true;
        Start(CombatType.Caster, CombatStances.Magic, 1, 20);
        _combat.Engage(_engine.Context, _host.Find(Golem)!);
        Run(3);
        var sent = Take();
        Assert.DoesNotContain(sent, s => s.StartsWith("Wield") || s.StartsWith("Attack"));
        Assert.Contains($"Cast 1 on {Golem:X}", sent);
    }

    [Fact]
    public void An_archers_last_phial_does_not_count_as_running_out_of_arrows()
    {
        Item(Bow, "Bow", EquipMask.MissileWeapon, ItemType.MissileWeapon, held: true, ammo: 1);
        Item(0x60000004, "Arrow", EquipMask.MissileAmmo, ItemType.MissileWeapon, held: true, stack: 50, ammo: 1);
        Phials(stack: 1);
        _combat.Settings.Imperil = _combat.Settings.UseGrenades = _combat.Settings.StopOnNoArrows = true;
        Start(CombatType.Archer, BowStance);
        Throw();
        _host.Remove(Phial);
        _host.CombatStance = CombatStances.NonCombat;
        Chat("You are out of ammunition!", ChatMessageType.System);
        _host.RaiseAttackDone();
        Chat("Test Phial cast Imperil Other II on Golem");
        Run(0.3);
        Assert.False(_combat.NeedArrows);
        Assert.Contains($"Wield {Bow:X} MissileWeapon", Take());
        Hands(Bow, BowStance);
        Run(2);
        Assert.Contains(Take(), s => s.StartsWith("Attack"));
        Assert.True(_engine.Running);
        Assert.Equal((Bow, "Arrow", 0), (_combat.Settings.BowGuid, _combat.Settings.Arrows, _combat.Stats.ArrowsUsed));
    }

    [Theory]
    [InlineData("Staff of Woe cast Imperil Other II on Golem", true, true)]
    [InlineData("Staff of Woe cast Imperil Other II on Golem, but it is surpassed by Imperil Other II", true, true)]
    [InlineData("Staff of Woe cast Imperil Other II on Golem", false, false)] // switched off
    [InlineData("Staff of Woe cast Imperil Other II on Golem King", true, false)]
    [InlineData("Someone cast Imperil Other II on Golem", true, false)]
    [InlineData("Golem resists your spell", true, false)]
    public void A_weapons_own_debuff_is_noticed_and_not_cast_again(string line, bool on, bool noticed)
    {
        Setup(on, 1);
        Assert.Contains($"Cast 1 on {Golem:X}", Take()); // the spell known is cast, the weapon's never is
        _host.RaiseUseDone(0x0402); // fizzled
        Chat(line);
        Assert.Equal(noticed, _combat.Targets.Info(Golem).ImperiledAt is not null);
        Run(0.2);
        Assert.Contains(noticed ? $"Cast 20 on {Golem:X}" : $"Cast 1 on {Golem:X}", Take());
    }

    private void Setup(bool on, uint imperil)
    {
        _combat.Settings.Imperil = true;
        _combat.Settings.TrackWeaponDebuffs = on;
        Start(CombatType.Caster, CombatStances.Magic, imperil, 20);
        _host.Find(Wand)!.Name = "Staff of Woe";
        _host.Appraisals[Wand] = new ItemAppraisal { Guid = Wand, Success = true, DataIds = { [Prop.Did.ProcSpell] = imperil == 1 ? 2u : 1u } };
        Run();
    }

    [Fact]
    public void A_weaker_weapon_debuff_does_not_replace_the_better_spell()
    {
        Setup(on: true, imperil: 2);
        _host.RaiseUseDone(0x0402);
        Chat("Staff of Woe cast Imperil Other I on Golem");
        Assert.Null(_combat.Targets.Info(Golem).ImperiledAt);
    }

    [Fact]
    public void The_held_weapon_is_appraised_only_when_its_debuffs_are_counted()
    {
        Start(CombatType.Caster, CombatStances.Magic, 20);
        Run(0.3);
        Assert.DoesNotContain($"Appraise {Wand:X}", Take());
        _host.RaiseUseDone();
        _combat.Settings.TrackWeaponDebuffs = true;
        Run(3);
        Assert.Single(Take(), s => s == $"Appraise {Wand:X}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_debuff_goes_through_a_wall_only_as_a_fallback(bool fallback)
    {
        _combat.Settings.Imperil = true;
        _combat.Settings.ExtraDebuffs = ["Corrosion"];
        Assert.True(MetaOptions.Set(_engine.Context, "AllowDebuffFallback", fallback.ToString()));
        Start(CombatType.Caster, CombatStances.Magic, 1, 20, 40);
        _combat.Engage(_engine.Context, _host.Find(Golem)!);
        _host.BehindWalls.Add(Golem);
        Run();
        Assert.Equal(fallback, Take().Contains($"Cast 1 on {Golem:X}"));
        if (!fallback) return;
        _host.RaiseUseDone();
        Run(3);
        Assert.DoesNotContain(Take(), s => s.StartsWith("Cast")); // Corrosion and the bolt are projectiles
        Assert.Null(_combat.Target);
    }

    [Fact]
    public void Shooting_at_walls_is_only_allowed_when_projectile_awareness_is_off()
    {
        _host.BehindWalls.Add(Golem);
        Start(CombatType.Caster, CombatStances.Magic, 20);
        Run(1);
        Assert.DoesNotContain(Take(), s => s.StartsWith("Cast"));
        Assert.True(MetaOptions.Set(_engine.Context, "UseProjectileAwareness", "False"));
        Run(1);
        Assert.Contains($"Cast 20 on {Golem:X}", Take());
    }

    [Fact]
    public void Spell_range_fudge_keeps_targets_inside_the_calculated_range()
    {
        _host.CombatSpellTable = _host.CombatSpellTable!.ToDictionary(p => p.Key, p => p.Value with { BaseRange = 5, RangePerSkill = 0.06f });
        _combat.Settings.DefaultDamage = DamageElement.Fire;
        _host.LootCharacter.Buffed[34] = 100; // 11 m, the monster stands at 10
        Start(CombatType.Caster, CombatStances.Magic, 20);
        Assert.Equal("0", MetaOptions.Get(_engine.Context, "SpellRangeFudge"));
        Assert.True(_combat.Targets.CanBeReached(_host.Find(Golem)!, _host.Player));
        Assert.True(MetaOptions.Set(_engine.Context, "SpellRangeFudge", "0.5"));
        Run();
        Assert.True(_combat.Targets.CanBeReached(_host.Find(Golem)!, _host.Player));
        Assert.True(MetaOptions.Set(_engine.Context, "SpellRangeFudge", "2"));
        Run(2.2);
        Assert.False(_combat.Targets.CanBeReached(_host.Find(Golem)!, _host.Player));
    }

    [Theory]
    [InlineData("0", 300, "Plain Arrow", "Plain Arrow")]
    [InlineData("1", 300, "Plain Arrow", "Raider Arrow")]
    [InlineData("2", 300, "Plain Arrow", "Currency Arrow")]
    [InlineData("3", 300, "Plain Arrow", "Currency Arrow")]
    [InlineData("3", 200, "Plain Arrow", "Plain Arrow")] // missile skill too low
    [InlineData("3", 300, "Fine Arrow", "Fine Arrow")]   // the usual ones are better
    public void Special_ammunition_is_chosen_only_when_asked_for(string option, int skill, string usual, string expected)
    {
        Item(Bow, "Bow", EquipMask.MissileWeapon, ItemType.MissileWeapon, held: true, ammo: 1);
        uint guid = 0x60000020;
        foreach (string name in new[] { "Raider Arrow", "Currency Arrow", "Plain Arrow", "Fine Arrow" })
            Item(guid++, name, EquipMask.MissileAmmo, ItemType.MissileWeapon, stack: 50, ammo: 1);
        _host.LootCharacter.Base[47] = skill;
        _combat.Settings.Arrows = usual;
        Assert.True(MetaOptions.Set(_engine.Context, "UseSpecialAmmo", option));
        Assert.False(MetaOptions.Set(_engine.Context, "UseSpecialAmmo", "4"));
        Start(CombatType.Archer, BowStance);
        Run();
        Assert.Equal(expected, _combat.WantedArrows());
        Assert.Contains(Take(), s => s.StartsWith($"Wield {_host.Objects.Single(o => o.Name == expected).Guid:X}"));
        Assert.Equal(usual, _combat.Settings.Arrows);
    }

    [Fact]
    public void Arc_choices_have_VTanks_meaning()
    {
        var s = _combat.Settings;
        Assert.True(MetaOptions.Set(_engine.Context, "UseArcs", "2")); // At Range
        Assert.True(s is { UseArcs: true, PreferArcs: false });
        Assert.True(MetaOptions.Set(_engine.Context, "UseArcs", "3")); // Yes
        Assert.True(s is { UseArcs: true, PreferArcs: true });
        Assert.Equal("3", MetaOptions.Get(_engine.Context, "UseArcs"));
    }

    [Fact]
    public void A_missing_or_broken_database_turns_the_phials_off_with_one_message()
    {
        Assert.NotNull(GameInfoDb.Load(Path.Combine(_folder, "nowhere")).Error);
        File.WriteAllText(Path.Combine(_folder, GameInfoDb.FileName), "2\r\nGrenadeOptions\r\n1\r\n");
        Phials();
        _combat.Settings.Imperil = _combat.Settings.UseGrenades = true;
        Start(CombatType.Caster, CombatStances.Magic, 1, 20);
        Run(2);
        Assert.Contains($"Cast 1 on {Golem:X}", Take());
        Assert.Single(_engine.LogLines, l => l.Text.Contains("Phials and special ammunition are off"));
    }
}
