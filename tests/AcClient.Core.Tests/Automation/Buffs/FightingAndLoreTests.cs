using AcClient.Core.Messages;
using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using SpellCatalog = AcClient.Core.Automation.Buffs.SpellCatalog;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

/// <summary>Rebuffing among monsters, and level VII spells with lore names in shared categories.</summary>
public class FightingAndLoreTests
{
    private static SpellInfo Described(uint id, string name, uint category, int level, string description) =>
        new(id, name, description, MagicSchool.Life, 0, category, SpellFlags.SelfTargeted | SpellFlags.Beneficial, 10, 0,
            SpellType.Transfer, SpellInfo.CreatureTarget, 0, level, Array.Empty<uint>());

    [Fact]
    public void A_lore_name_joins_the_family_with_the_same_effect_when_a_category_has_several()
    {
        // As in the game's data: Stamina to Mana and Stamina to Health share category 89.
        var catalog = new SpellCatalog(
        [
            Described(1681, "Stamina to Mana Self VI", 89, 6, "Drains one-half of the caster's Stamina and gives 150% of that to his/her Mana."),
            Described(1661, "Stamina to Health Self VI", 89, 6, "Drains one-half of the caster's Stamina and gives 150% of that to his/her Health."),
            Described(2345, "Meditative Trance", 89, 7, "Drains one-half of the caster's Stamina and gives 175% of that to his/her Mana."),
            Described(2346, "Rushed Recovery", 89, 7, "Drains one-half of the caster's Stamina and gives 175% of that to his/her Health."),
            Described(9001, "Stamina to Mana Self IX", 89, 8, "Drains one-half of the caster's Stamina and gives 200% of that to his/her Mana."),
        ]);
        var toMana = catalog.Family("Stamina to Mana Self", null, self: true)!;
        Assert.Equal(new uint[] { 1681, 2345, 9001 }, toMana.Members.Select(m => m.Id).Order());
        Assert.Equal(new uint[] { 1661, 2346 }, catalog.Family("Stamina to Health Self", null, self: true)!.Members.Select(m => m.Id).Order());
        Assert.Null(catalog.Family("Meditative Trance"));
    }

    [Fact]
    public void A_lore_name_that_matches_two_families_stays_apart()
    {
        var catalog = new SpellCatalog(
        [
            Described(1, "Flame Bolt VI", 121, 6, "Shoots a bolt of flame at the target."),
            Described(2, "Flame Arc VI", 121, 6, "Shoots a bolt of flame at the target."),
            Described(3, "Ilservian's Flame", 121, 7, "Shoots a bolt of flame at the target."),
        ]);
        Assert.NotNull(catalog.Family("Ilservian's Flame"));
    }

    private static (BuffsTestKit Kit, RebuffModule Rebuff, CombatModule Combat) Rig(params string[] buffs)
    {
        var rebuff = new RebuffModule();
        var combat = new CombatModule();
        var kit = new BuffsTestKit(rebuff, combat);
        rebuff.Settings.Buffs = buffs.ToList();
        rebuff.Settings.RebuffOnStart = false;
        kit.Engine.Macro.CombatType = CombatType.Melee;
        combat.Targets.MonstersChanged();
        return (kit, rebuff, combat);
    }

    private static void Monster(BuffsTestKit kit, uint guid = 0x80000001) =>
        kit.Host.Add(new WorldObject(guid)
        {
            Name = "Drudge Skulker",
            Type = ItemType.Creature,
            DescriptionFlags = ObjectDescriptionFlags.Attackable,
            Position = new Position(0xA9B40011, new Vector3(14, 10, 0), Quaternion.Identity),
        });

    [Fact]
    public void Among_monsters_a_buff_running_out_waits_and_the_fight_goes_on()
    {
        var (kit, rebuff, _) = Rig("Strength Self", "Armor Self");
        kit.Buff(Str8, 1800);
        kit.Buff(Armor6, 60); // running out, but still on
        Monster(kit);
        kit.Start();
        kit.Tick(3);
        Assert.Empty(kit.Casts());
        Assert.NotEqual(MacroState.Rebuff, kit.Engine.State);
        Assert.Empty(rebuff.Due(kit.Engine.Context));

        // The area is clear: now it is renewed.
        kit.Host.Remove(0x80000001);
        kit.Advance(TimeSpan.FromSeconds(1));
        kit.Tick(3);
        Assert.Contains(Armor6, kit.Casts());
    }

    [Fact]
    public void Among_monsters_a_buff_that_is_gone_is_still_cast()
    {
        var (kit, _, _) = Rig("Strength Self");
        Monster(kit);
        kit.Start();
        kit.Tick();
        Assert.Equal(MacroState.Rebuff, kit.Engine.State);
        Assert.Equal(new[] { Str8 }, kit.Casts());
    }

    [Fact]
    public void The_start_of_hunt_rebuff_waits_for_a_clear_area()
    {
        var (kit, rebuff, _) = Rig("Armor Self");
        rebuff.Settings.RebuffOnStart = true;
        rebuff.Settings.RebuffOnStartMinutes = 15;
        kit.Buff(Armor6, 600); // ten minutes left: on start it would be renewed
        Monster(kit);
        kit.Start();
        kit.Tick(3);
        Assert.Empty(kit.Casts());

        kit.Host.Remove(0x80000001);
        kit.Advance(TimeSpan.FromSeconds(1));
        kit.Tick(3);
        Assert.Equal(new[] { Armor6 }, kit.Casts());
    }

    [Fact]
    public void A_rebuff_the_player_asks_for_goes_ahead_among_monsters()
    {
        var (kit, rebuff, _) = Rig("Armor Self");
        kit.Buff(Armor6, 600);
        Monster(kit);
        kit.Start();
        kit.Tick();
        Assert.Empty(kit.Casts());
        rebuff.ForceRebuff();
        kit.Advance(TimeSpan.FromSeconds(1));
        kit.Tick(2);
        Assert.Equal(new[] { Armor6 }, kit.Casts());
    }

    [Fact]
    public void An_instant_spell_in_the_buff_list_is_never_cast_as_a_buff()
    {
        // Revitalize never stays on: as a buff it would always look missing and be cast forever.
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        rebuff.Settings.Buffs = ["Revitalize Self", "Armor Self"];
        rebuff.Settings.RebuffOnStart = false;
        kit.Buff(Armor6, 1800);
        kit.Start();
        kit.Tick(3);
        Assert.Empty(kit.Casts());
        var revit = rebuff.StatusOf(kit.Engine.Context, "Revitalize Self");
        Assert.False(revit.Due);
        Assert.Equal("instant spell, not a buff", revit.Note);
    }

    [Fact]
    public void An_enchantment_with_a_lore_name_does_not_join_an_instant_spell_family()
    {
        // In the game's data Vim (an enchantment) shares the Revitalize category: it made Revitalize look like a buff.
        var instant = new SpellInfo(1177, "Revitalize Self I", "Restores stamina.", MagicSchool.Life, 0, 81, SpellFlags.SelfTargeted | SpellFlags.Beneficial,
            10, 1, SpellType.Boost, SpellInfo.CreatureTarget, 0, 1, Array.Empty<uint>());
        var vim = instant with { Id = 2986, Name = "Vim", Type = SpellType.Enchantment, Description = "Raises stamina regeneration." };
        var robust = instant with { Id = 2083, Name = "Robustification", Level = 7 };
        var catalog = new SpellCatalog([instant, vim, robust]);
        var family = catalog.Family("Revitalize Self", null, self: true)!;
        Assert.Equal(new uint[] { 1177, 2083 }, family.Members.Select(m => m.Id).Order());
        Assert.False(family.IsEnchantment);
    }

    [Fact]
    public void After_too_busy_the_next_spell_waits_and_a_stray_answer_ends_nothing()
    {
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        rebuff.Settings.Buffs = ["Armor Self", "Strength Self"];
        kit.Start();
        kit.Tick();
        Assert.Single(kit.Casts());
        // The server refuses, twice over: the chat line, then the use-done.
        kit.Host.Say(new ChatLine(ChatMessageType.System, "", "You're too busy!"));
        kit.Tick();
        Assert.Single(kit.Casts());
        kit.Host.RaiseUseDone(0x001D);
        kit.Tick(2);
        Assert.Single(kit.Casts());
        kit.Tick(4); // past the settle time
        Assert.Equal(2, kit.Casts().Count);
    }

    [Fact]
    public void Rebuff_steps_aside_when_nothing_can_be_cast()
    {
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        rebuff.Settings.Buffs = ["Armor Self"];
        kit.Start();
        kit.Tick();
        Assert.Single(kit.Casts());
        // Every try is refused at once: after a while rebuff lets the others have a turn.
        for (int i = 0; i < 40 && kit.Engine.State == MacroState.Rebuff; i++)
        {
            kit.Host.Say(new ChatLine(ChatMessageType.System, "", "You're too busy!"));
            kit.Tick(6);
        }
        Assert.NotEqual(MacroState.Rebuff, kit.Engine.State);
        Assert.False(rebuff.WantsControl(kit.Engine.Context));
    }

    private static (RebuffModule Rebuff, BuffsTestKit Kit) BowWearer(bool bloodDrinkerOn)
    {
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        rebuff.Settings.Buffs = ["Blood Drinker Self"];
        rebuff.Settings.RebuffOnStart = true;
        var bow = kit.Host.Add(new WorldObject(0x5001) { Name = "Bow", Type = ItemType.MissileWeapon, WielderId = FakeBotHost.Me });
        kit.Start();
        kit.Tick();
        Assert.Empty(kit.Casts()); // waits for the appraisal
        // The server answers the start's appraisal: the bow, with Blood Drinker on it or not.
        Assert.Contains($"Appraise {bow.Guid:X}", kit.Host.Sent);
        var appraisal = new AcClient.Core.World.Appraisal.ItemAppraisal { Guid = bow.Guid, Success = true };
        if (bloodDrinkerOn) appraisal.Spells.Add(Bd6 | AcClient.Core.World.Appraisal.ItemAppraisal.ActiveEnchantment);
        kit.Host.Appraisals[bow.Guid] = appraisal;
        return (rebuff, kit);
    }

    [Fact]
    public void An_item_buff_already_on_the_worn_items_is_not_recast()
    {
        var (rebuff, kit) = BowWearer(bloodDrinkerOn: true);
        kit.Tick(8);
        Assert.Empty(kit.Casts());
        Assert.False(rebuff.StatusOf(kit.Engine.Context, "Blood Drinker Self").Due);
    }

    [Fact]
    public void An_item_buff_missing_from_the_worn_items_is_cast()
    {
        var (_, kit) = BowWearer(bloodDrinkerOn: false);
        kit.Tick(8);
        Assert.Equal(new[] { Bd6 }, kit.Casts());
    }

    [Fact]
    public void An_archer_takes_up_the_wand_to_buff_and_remembers_the_bow()
    {
        var (kit, rebuff, combat) = Rig("Armor Self");
        kit.Engine.Macro.CombatType = CombatType.Archer;
        var bow = kit.Host.Add(new WorldObject(0x5001) { Name = "Bow", Type = ItemType.MissileWeapon, WielderId = FakeBotHost.Me });
        bow.Details.CurrentWieldedLocation = AcClient.Core.World.Inventory.EquipMask.MissileWeapon;
        var wand = kit.Carry(0x5002, "Wand", ItemType.Caster);
        rebuff.Settings.RebuffOnStart = true;
        kit.Start();
        kit.Tick(2);
        int wield = kit.Host.Sent.FindIndex(s => s.StartsWith($"Wield {wand.Guid:X}"));
        Assert.True(wield >= 0);
        // The bow goes back in the pack first: the server refuses a wield into a full hand.
        int stow = kit.Host.Sent.FindIndex(s => s.StartsWith("Move") && s.Contains($"{bow.Guid:X}"));
        Assert.InRange(stow, 0, wield - 1);
        Assert.Empty(kit.Casts()); // not before the wand is in hand
        Assert.Equal(bow.Guid, combat.Settings.BowGuid);
        // The server puts the wand in hand: now the buff goes.
        bow.WielderId = 0;
        bow.ContainerId = FakeBotHost.Me;
        wand.ContainerId = 0;
        wand.WielderId = FakeBotHost.Me;
        kit.Tick(12);
        Assert.Single(kit.Casts());
    }

    [Fact]
    public void The_buffing_wand_is_taken_up_rather_than_the_combat_wand()
    {
        var (kit, rebuff, combat) = Rig("Armor Self");
        kit.Engine.Macro.CombatType = CombatType.Archer;
        var bow = kit.Host.Add(new WorldObject(0x5001) { Name = "Bow", Type = ItemType.MissileWeapon, WielderId = FakeBotHost.Me });
        bow.Details.CurrentWieldedLocation = AcClient.Core.World.Inventory.EquipMask.MissileWeapon;
        var fighting = kit.Carry(0x5002, "War Wand", ItemType.Caster);
        var buffing = kit.Carry(0x5003, "Buff Orb", ItemType.Caster);
        combat.Settings.WandGuid = fighting.Guid;
        combat.Settings.BuffWandGuid = buffing.Guid;
        rebuff.Settings.RebuffOnStart = true;
        kit.Start();
        kit.Tick(2);
        Assert.Contains(kit.Host.Sent, s => s.StartsWith($"Wield {buffing.Guid:X}"));
        Assert.DoesNotContain(kit.Host.Sent, s => s.StartsWith($"Wield {fighting.Guid:X}"));
    }

    [Fact]
    public void Two_arrows_into_a_wall_and_another_monster_is_shot()
    {
        var (kit, _, combat) = Rig();
        Monster(kit, 0x80000001);
        Monster(kit, 0x80000002);
        kit.Start();
        kit.Tick(2);
        Assert.NotNull(combat.Target);
        uint first = combat.Target!.Guid;
        var wall = new ChatLine(ChatMessageType.CombatSelf, "", "Your missile attack hit the environment.");
        kit.Host.Say(wall);
        Assert.Equal(first, combat.Target?.Guid); // once may be bad luck
        kit.Host.Say(wall);
        kit.Tick(30); // the fake host never confirms the stance: combat waits that out first
        Assert.NotNull(combat.Target);
        Assert.NotEqual(first, combat.Target!.Guid);
        Assert.False(combat.Targets.IsValidTarget(kit.Host.Find(first), FakeBotHost.Me, kit.Now));
        kit.Advance(CombatModule.BehindWallTime);
        Assert.True(combat.Targets.IsValidTarget(kit.Host.Find(first), FakeBotHost.Me, kit.Now));
    }

    [Fact]
    public void A_monster_seen_through_a_wall_is_not_a_target()
    {
        var cell = 0xA9B40011u;
        var me = new WorldObject(FakeBotHost.Me) { Position = new Position(cell, new Vector3(10, 10, 0), Quaternion.Identity) };
        var near = new WorldObject(0x80000001) { Name = "Olthoi", Position = new Position(cell, new Vector3(14, 10, 0), Quaternion.Identity) };
        var blocked = new HashSet<uint> { near.Guid };
        var targets = new Targeting { InSight = o => !blocked.Contains(o.Guid) };
        Assert.False(targets.CanBeReached(near, me, 30));
        blocked.Clear();
        Assert.True(targets.CanBeReached(near, me, 30));
    }
}
