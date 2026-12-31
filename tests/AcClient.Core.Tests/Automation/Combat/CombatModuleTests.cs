using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Character;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Automation.Combat;

public class CombatModuleTests
{
    private const uint Sword = 0x8000003E, Bow = 0x8000003F;
    private static readonly DateTime T0 = new(2026, 1, 1);

    private sealed class Rig
    {
        public readonly FakeBotHost Host = new();
        public readonly CombatModule Combat = new();
        public readonly BotEngine Engine;
        public DateTime Now = T0;

        public Rig(CombatType type = CombatType.Melee, Action<CombatSettings>? setup = null)
        {
            Engine = new BotEngine(Host, [Combat]);
            Engine.Macro.CombatType = type;
            Combat.Settings.PriorityByLevel = false; // on by itself; it would add an Appraise to what is sent
            setup?.Invoke(Combat.Settings);
            Combat.Targets.MonstersChanged();
            Engine.Start();
        }

        public WorldObject Monster(uint guid, string name, float x, float y, float z = 0) =>
            Host.Add(new WorldObject(guid)
            {
                Name = name,
                Type = ItemType.Creature,
                DescriptionFlags = ObjectDescriptionFlags.Attackable,
                Position = new Position(0xA9B40011, new Vector3(x, y, z), Quaternion.Identity),
            });

        public WorldObject Item(uint guid, string name, EquipMask valid, ItemType type, bool wielded = false, int stack = 0)
        {
            var o = new WorldObject(guid) { Name = name, Type = type, ContainerId = wielded ? 0 : FakeBotHost.Me, WielderId = wielded ? FakeBotHost.Me : 0 };
            o.Details.ValidLocations = valid;
            if (wielded) o.Details.CurrentWieldedLocation = valid;
            if (stack > 0) { o.Details.StackSize = stack; o.Details.MaxStackSize = 250; }
            return Host.Add(o);
        }

        public static void Wield(WorldObject o)
        {
            o.ContainerId = 0;
            o.WielderId = FakeBotHost.Me;
            o.Details.CurrentWieldedLocation = o.Details.ValidLocations;
        }

        /// <summary>Ticks the engine for <paramref name="seconds"/>, every 0.1 s.</summary>
        public void Run(double seconds = 0.1)
        {
            for (double t = 0; t < seconds - 1e-9; t += 0.1)
            {
                Now = Now.AddSeconds(0.1);
                Engine.Tick(Now);
            }
        }

        public List<string> Take()
        {
            var sent = Host.Sent.ToList();
            Host.Sent.Clear();
            return sent;
        }
    }

    private static MonsterEntry Listed(string name, int priority = 1, DamageElement element = DamageElement.Slashing, bool enabled = true) =>
        new() { Name = name, Priority = priority, Element = element, Enabled = enabled };

    [Theory]
    [InlineData(CombatType.Melee, EquipMask.Held, ItemType.Caster, "caster")]
    [InlineData(CombatType.Melee, EquipMask.MissileWeapon, ItemType.MissileWeapon, "archer")]
    [InlineData(CombatType.Archer, EquipMask.Held, ItemType.Caster, "caster")]
    [InlineData(CombatType.Caster, EquipMask.MeleeWeapon, ItemType.MeleeWeapon, "melee")]
    public void A_weapon_for_another_combat_type_is_warned_about_once(CombatType type, EquipMask slot, ItemType item, string fix)
    {
        var rig = new Rig(type, s => s.AttackAny = true);
        rig.Item(0x80000040, "Odd Weapon", slot, item, wielded: true);
        rig.Monster(0x80000100, "Drudge", 2, 0);
        rig.Run(20);
        var notice = Assert.Single(rig.Host.Notices, n => n.Contains("Odd Weapon"));
        Assert.Contains("/lt type " + fix, notice);
        Assert.Equal(type, rig.Engine.Macro.CombatType);

        // Started again without a change: said once more.
        rig.Engine.Stop();
        rig.Engine.Start();
        rig.Run(20);
        Assert.Equal(2, rig.Host.Notices.Count(n => n.Contains("Odd Weapon")));
    }

    [Theory]
    [InlineData(CombatType.Caster, EquipMask.Held, ItemType.Caster)]
    [InlineData(CombatType.Archer, EquipMask.MissileWeapon, ItemType.MissileWeapon)]
    [InlineData(CombatType.Melee, EquipMask.TwoHanded, ItemType.MeleeWeapon)]
    public void The_right_weapon_is_not_warned_about(CombatType type, EquipMask slot, ItemType item)
    {
        var rig = new Rig(type, s => s.AttackAny = true);
        rig.Item(0x80000040, "Good Weapon", slot, item, wielded: true);
        rig.Monster(0x80000100, "Drudge", 2, 0);
        rig.Run(10);
        Assert.DoesNotContain(rig.Host.Notices, n => n.Contains("/lt type"));
    }

    [Fact]
    public void A_wand_in_hand_with_a_sword_set_is_swapped_without_a_warning()
    {
        var rig = new Rig(CombatType.Melee, s => { s.AttackAny = true; s.WeaponGuid = Sword; });
        rig.Item(0x80000040, "Wand", EquipMask.Held, ItemType.Caster, wielded: true);
        rig.Item(Sword, "Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon);
        rig.Monster(0x80000100, "Drudge", 2, 0);
        rig.Run(5);
        Assert.DoesNotContain(rig.Host.Notices, n => n.Contains("/lt type"));
    }

    [Fact]
    public void Vtank_target_method_uses_angle_up_close_and_range_at_distance()
    {
        var rig = new Rig();
        var target = rig.Combat.Targets;
        var ctx = rig.Engine.Context;
        var nearby = rig.Monster(0x80000001, "East", 12, 10);
        var ahead = rig.Monster(0x80000002, "North", 10, 14);
        WorldObject? Pick() => target.FindBestTarget(rig.Host.Objects, rig.Host.Player, rig.Now);
        Assert.Same(nearby, Pick());
        Assert.True(MetaOptions.Set(ctx, "TargetSelectMethod", "3"));
        Assert.Same(ahead, Pick());
        Assert.True(MetaOptions.Set(ctx, "TargetSelectAngleRange", "0.01"));
        Assert.Same(nearby, Pick());
        Assert.True(MetaOptions.Set(ctx, "AttackMinimumDistance", ".01"));
        Assert.Same(ahead, Pick());
        Assert.True(MetaOptions.Set(ctx, "AttackMinimumDistance", "0"));
        Assert.Same(nearby, Pick());
    }

    [Fact]
    public void Imported_approach_distance_closes_before_firing_and_releases_steering()
    {
        var rig = Caster();
        Assert.True(MetaOptions.Set(rig.Engine.Context, "ApproachDistance", "0.0125"));
        rig.Run();
        Assert.True(rig.Host.FakeSteering.Running);
        Assert.DoesNotContain(rig.Host.Sent, s => s.StartsWith("Cast"));
        rig.Host.PlacePlayer(new Position(0xA9B40011, new Vector3(13, 10, 0), Quaternion.Identity));
        rig.Run(.2);
        Assert.False(rig.Host.FakeSteering.Running);
        Assert.Contains("Cast 21 on 80000001", rig.Take());
    }

    [Fact]
    public void Vtank_hunt_skill_margin_and_arc_mode_choose_the_best_castable_spell()
    {
        var rig = Caster();
        var ctx = rig.Engine.Context;
        rig.Host.LootCharacter.Buffed[34] = 115;
        Assert.True(MetaOptions.Set(ctx, "SpellDiffExcessThreshold-Hunt", "25"));
        Assert.True(MetaOptions.Set(ctx, "UseArcs", "2"));
        Assert.False(MetaOptions.Set(ctx, "UseArcs", "4"));
        Assert.Equal("2", MetaOptions.Get(ctx, "UseArcs"));
        rig.Run();
        Assert.Contains("Cast 22 on 80000001", rig.Take());
    }

    [Fact]
    public void Ghost_exclusion_is_local_and_a_fresh_health_update_clears_it()
    {
        var rig = Caster(s => { s.DeleteGhostMonsters = true; s.GhostMonsterSpellAttemptCount = 1; });
        rig.Run();
        rig.Host.RaiseUseDone();
        rig.Run(.2);
        Assert.Null(rig.Combat.Target);
        Assert.NotNull(rig.Host.Find(0x80000001));
        rig.Host.RaiseHealth(0x80000001, .7f);
        rig.Run(.7);
        Assert.NotNull(rig.Combat.Target);
    }

    [Fact]
    public void Vtank_blacklist_count_and_timeout_are_enforced()
    {
        var rig = Caster();
        var ctx = rig.Engine.Context;
        Assert.True(MetaOptions.Set(ctx, "BlacklistMonsterAttemptCount", "2"));
        Assert.True(MetaOptions.Set(ctx, "BlacklistMonsterTimeoutSeconds", "180"));
        var info = rig.Combat.Targets.Info(0x80000001);
        info.Misses = 1;
        Assert.False(rig.Combat.Targets.CheckBlacklist(info, rig.Now));
        info.Misses++;
        Assert.True(rig.Combat.Targets.CheckBlacklist(info, rig.Now));
        Assert.Equal(rig.Now.AddSeconds(180), info.BlacklistedUntil);
    }

    [Fact]
    public void Jiggle_releases_strafe_when_the_macro_pauses()
    {
        var rig = Caster(s => s.DoJiggle = true);
        rig.Run();
        rig.Host.RaiseUseDone();
        Assert.NotEqual(0, rig.Host.NavStrafeDirection);
        rig.Engine.Pause();
        Assert.Equal(0, rig.Host.NavStrafeDirection);
    }

    [Fact]
    public void Vtank_debuff_by_priority_keeps_the_higher_priority_target()
    {
        var rig = Caster(s => { s.Imperil = true; s.Monsters[0].Priority = 5; });
        var lower = rig.Monster(0x80000002, "Other", 10, 11);
        rig.Combat.Targets.Info(0x80000001).ImperiledAt = rig.Now;
        WorldObject? Pick() => rig.Combat.Targets.FindBestTarget(rig.Host.Objects, rig.Host.Player, rig.Now);
        Assert.True(MetaOptions.Set(rig.Engine.Context, "DebuffEachFirst", "2"));
        Assert.Equal(0x80000001u, Pick()?.Guid);
        Assert.True(MetaOptions.Set(rig.Engine.Context, "DebuffEachFirst", "3"));
        Assert.Same(lower, Pick());
    }

    [Fact]
    public void Monster_specific_equipment_overrides_the_loadout_only_when_owned_and_compatible()
    {
        var rig = new Rig(setup: s => s.Monsters.Add(new MonsterEntry
            { Name = "Golem", PrimaryGuid = 0x80000012, SecondaryGuid = 0x80000013 }));
        rig.Item(0x80000011, "Default", EquipMask.MeleeWeapon, ItemType.MeleeWeapon, wielded: true);
        var sword = rig.Item(0x80000012, "Chosen", EquipMask.MeleeWeapon, ItemType.MeleeWeapon);
        rig.Item(0x80000013, "Shield", EquipMask.Shield, ItemType.Armor);
        rig.Monster(0x80000001, "Golem", 12, 10);
        rig.Run();
        Assert.Contains("Wield 80000012 MeleeWeapon", rig.Take());
        Rig.Wield(sword);
        rig.Run(.8);
        Assert.Contains("Wield 80000013 Shield", rig.Take());
        Assert.Equal(0x80000011u, rig.Combat.Settings.WeaponGuid);
    }

    [Fact]
    public void Auto_power_prefers_thrust_for_piercing_on_a_dual_damage_sword()
    {
        var rig = new Rig(setup: s =>
        {
            s.AutoAttackPower = true;
            s.Monsters.Add(Listed("Golem", element: DamageElement.Piercing));
        });
        rig.Host.CombatStance = Sword;
        var blade = rig.Item(0x80000011, "Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon, wielded: true);
        rig.Host.Appraisals[blade.Guid] = new ItemAppraisal().WithProfiles(weapon:
            new WeaponProfile((uint)(DamageType.Slash | DamageType.Pierce), 0, 0, 0, 0, 0, 0, 0, 0));
        rig.Monster(0x80000001, "Golem", 12, 10);
        rig.Run();
        Assert.Contains("Attack 80000001 Medium 0.49", rig.Take());
    }

    [Fact]
    public void Minimum_ring_targets_is_inclusive_and_the_ghost_alias_is_shared()
    {
        var rig = Caster(s => s.UseRings = true);
        var ctx = rig.Engine.Context;
        Assert.True(MetaOptions.Set(ctx, "DeleteGhostMonsterByHPTracker", "true"));
        Assert.Equal("True", MetaOptions.Get(ctx, "DeleteGhostMonstersByHPTracker"));
        Assert.True(MetaOptions.Set(ctx, "MinimumRingTargets", "1"));
        rig.Run();
        Assert.Contains("Cast 24 on 80000001", rig.Take());
    }

    [Fact]
    public void Peace_retry_count_bounds_requests_before_a_weapon_change()
    {
        var rig = new Rig();
        rig.Host.CombatStance = Sword;
        var item = rig.Item(0x80000011, "Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon);
        rig.Combat.Settings.WeaponGuid = item.Guid;
        Assert.True(MetaOptions.Set(rig.Engine.Context, "DropToPeaceModeRetryCount", "2"));
        rig.Monster(0x80000001, "Golem", 12, 10);
        rig.Run(.9);
        Assert.Equal(["QueryHealth 80000001", "CombatMode NonCombat", "CombatMode NonCombat", "Wield 80000011 MeleeWeapon"], rig.Take());
    }

    [Fact]
    public void Recklessness_limits_power_for_trained_characters()
    {
        var rig = new Rig();
        rig.Host.CombatStance = Sword;
        rig.Host.Training[50] = SkillTraining.Trained;
        Assert.True(MetaOptions.Set(rig.Engine.Context, "UseRecklessness", "true"));
        rig.Monster(0x80000001, "Golem", 12, 10);
        rig.Run();
        Assert.Contains("Attack 80000001 Medium 0.89", rig.Take());
    }

    // ------------------------------------------------------------------ targeting

    [Fact]
    public void Exact_then_longest_prefix_then_default_apply_to_damage_debuffs_and_priority()
    {
        var rig = new Rig(setup: s =>
        {
            s.DefaultDamage = DamageElement.Lightning;
            s.Monsters.AddRange([
                new() { Name = "<DEFAULT>", UseDefaultDamage = true, Yield = false, Priority = 0 },
                new() { Name = "Fallen", Prefix = true, Element = DamageElement.Fire, Priority = 10 },
                new() { Name = "Fallen Mite", Prefix = true, Priority = 27, Vuln = false, Range = 9, Ring = false },
                Listed("Fallen Mite Scout", 52, DamageElement.Cold)
            ]);
        });
        var targets = rig.Combat.Targets;
        var scout = rig.Monster(0x80000001, "Fallen Mite Scout", 18, 10);
        var mite = rig.Monster(0x80000002, "FALLEN MITE Queen", 15, 10);
        var other = rig.Monster(0x80000003, "Rift", 12, 10);
        Assert.Equal(4, rig.Combat.Settings.Monsters.Count);
        Assert.Null(targets.ExactEntry("Fallen Mite Queen"));
        Assert.Equal(DamageElement.Cold, targets.Element(scout));
        Assert.Equal(27, targets.Priority(mite));
        Assert.False(targets.CanVuln(mite));
        Assert.False(targets.CanYield(other));
        Assert.Equal(DamageElement.Lightning, targets.Element(other));
        Assert.Same(scout, targets.FindBestTarget(rig.Host.Objects, rig.Host.Player, T0));
        var again = new CombatModule();
        _ = new BotEngine(new FakeBotHost(), [again], BotProfile.FromJson(rig.Engine.Save().ToJson()));
        Assert.Equal(27, again.Targets.Priority(mite));
        Assert.Equal(9, again.Targets.Entry(mite.Name)!.Range);
        Assert.False(again.Targets.Entry(mite.Name)!.Ring);
        Assert.Null(again.Targets.Entry(mite.Name)!.Streak);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 3)]
    public void Explicit_exclusion_and_range_survive_attack_any_retaliation_and_long_range_debuffs(bool never, double range)
    {
        var rig = new Rig(CombatType.Caster, s =>
        {
            s.AttackAny = s.Vuln = true;
            s.VulnRange = 60;
            s.Monsters.Add(new MonsterEntry { Name = "Sniper", NeverAttack = never, Range = range });
        });
        var target = rig.Monster(0x80000001, "Sniper", 15, 10);
        var targets = rig.Combat.Targets;
        targets.Info(target.Guid).Dangerous = true;
        Assert.False(targets.AnyTarget(rig.Host.Objects, rig.Host.Player, T0));
        Assert.Null(targets.FindNonDebuffedTarget(rig.Host.Objects, rig.Host.Player, T0, 60));
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouWereHit, "Sniper", DamageType.Pierce, 0.1, 10));
        rig.Run(0.6);
        Assert.Null(rig.Combat.Target);
        Assert.Empty(rig.Take());
    }

    [Fact]
    public void Picks_the_highest_priority_monster_in_range_then_the_nearest()
    {
        var rig = new Rig(setup: s =>
        {
            s.AutoAddMonster = false;
            s.Monsters.AddRange([Listed("Drudge Skulker"), Listed("Banderling Scout", priority: 3), Listed("Mosswart", enabled: false)]);
        });
        var player = rig.Host.Player;
        rig.Monster(0x80000001, "Drudge Skulker", 14, 10);   // 4 m
        rig.Monster(0x80000002, "Drudge Skulker", 12, 10);   // 2 m
        rig.Monster(0x80000003, "Banderling Scout", 30, 10); // 20 m, priority 3
        rig.Monster(0x80000004, "Banderling Scout", 80, 10); // out of range
        rig.Monster(0x80000005, "Mosswart", 11, 10);         // disabled
        rig.Monster(0x80000006, "Olthoi", 11, 11);           // not on the list

        var best = rig.Combat.Targets.FindBestTarget(rig.Host.Objects, player, T0);
        Assert.Equal(0x80000003u, best!.Guid);

        rig.Host.Remove(0x80000003);
        Assert.Equal(0x80000002u, rig.Combat.Targets.FindBestTarget(rig.Host.Objects, player, T0)!.Guid);

        rig.Combat.Settings.AttackAny = true;
        Assert.Equal(0x80000005u, rig.Combat.Targets.FindBestTarget(rig.Host.Objects, player, T0)!.Guid);
    }

    [Fact]
    public void Prefers_vulned_monsters_and_skips_players_pets_dead_and_off_ground()
    {
        var rig = new Rig(setup: s => { s.AttackAny = true; s.AttackGroundOnly = true; });
        var player = rig.Host.Player;
        rig.Host.Add(new WorldObject(0x50000002) { Name = "Someone", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable, Position = player!.Position });
        var pet = rig.Monster(0x80000001, "Pet", 11, 10); pet.Details.PetOwner = 0x50000002;
        rig.Monster(0x80000002, "High", 11, 10, z: 5);
        rig.Monster(0x80000003, "Near", 12, 10);
        rig.Monster(0x80000004, "Far", 20, 10);

        Assert.Equal(0x80000003u, rig.Combat.Targets.FindBestTarget(rig.Host.Objects, player, T0)!.Guid);
        rig.Combat.Targets.Info(0x80000004).Vulns[DamageElement.Fire] = T0;
        Assert.Equal(0x80000004u, rig.Combat.Targets.FindBestTarget(rig.Host.Objects, player, T0)!.Guid);
        rig.Combat.Targets.Info(0x80000004).Health = 0;
        Assert.Equal(0x80000003u, rig.Combat.Targets.FindBestTarget(rig.Host.Objects, player, T0)!.Guid);
    }

    // ------------------------------------------------------------------ melee

    [Fact]
    public void Melee_takes_the_stance_then_attacks_and_keeps_attacking_until_the_target_dies()
    {
        var rig = new Rig(setup: s => { s.Monsters.Add(Listed("Drudge Skulker")); s.AttackHeight = AttackHeight.High; s.AttackPower = 0.5f; });
        rig.Monster(0x80000001, "Drudge Skulker", 12, 10);
        rig.Monster(0x80000002, "Drudge Skulker", 15, 10);

        rig.Run();
        Assert.Equal(MacroState.Combat, rig.Engine.State);
        Assert.Equal(["QueryHealth 80000001", "CombatMode Melee"], rig.Take());

        // The server takes its time: the mode is asked again until the stance shows.
        rig.Run(0.8);
        Assert.Equal(["CombatMode Melee"], rig.Take());
        rig.Host.CombatStance = Sword;
        rig.Run(1.2);
        Assert.Equal(["Attack 80000001 High 0.50"], rig.Take());

        // Nothing more until the attack is done (or the retry time passes with no result).
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouHit, "Drudge Skulker", DamageType.Slash, 0.1, 12));
        rig.Run(1);
        Assert.Empty(rig.Take());
        rig.Host.RaiseAttackDone();
        rig.Run(0.6);
        Assert.Equal(["Attack 80000001 High 0.50"], rig.Take());

        // Killed: on to the next one.
        rig.Host.RaiseHealth(0x80000001, 0);
        rig.Run(0.6);
        Assert.Equal(["QueryHealth 80000002", "Attack 80000002 High 0.50"], rig.Take());
        Assert.Equal(0x80000002u, rig.Combat.Target!.Guid);

        // It went away: nothing left, combat lets go.
        rig.Host.Remove(0x80000002);
        rig.Run(0.3);
        Assert.Null(rig.Combat.Target);
        Assert.Equal(MacroState.Idle, rig.Engine.State);
    }

    [Fact]
    public void Melee_retries_an_attack_that_came_to_nothing_and_drops_a_target_that_never_answers()
    {
        var rig = new Rig(setup: s => s.AttackAny = true);
        rig.Host.CombatStance = Sword;
        rig.Monster(0x80000001, "Drudge", 12, 10);
        rig.Run();
        Assert.Contains("Attack 80000001 Medium 1.00", rig.Take());
        rig.Run(3.1);
        Assert.Equal(["Attack 80000001 Medium 1.00"], rig.Take());
        rig.Run(2.5); // five seconds with no progress: let it go, then look again
        Assert.Contains("QueryHealth 80000001", rig.Take());
    }

    [Fact]
    public void Melee_equips_the_weapon_and_shield_before_fighting()
    {
        var rig = new Rig(setup: s => s.AttackAny = true);
        var sword = rig.Item(0x60000001, "Long Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon);
        var shield = rig.Item(0x60000002, "Kite Shield", EquipMask.Shield, ItemType.Armor);
        rig.Combat.Settings.WeaponGuid = sword.Guid;
        rig.Combat.Settings.ShieldGuid = shield.Guid;
        rig.Monster(0x80000001, "Drudge", 12, 10);

        rig.Run();
        Assert.Equal(["QueryHealth 80000001", "Wield 60000001 MeleeWeapon"], rig.Take());
        rig.Run(2.1);
        Assert.Equal(["Wield 60000001 MeleeWeapon"], rig.Take()); // retried
        Rig.Wield(sword);
        rig.Run(0.8);
        Assert.Equal(["Wield 60000002 Shield"], rig.Take());
        Rig.Wield(shield);
        rig.Run(0.8);
        Assert.Equal(["CombatMode Melee"], rig.Take());
    }

    [Fact]
    public void Auto_switch_equips_the_weapon_for_the_monsters_element()
    {
        var rig = new Rig(setup: s => { s.Monsters.Add(Listed("Golem", element: DamageElement.Fire)); s.AutoSwitch = true; });
        var plain = rig.Item(0x60000001, "Long Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon, wielded: true);
        var fire = rig.Item(0x60000002, "Flaming Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon);
        rig.Combat.Settings.WeaponGuid = plain.Guid;
        rig.Combat.Settings.ElementWeapons[DamageElement.Fire] = fire.Guid;
        rig.Monster(0x80000001, "Golem", 12, 10);
        rig.Run();
        Assert.Contains("Wield 60000002 MeleeWeapon", rig.Take());
    }

    [Fact]
    public void Picks_up_the_wielded_weapon_as_the_default()
    {
        var rig = new Rig(setup: s => s.AttackAny = true);
        rig.Host.CombatStance = Sword;
        rig.Item(0x60000001, "Long Sword", EquipMask.MeleeWeapon, ItemType.MeleeWeapon, wielded: true);
        rig.Monster(0x80000001, "Drudge", 12, 10);
        rig.Run();
        Assert.Equal(0x60000001u, rig.Combat.Settings.WeaponGuid);
        Assert.Contains("Attack 80000001 Medium 1.00", rig.Take());
    }

    [Fact]
    public void Switches_to_a_better_target_after_an_attack()
    {
        var rig = new Rig(setup: s => s.Monsters.AddRange([Listed("Drudge"), Listed("Boss", priority: 4)]));
        rig.Host.CombatStance = Sword;
        rig.Monster(0x80000001, "Drudge", 12, 10);
        rig.Run();
        rig.Take();
        rig.Monster(0x80000002, "Boss", 20, 10);
        rig.Host.RaiseAttackDone();
        rig.Run(0.6);
        Assert.Equal(0x80000002u, rig.Combat.Target!.Guid);
        Assert.Contains("Attack 80000002 Medium 1.00", rig.Take());
    }

    [Fact]
    public void A_heal_interrupting_combat_cancels_the_swing_and_keeps_the_target()
    {
        var healer = new HealProbe();
        var host = new FakeBotHost { CombatStance = Sword };
        var combat = new CombatModule();
        combat.Settings.AttackAny = true;
        var engine = new BotEngine(host, [combat, healer]);
        engine.Start();
        host.Add(new WorldObject(0x80000001) { Name = "Drudge", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable, Position = new Position(0xA9B40011, new Vector3(12, 10, 0), Quaternion.Identity) });
        engine.Tick(T0);
        Assert.Contains("Attack 80000001 Medium 1.00", host.Sent);
        healer.Wants = true;
        engine.Tick(T0.AddSeconds(0.2));
        Assert.Equal(MacroState.Healing, engine.State);
        Assert.Equal("CancelAttack", host.Sent[^1]);
        Assert.Equal(0x80000001u, combat.Target!.Guid);
    }

    private sealed class HealProbe : BotModule
    {
        public bool Wants;
        public override MacroState State => MacroState.Healing;
        public override int Priority => 100;
        public override bool WantsControl(BotContext ctx) => Wants;
        public override BotStatus Tick(BotContext ctx) => BotStatus.Running;
    }

    // ------------------------------------------------------------------ archer

    [Fact]
    public void Archer_reloads_when_out_of_arrows_and_stops_when_there_are_none_left()
    {
        var rig = new Rig(CombatType.Archer, s => { s.AttackAny = true; s.StopOnNoArrows = true; s.MissileAccuracy = 0.8f; });
        rig.Host.CombatStance = Bow;
        var bow = rig.Item(0x60000001, "Longbow", EquipMask.MissileWeapon, ItemType.MissileWeapon, wielded: true);
        var arrows = rig.Item(0x60000002, "Arrow", EquipMask.MissileAmmo, ItemType.MissileWeapon, wielded: true, stack: 1);
        var spare = rig.Item(0x60000003, "Arrow", EquipMask.MissileAmmo, ItemType.MissileWeapon, stack: 100);
        rig.Monster(0x80000001, "Drudge", 20, 10);

        rig.Run();
        Assert.Equal(["QueryHealth 80000001", "Attack 80000001 Medium 0.80 missile"], rig.Take());
        Assert.Equal("Arrow", rig.Combat.Settings.Arrows);

        // The last arrow flew: the stack is gone and the bow shows no ammo.
        rig.Host.Remove(arrows.Guid);
        rig.Host.CombatStance = CombatStances.BowNoAmmo;
        rig.Host.RaiseAttackDone();
        rig.Run(0.2);
        Assert.Equal(["Wield 60000003 MissileAmmo"], rig.Take());
        Rig.Wield(spare);
        rig.Host.CombatStance = Bow;
        rig.Run(0.8);
        Assert.Equal(["Attack 80000001 Medium 0.80 missile"], rig.Take());
        Assert.Equal(1, rig.Combat.Stats.ArrowsUsed);

        // Out again, and nothing in the packs: the macro stops.
        rig.Host.Remove(spare.Guid);
        rig.Host.Say(new ChatLine(ChatMessageType.System, "", "You are out of ammunition!"));
        rig.Run(1.5);
        Assert.False(rig.Engine.Running);
        Assert.Contains(rig.Host.Notices, n => n.Contains("Out of Arrow"));
        _ = bow;
    }

    // ------------------------------------------------------------------ caster

    private static Dictionary<uint, SpellInfo> Spells(params (uint Id, string Name, MagicSchool School, uint Category, int Level)[] spells) =>
        spells.ToDictionary(s => s.Id, s => new SpellInfo(s.Id, s.Name, "", s.School, 0, s.Category,
            s.School == MagicSchool.War ? SpellFlags.Resistable | SpellFlags.Projectile : SpellFlags.Resistable,
            10, (uint)(s.Level * 50), SpellType.Enchantment, 0x10, 0, s.Level, []));

    private static readonly Dictionary<uint, SpellInfo> Book = Spells(
        (1, "Imperil Other I", MagicSchool.Life, 100, 1),
        (2, "Imperil Other II", MagicSchool.Life, 100, 2),
        (3, "Gossamer Flesh", MagicSchool.Life, 100, 7),
        (10, "Fire Vulnerability Other I", MagicSchool.Life, 101, 1),
        (20, "Flame Bolt I", MagicSchool.War, 102, 1),
        (21, "Flame Bolt II", MagicSchool.War, 102, 2),
        (22, "Flame Arc I", MagicSchool.War, 103, 1),
        (23, "Flame Streak II", MagicSchool.War, 106, 2),
        (24, "Ring of Fire II", MagicSchool.War, 107, 2),
        (30, "Force Bolt I", MagicSchool.War, 104, 1),
        (40, "Corrosion I", MagicSchool.Void, 105, 1));

    private static Rig Caster(Action<CombatSettings>? setup = null, params uint[] known)
    {
        var rig = new Rig(CombatType.Caster, s => { s.Monsters.Add(Listed("Golem", element: DamageElement.Fire)); setup?.Invoke(s); });
        rig.Host.CombatSpellTable = Book;
        rig.Host.Spellbook.Reset(known.Length > 0 ? known : Book.Keys, []);
        rig.Host.CombatStance = CombatStances.Magic;
        rig.Item(0x60000001, "Wand", EquipMask.Held, ItemType.Caster, wielded: true);
        rig.Monster(0x80000001, "Golem", 15, 10);
        return rig;
    }

    [Fact]
    public void Spell_shape_overrides_apply_per_target_and_never_exclusions_prevent_rings()
    {
        Rig Setup(bool ring, bool streak) => Caster(s =>
        {
            s.UseRings = !ring;
            s.UseStreaks = !streak;
            s.RingNum = 0;
            s.RingRange = 10;
            s.Monsters[0].Ring = ring;
            s.Monsters[0].Streak = streak;
            s.Monsters.Add(new MonsterEntry { Name = "Avoid", NeverAttack = true });
        }, 21, 23, 24);
        var rig = Setup(false, true);
        rig.Run();
        Assert.Contains("Cast 23 on 80000001", rig.Take());
        rig = Setup(true, false);
        rig.Run();
        Assert.Contains("Cast 24 on 80000001", rig.Take());
        rig = Setup(true, false);
        rig.Monster(0x80000002, "Avoid", 14, 10);
        rig.Run();
        Assert.Contains("Cast 21 on 80000001", rig.Take());
    }

    [Theory]
    [InlineData(1, 400, "Cast 2 on 80000001")]
    [InlineData(2, 400, "UseWith 60000001 80000001")]
    [InlineData(2, 150, "Cast 2 on 80000001")]
    public void Debuff_selection_compares_book_skill_and_held_wand_spellcraft(int mode, int craft, string expected)
    {
        var rig = Caster(s => s.Imperil = true, 2u, 20u);
        rig.Host.LootCharacter.Buffed[33] = 250;
        rig.Host.Appraisals[0x60000001] = new ItemAppraisal
        {
            Guid = 0x60000001, Success = true, DataIds = { [Prop.Did.Spell] = 1 },
            Ints = { [Prop.Int.ItemSpellcraft] = craft, [Prop.Int.ItemCurMana] = 1000 }
        };
        Assert.True(MetaOptions.Set(rig.Engine.Context, "DebuffSelectionMethod", mode.ToString()));
        Assert.False(MetaOptions.Set(rig.Engine.Context, "DebuffSelectionMethod", "3"));
        rig.Run();
        Assert.Contains(expected, rig.Take());
        rig.Host.RaiseUseDone();
        Assert.NotNull(rig.Combat.Targets.Info(0x80000001).ImperiledAt);
    }

    [Fact]
    public void Debuff_wand_failure_falls_back_to_a_known_lower_tier()
    {
        var rig = Caster(s => s.Imperil = true, 1u, 20u);
        rig.Host.Find(0x60000001)!.Details.SpellId = 2;
        rig.Run();
        Assert.Contains("UseWith 60000001 80000001", rig.Take());
        rig.Host.RaiseUseDone(0x0401);
        rig.Run(2.1);
        Assert.Contains("Cast 1 on 80000001", rig.Take());
    }

    [Fact]
    public void An_unanswered_debuff_wand_does_not_stall_the_next_spell()
    {
        var rig = Caster(s => s.Imperil = true, 1u, 20u);
        rig.Host.Find(0x60000001)!.Details.SpellId = 2;
        rig.Run();
        Assert.Contains("UseWith 60000001 80000001", rig.Take());
        rig.Run(8.5);
        Assert.Contains("Cast 1 on 80000001", rig.Take());
    }

    [Fact]
    public void Empty_or_unconfigured_wands_cannot_supply_a_debuff()
    {
        var rig = Caster(s => s.Imperil = true, 1u, 20u);
        rig.Host.Find(0x60000001)!.Details.SpellId = 2;
        rig.Host.Appraisals[0x60000001] = new ItemAppraisal
        {
            Guid = 0x60000001, Success = true, Ints = { [Prop.Int.ItemCurMana] = 0 }
        };
        rig.Item(0x60000002, "Other", EquipMask.Held, ItemType.Caster).Details.SpellId = 2;
        rig.Run();
        Assert.Contains("Cast 1 on 80000001", rig.Take());
    }

    [Fact]
    public void Caster_imperils_and_vulns_then_casts_the_best_bolt_of_the_monsters_element()
    {
        var rig = Caster(s => { s.Imperil = true; s.Vuln = true; s.VulnLevel = 6; }, 1, 2, 3, 10, 20, 21, 30);
        rig.Run();
        Assert.Equal(["QueryHealth 80000001", "Cast 2 on 80000001"], rig.Take()); // Gossamer Flesh is level 7
        Assert.True(rig.Engine.Context.Busy);
        rig.Host.Say(new ChatLine(ChatMessageType.Magic, "", "You cast Imperil Other II on Golem, and reduce its armor."));
        rig.Host.RaiseUseDone();
        rig.Run(0.2);
        Assert.Equal(["Cast 10 on 80000001"], rig.Take());
        rig.Host.RaiseUseDone();
        rig.Run(0.2);
        Assert.Equal(["Cast 21 on 80000001"], rig.Take());
        Assert.True(rig.Combat.Targets.IsVulnedTo(rig.Combat.Targets.Info(0x80000001), DamageElement.Fire, rig.Now));
        rig.Host.Say(new ChatLine(ChatMessageType.Magic, "", "You burn Golem for 40 points with Flame Bolt II."));
        rig.Host.RaiseUseDone();
        rig.Run(0.2);
        Assert.Equal(["Cast 21 on 80000001"], rig.Take());
    }

    [Fact]
    public void Caster_retries_a_resisted_debuff_and_uses_arcs_on_far_targets()
    {
        var rig = Caster(s => { s.Imperil = true; s.UseArcs = true; s.ArcRange = 3; }, 1, 2, 3, 10, 20, 22, 30);
        rig.Run();
        Assert.Equal(["QueryHealth 80000001", "Cast 3 on 80000001"], rig.Take());
        rig.Host.Say(new ChatLine(ChatMessageType.Magic, "", "Golem resists your spell"));
        rig.Host.RaiseUseDone();
        rig.Run(0.2);
        Assert.Equal(["Cast 3 on 80000001"], rig.Take());
        rig.Host.RaiseUseDone(); // landed (no resist)
        rig.Run(0.2);
        Assert.Equal(["Cast 22 on 80000001"], rig.Take()); // arc I beats bolt I at 5 m (arc range 3)
    }

    [Fact]
    public void Caster_drops_a_target_that_is_out_of_range_or_never_hit_and_blacklists_it()
    {
        var rig = Caster();
        rig.Run();
        Assert.Contains("Cast 21 on 80000001", rig.Take());
        for (int i = 0; i < 3; i++)
        {
            rig.Host.RaiseUseDone();
            rig.Run(0.2);
        }
        Assert.Equal(3, rig.Take().Count);
        rig.Host.RaiseUseDone(); // the fourth cast that never did anything
        rig.Run(0.2);
        Assert.True(rig.Combat.Targets.Info(0x80000001).BlacklistedUntil > rig.Now);
        Assert.Null(rig.Combat.Target);

        rig.Host.Find(0x80000001)!.Position = new Position(0xA9B40011, new Vector3(15, 10, 0), Quaternion.Identity);
        rig.Combat.Targets.Info(0x80000001).BlacklistedUntil = default;
        rig.Run(0.2);
        rig.Take();
        rig.Host.RaiseUseDone(0x0406); // "Your target is out of range!"
        Assert.Null(rig.Combat.Target);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_a_kill_nothing_is_sent_until_the_server_ends_the_cast(bool answered)
    {
        var rig = Caster();
        rig.Run();
        Assert.Contains("Cast 21 on 80000001", rig.Take());
        rig.Monster(0x80000002, "Golem", 6, 5);
        rig.Host.RaiseHealth(0x80000001, 0); // the bolt lands while the cast's recovery is still going
        rig.Host.Find(0x80000001)!.Position = null;
        rig.Run(1);
        Assert.DoesNotContain(rig.Take(), s => s.StartsWith("Cast"));
        Assert.True(rig.Engine.Context.Busy); // holds looting and healing off too
        if (answered)
        {
            rig.Host.RaiseUseDone();
            rig.Run(0.2);
        }
        else rig.Run(8); // no answer ever came: not stuck
        Assert.Contains("Cast 21 on 80000002", rig.Take());
    }

    private static void Assessed(Rig rig, uint guid, int level) =>
        rig.Host.Appraisals[guid] = new ItemAppraisal { Guid = guid, Success = true, Ints = { [25] = level } };

    [Fact]
    public void A_much_tougher_newcomer_is_assessed_and_fought_next()
    {
        var rig = Caster(s => s.PriorityByLevel = true);
        rig.Run();
        Assessed(rig, 0x80000001, 100);
        rig.Run(1);
        rig.Take();
        rig.Monster(0x80000002, "Shou-jen", 14, 5);
        rig.Monster(0x80000003, "Mite", 6, 5);
        rig.Run(1.5);
        Assert.Equal(["Appraise 80000002", "Appraise 80000003"], rig.Take().Where(s => s.StartsWith("Appraise")).Order());
        Assessed(rig, 0x80000002, 160);
        Assessed(rig, 0x80000003, 110); // tougher, but not much
        rig.Run(1);
        Assert.Equal([1, 2, 1], new[] { "Golem", "Shou-jen", "Mite" }.Select(n => rig.Combat.Targets.ExactEntry(n)!.Priority));
        Assert.Equal(0x80000001u, rig.Combat.Target!.Guid); // the cast under way ends first
        rig.Host.RaiseUseDone();
        rig.Run(0.2);
        Assert.Equal(0x80000002u, rig.Combat.Target!.Guid);
    }

    [Fact]
    public void Priorities_set_by_hand_stay_and_beat_the_ones_by_level()
    {
        var rig = new Rig(setup: s => s.Monsters.AddRange([
            new() { Name = "Cow", Level = 5 }, new() { Name = "Fiun", Level = 100 }, new() { Name = "Olthoi", Level = 200 },
            new() { Name = "Mine", Level = 50, Priority = 3, PriorityByHand = true }, new() { Name = "Old", Priority = 9 }, new() { Name = "Unmet" }]));
        int[] Priorities() => rig.Combat.Settings.Monsters.Select(m => m.Priority).ToArray();
        rig.Combat.Settings.PriorityByLevel = true;
        rig.Combat.RankByLevel();
        Assert.Equal([1, 2, 2, 3, 9, 1], Priorities()); // Olthoi would be 3, but by hand wins
        rig.Combat.Settings.PriorityByLevel = false;
        rig.Combat.RankByLevel();
        Assert.Equal([1, 1, 1, 3, 9, 1], Priorities());
    }

    [Fact]
    public void A_monster_that_never_shows_its_level_is_not_assessed_forever()
    {
        var rig = Caster(s => s.PriorityByLevel = true);
        rig.Run(60);
        Assert.Equal(3, rig.Take().Count(s => s.StartsWith("Appraise")));
        Assert.Equal(1, rig.Combat.Targets.ExactEntry("Golem")!.Priority);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(1, true)]
    public void The_danger_zone_does_not_leave_a_higher_priority_monster(int priority, bool switches)
    {
        var rig = Caster(s => { s.DangerZone = true; s.DangerZoneRadius = 5; s.SwitchIfBetterTarget = false; });
        rig.Run();
        var golem = rig.Combat.Targets.ExactEntry("Golem")!;
        golem.Priority = priority;
        rig.Host.Find(0x80000001)!.Position = new Position(0xA9B40011, new Vector3(18, 10, 0), Quaternion.Identity);
        var me = rig.Host.Player!.Position!.Value;
        rig.Combat.Settings.Monsters.Add(Listed("Mite"));
        rig.Combat.Targets.MonstersChanged();
        rig.Monster(0x80000002, "Mite", me.Global.X % 192 + 1, me.Global.Y % 192);
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouWereHit, "Mite", DamageType.Pierce, 0.1, 10));
        rig.Host.RaiseUseDone();
        Assert.Equal(switches ? 0x80000002u : 0x80000001u, rig.Combat.Target!.Guid);
    }

    [Fact]
    public void No_war_only_debuffs_and_extra_debuffs_are_cast_once()
    {
        var rig = Caster(s => { s.NoWar = true; s.ExtraDebuffs.Add("Corrosion"); });
        rig.Run();
        Assert.Equal(["QueryHealth 80000001", "Cast 40 on 80000001"], rig.Take());
        rig.Host.RaiseUseDone();
        rig.Run(0.5);
        Assert.DoesNotContain(rig.Take(), s => s.StartsWith("Cast"));
        Assert.True(rig.Combat.Targets.Info(0x80000001).WarChecked);
    }

    [Fact]
    public void Spell_catalog_follows_families_by_category_and_classifies_war_spells()
    {
        var catalog = new SpellCatalog(Book);
        bool All(uint _) => true;
        Assert.Equal(3u, catalog.BestFamily("Imperil Other", 8, All)!.Id);
        Assert.Equal(2u, catalog.BestFamily("Imperil Other", 6, All)!.Id);
        Assert.Null(catalog.BestFamily("Imperil Other", 8, id => id == 99));
        Assert.Equal(21u, catalog.BestAttack(WarShape.Bolt, DamageElement.Fire, 8, All)!.Id);
        Assert.Equal(22u, catalog.BestAttack(WarShape.Arc, DamageElement.Fire, 8, All)!.Id);
        Assert.Equal((WarShape.Ring, DamageElement.Fire), SpellCatalog.Classify("Cassius' Ring of Fire"));
        Assert.Equal((WarShape.Bolt, DamageElement.Slashing), SpellCatalog.Classify("Whirling Blade VI"));
        Assert.Equal((WarShape.Bolt, DamageElement.Bludgeoning), SpellCatalog.Classify("Incantation of Shock Wave"));
        Assert.Null(SpellCatalog.Classify("Heal Self I"));
    }

    // ------------------------------------------------------------------ monster list

    [Fact]
    public void New_monsters_are_added_to_the_list_and_the_list_round_trips()
    {
        var rig = new Rig(setup: s => s.DefaultDamage = DamageElement.Cold);
        rig.Monster(0x80000001, "Shadow Child", 50, 50);
        var entry = Assert.Single(rig.Combat.Settings.Monsters);
        Assert.Equal(("Shadow Child", DamageElement.Cold, 1, true), (entry.Name, entry.Element, entry.Priority, entry.Enabled));
        rig.Monster(0x80000002, "Shadow Child", 51, 50);
        Assert.Single(rig.Combat.Settings.Monsters);

        var again = new CombatModule();
        _ = new BotEngine(new FakeBotHost(), [again], BotProfile.FromJson(rig.Engine.Save().ToJson()));
        Assert.Equal("Shadow Child", again.Targets.Entry("shadow child")!.Name);
    }

    [Fact]
    public void Goes_after_a_lost_critter_that_hits_us_from_outside_the_list_and_range()
    {
        var rig = new Rig(setup: s => s.AutoAddMonster = false);
        rig.Host.CombatStance = Sword;
        rig.Monster(0x80000001, "Sniper", 50, 10);
        rig.Run(0.6);
        Assert.Equal(MacroState.Idle, rig.Engine.State);
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouWereHit, "Sniper", DamageType.Pierce, 0.1, 10));
        rig.Run(0.2);
        Assert.Equal(0x80000001u, rig.Combat.Target!.Guid);
        Assert.True(rig.Combat.Targets.Info(0x80000001).Dangerous);
    }

    [Fact]
    public void Damage_tracking_counts_hits_evades_and_kills()
    {
        var rig = new Rig(setup: s => s.TrackDamage = true);
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouHit, "Drudge", DamageType.Slash, 0.1, 10));
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouHit, "Drudge", DamageType.Slash, 0.1, 30, Critical: true));
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.TheyEvaded, "Drudge"));
        rig.Host.RaiseCombatNotice(new CombatNotice(CombatNoticeKind.YouKilled, "You killed the Drudge!"));
        var line = Assert.Single(rig.Combat.Stats.Given);
        Assert.Equal((2, 20, 10, 30, 1, 33), (line.Hits, line.Average, line.Min, line.Max, line.Crits, line.MissPercent));
        Assert.Equal(1, rig.Combat.Stats.Kills);
    }

    [Fact]
    public void Does_not_fight_in_rebuff_or_survive_mode()
    {
        var rig = new Rig(setup: s => s.AttackAny = true);
        rig.Engine.Macro.Mode = MacroMode.Survive;
        rig.Monster(0x80000001, "Drudge", 12, 10);
        rig.Run(0.5);
        Assert.Equal(MacroState.Idle, rig.Engine.State);
        Assert.Empty(rig.Host.Sent);
    }
}
