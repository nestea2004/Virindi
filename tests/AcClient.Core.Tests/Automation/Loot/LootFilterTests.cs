using AcClient.Core.Automation.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Automation.Loot;

public class LootFilterTests
{
    private static uint _next = 0x80002000;

    internal static (WorldObject Obj, ItemAppraisal Appraisal) Item(string name, ItemType type, Action<ItemAppraisal>? props = null,
        int value = 100, int burden = 50, float work = 5, uint material = 0, EquipMask locations = EquipMask.None)
    {
        var o = new WorldObject(_next++) { Name = name, Type = type };
        o.Details.Value = value;
        o.Details.Burden = burden;
        o.Details.Workmanship = work;
        o.Details.MaterialType = material;
        o.Details.ValidLocations = locations;
        var a = new ItemAppraisal { Guid = o.Guid, Success = true };
        props?.Invoke(a);
        return (o, a);
    }

    private static LootItem View((WorldObject Obj, ItemAppraisal Appraisal) i, Func<uint, string?>? names = null) => new(i.Obj, i.Appraisal, names);

    [Fact]
    public void Armor_filter_tests_coverage_armor_level_workmanship_and_value()
    {
        var f = new LootFilter { Kind = LootFilterKind.Armor, ArmorCoverage = EquipMask.ChestArmor, ArmorMinAL = 200, MaxWork = 6, MaxValue = 5000, NameContains = "Celdon" };
        var good = View(Item("Celdon Breastplate", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 220, value: 3000, work: 6, locations: EquipMask.ChestArmor | EquipMask.AbdomenArmor));
        Assert.True(f.Pass(good));
        Assert.False(f.Pass(View(Item("Celdon Breastplate", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 190, locations: EquipMask.ChestArmor))));
        Assert.False(f.Pass(View(Item("Celdon Girth", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 250, locations: EquipMask.AbdomenArmor))));
        Assert.False(f.Pass(View(Item("Celdon Breastplate", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 250, work: 8, locations: EquipMask.ChestArmor))));
        Assert.False(f.Pass(View(Item("Amuli Coat", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 250, locations: EquipMask.ChestArmor))));
        Assert.False(f.Pass(View(Item("Celdon Breastplate", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 250, value: 9000, locations: EquipMask.ChestArmor))));
        f.Enabled = false;
        Assert.False(f.Pass(good));
    }

    [Fact]
    public void Weapon_filters_test_melee_damage_and_attack_and_missile_modifier()
    {
        var melee = new LootFilter { Kind = LootFilterKind.Weapon, WeaponType = LootWeaponType.Sword, WeaponMinLowDmg = 10, WeaponMinHighDmg = 20, WeaponMinAttackBonus = 10, WeaponElement = LootDamageType.Fire };
        var sword = View(Item("Fire Broad Sword", ItemType.MeleeWeapon, a =>
        {
            a.Ints[Prop.Int.WeaponType] = 2; a.Ints[Prop.Int.Damage] = 24; a.Ints[Prop.Int.DamageType] = 0x10;
            a.Floats[Prop.Float.DamageVariance] = 0.5; a.Floats[Prop.Float.WeaponOffense] = 1.12;
        }));
        Assert.Equal(12, sword.MinDamage);
        Assert.Equal(12, sword.AttackBonus);
        Assert.True(melee.Pass(sword));
        melee.WeaponMinAttackBonus = 15;
        Assert.False(melee.Pass(sword));
        melee.WeaponMinAttackBonus = 0;
        melee.WeaponType = LootWeaponType.Axe;
        Assert.False(melee.Pass(sword));
        melee.WeaponType = LootWeaponType.AnyMelee;
        Assert.True(melee.Pass(sword));
        melee.WeaponType = LootWeaponType.AnyMissile;
        Assert.False(melee.Pass(sword));

        var missile = new LootFilter { Kind = LootFilterKind.Weapon, WeaponType = LootWeaponType.AnyMissile, WeaponMinMod = 130, WeaponMinBonusDmg = 4 };
        var bow = View(Item("Yumi", ItemType.MissileWeapon, a =>
        {
            a.Ints[Prop.Int.WeaponType] = 8; a.Floats[Prop.Float.DamageMod] = 1.4; a.Ints[Prop.Int.ElementalDamageBonus] = 6;
        }));
        Assert.True(missile.Pass(bow));
        missile.WeaponMinBonusDmg = 8;
        Assert.False(missile.Pass(bow));
        Assert.False(new LootFilter { Kind = LootFilterKind.Weapon, WeaponType = LootWeaponType.AnyMelee }.Pass(bow));
    }

    [Fact]
    public void Wand_filter_tests_mana_conversion_defenses_and_wield_requirement()
    {
        var f = new LootFilter { Kind = LootFilterKind.Wand, WandManaC = 5, WandMagicD = 5, WandPVM = 3, WandMaxWieldReq = 300 };
        var wand = View(Item("Orb", ItemType.Caster, a =>
        {
            a.Floats[Prop.Float.ManaConversionMod] = 0.07; a.Floats[Prop.Float.WeaponMagicDefense] = 1.06;
            a.Floats[Prop.Float.ElementalDamageMod] = 1.04; a.Ints[Prop.Int.WieldDifficulty] = 290;
        }));
        Assert.True(f.Pass(wand));
        f.WandMaxWieldReq = 250;
        Assert.False(f.Pass(wand));
    }

    [Fact]
    public void Salvage_filter_tests_material_and_minimum_workmanship()
    {
        var f = new LootFilter { Kind = LootFilterKind.Salvage, SalvageMaterial = 64, MinWork = 6 }; // steel
        Assert.True(f.Pass(View(Item("Steel Mace", ItemType.MeleeWeapon, work: 7, material: 64))));
        Assert.False(f.Pass(View(Item("Steel Mace", ItemType.MeleeWeapon, work: 5, material: 64))));
        Assert.False(f.Pass(View(Item("Iron Mace", ItemType.MeleeWeapon, work: 9, material: 61))));
    }

    [Fact]
    public void Ignore_list_beats_everything_and_pickup_list_counts_what_is_carried()
    {
        var s = new LootSettings { LootAny = true, PickupMajors = true };
        s.Pickup.Add(new LootNameEntry { Name = "Mana Stone", ExactMatch = false, Count = 3 });
        s.Pickup.Add(new LootNameEntry { Name = "Pyreal", ExactMatch = true });
        s.Ignore.Add(new LootNameEntry { Name = "Cracked Mana Stone", ExactMatch = true });

        var stone = View(Item("Moderate Mana Stone", ItemType.ManaStone));
        Assert.NotNull(LootRules.WhyPickUp(stone, s, _ => 2));
        Assert.Null(LootRules.WhyPickUp(stone, s, _ => 3));
        Assert.Null(LootRules.WhyPickUp(View(Item("Cracked Mana Stone", ItemType.ManaStone)), s));
        Assert.Equal("pickup list", LootRules.WhyPickUp(View(Item("Pyreal", ItemType.Money)), s));
        Assert.Null(LootRules.WhyPickUp(View(Item("Pyreals", ItemType.Money)), s));
    }

    [Fact]
    public void Majors_minors_value_and_rares_are_kept_by_their_rules()
    {
        var names = new Dictionary<uint, string> { [1] = "Major Strength", [2] = "Minor Acid Ward", [3] = "Major Blade Bane", [4] = "Minor Sword Mastery" };
        var s = new LootSettings { LootAny = true, PickupMajors = true, PickupMinors = true, MinorWard = true };
        LootItem WithSpells(params uint[] spells) => View(Item("Ring", ItemType.Jewelry, a => a.Spells.AddRange(spells)), names.GetValueOrDefault);

        Assert.Equal("major spell", LootRules.WhyKeep(WithSpells(1), s, LootChecks.Pickup));
        Assert.Equal("minor spell", LootRules.WhyKeep(WithSpells(2), s, LootChecks.Pickup));
        Assert.Null(LootRules.WhyKeep(WithSpells(4), s, LootChecks.Pickup)); // a minor, but not a ward
        s.MajorIgnoreBane = true;
        Assert.Null(LootRules.WhyKeep(WithSpells(3), s, LootChecks.Pickup));
        s.LootAny = false;
        Assert.Null(LootRules.WhyKeep(WithSpells(1), s, LootChecks.Pickup));

        s.PickupValuable = true; s.PickupMinValue = 1000; s.BurdenRatio = true; s.MinBurdenRatio = 10;
        Assert.NotNull(LootRules.WhyKeep(View(Item("Gem", ItemType.Gem, value: 2000, burden: 50)), s, LootChecks.Pickup));
        Assert.Null(LootRules.WhyKeep(View(Item("Statue", ItemType.Misc, value: 2000, burden: 500)), s, LootChecks.Pickup));
        Assert.Null(LootRules.WhyKeep(View(Item("Statue", ItemType.Misc, value: 2000, burden: 500)), s, LootChecks.Pickup & ~LootChecks.Value));

        Assert.Equal("rare", LootRules.WhyPickUp(View(Item("Gelidite Mitre", ItemType.Armor, a => a.Ints[LootItem.RareIdProperty] = 1234)), new LootSettings()));
    }

    [Fact]
    public void Only_items_kept_just_for_their_material_are_salvaged()
    {
        var s = new LootSettings { LootSalvages = true, LootArmors = true };
        s.Filters.Add(new LootFilter { Kind = LootFilterKind.Salvage, SalvageMaterial = 64, MinWork = 6 });
        s.Filters.Add(new LootFilter { Kind = LootFilterKind.Armor, ArmorMinAL = 300 });

        var mace = View(Item("Steel Mace", ItemType.MeleeWeapon, work: 7, material: 64));
        Assert.True(LootRules.ShouldSalvage(mace, s));
        var greatArmor = View(Item("Steel Breastplate", ItemType.Armor, a => a.Ints[Prop.Int.ArmorLevel] = 320, work: 7, material: 64));
        Assert.False(LootRules.ShouldSalvage(greatArmor, s));
        var tinkered = View(Item("Steel Mace", ItemType.MeleeWeapon, a => a.Ints[LootItem.TinkersProperty] = 2, work: 7, material: 64));
        Assert.False(LootRules.ShouldSalvage(tinkered, s));
        Assert.False(LootRules.ShouldSalvage(new LootItem(mace.Object, null), s)); // never salvage what wasn't appraised
    }

    [Fact]
    public void Filters_round_trip_through_the_profile()
    {
        var module = new LootModule();
        module.Settings.Filters.Add(new LootFilter { Kind = LootFilterKind.Weapon, WeaponType = LootWeaponType.Bow, WeaponElement = LootDamageType.Cold, WeaponMinMod = 125 });
        module.Settings.Pickup.Add(new LootNameEntry { Name = "Pyreal", Count = 5 });
        var profile = new AcClient.Core.Automation.BotProfile();
        module.SaveSettings(profile);
        var again = new LootModule();
        again.LoadSettings(AcClient.Core.Automation.BotProfile.FromJson(profile.ToJson()));
        var f = Assert.Single(again.Settings.Filters);
        Assert.Equal(LootWeaponType.Bow, f.WeaponType);
        Assert.Equal(LootDamageType.Cold, f.WeaponElement);
        Assert.Equal(125, f.WeaponMinMod);
        Assert.Equal(5, again.Settings.Pickup[0].Count);
    }
}
