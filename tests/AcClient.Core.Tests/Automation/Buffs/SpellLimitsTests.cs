using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

/// <summary>The macro casts the highest level it has the skill and components for, and a heal waits its turn instead of failing.</summary>
public class SpellLimitsTests
{
    private const uint Mana = 193, Platinum = 112, Hyssop = 7, RedTaper = 63, Prismatic = SpellNeeds.PrismaticTaper;
    private const uint NoComponents = 0x0400, TooBusy = 0x001D;

    private static readonly Dictionary<uint, SpellComponentInfo> Components = new[]
    {
        new SpellComponentInfo(Mana, 37155, "Mana Scarab", ComponentKind.Scarab, 0),
        new SpellComponentInfo(Platinum, 8897, "Platinum Scarab", ComponentKind.Scarab, 0),
        new SpellComponentInfo(Hyssop, 766, "Hyssop", ComponentKind.Herb, 0),
        new SpellComponentInfo(RedTaper, 1650, "Red Taper", ComponentKind.Taper, 0),
        new SpellComponentInfo(Prismatic, 20631, "Prismatic Taper", ComponentKind.Taper, 0),
    }.ToDictionary(c => c.Id);

    private static void Carry(BuffsTestKit kit, uint guid, string name, uint wcid, int stack = 1)
    {
        var o = new WorldObject(guid) { Name = name, WeenieClassId = wcid, Type = ItemType.SpellComponents };
        o.Details.StackSize = stack;
        kit.Host.Carry(o);
    }

    /// <summary>A pack like the one this was found with: foci, tapers and Platinum Scarabs, no Mana Scarabs.</summary>
    private static BuffsTestKit Supplied(params BotModule[] modules)
    {
        var kit = new BuffsTestKit(modules);
        kit.Host.ExprComponents = Components;
        foreach (uint id in new[] { Str7, Str8, HealSelf7 })
            kit.Host.SpellTable[id] = kit.Host.SpellTable[id] with { Formula = [id == Str8 ? Mana : Platinum, RedTaper, Hyssop] };
        Carry(kit, 0x80000001, "Foci of Enchantment", 15268);
        Carry(kit, 0x80000002, "Prismatic Taper", 20631, 800);
        Carry(kit, 0x80000003, "Platinum Scarab", 8897, 25);
        return kit;
    }

    /// <summary>The buffs to keep up (set once the engine is there: it starts its modules on fresh settings).</summary>
    private static void Keep(BuffsTestKit kit, params string[] buffs)
    {
        var settings = kit.Engine.Module<RebuffModule>().Settings;
        settings.Buffs = buffs.ToList();
        settings.RebuffOnStart = false;
    }

    [Fact]
    public void A_buff_refused_for_components_is_cast_at_the_next_level_at_once()
    {
        var kit = Supplied(new RebuffModule());
        Keep(kit, "Strength Self");
        kit.Start();
        kit.Tick();
        kit.Host.RaiseUseDone(NoComponents);
        kit.Tick(3);
        Assert.Equal(new[] { Str8, Str7 }, kit.Casts());
        Assert.Contains(kit.Engine.LogLines.Select(l => l.Text), l => l.Contains("Incantation of Strength Self: missing Mana Scarab; casting Might of the Lugians instead"));
    }

    [Fact]
    public void A_server_that_asks_for_no_components_still_gets_the_highest_level()
    {
        var kit = Supplied(new RebuffModule());
        Keep(kit, "Strength Self");
        kit.Start();
        kit.Tick();
        kit.Host.RaiseUseDone(0);
        Assert.Equal(new[] { Str8 }, kit.Casts());
    }

    [Theory]
    [InlineData(400, Str8)]
    [InlineData(399, Str7)]
    [InlineData(260, Str6)]
    [InlineData(5, Str1)] // nothing is that easy: the easiest one
    public void The_level_follows_the_buffed_skill(int skill, uint expected)
    {
        var kit = new BuffsTestKit(new RebuffModule());
        Keep(kit, "Strength Self");
        kit.Host.LootCharacter.Buffed[31] = skill;
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { expected }, kit.Casts());
    }

    [Fact]
    public void What_is_missing_is_named_with_and_without_foci()
    {
        var kit = Supplied();
        var spell = kit.Host.SpellTable[Str8];
        Assert.Equal(["Mana Scarab"], SpellNeeds.Missing(spell, Components, kit.Host.LootCarried()));
        var noFoci = kit.Host.LootCarried().Where(o => !o.Name.StartsWith("Foci")).ToList();
        Assert.Equal(["Mana Scarab", "Hyssop"], SpellNeeds.Missing(spell, Components, noFoci));
        Assert.Equal(["Mana Scarab"], SpellNeeds.Missing(spell, Components, noFoci, infused: true));
        Assert.Empty(SpellNeeds.Missing(spell, null, noFoci));

        string text = SpellNeeds.Refusal(spell.Name, ["Mana Scarab"]);
        Assert.Equal("You don't have all the components for this spell: Incantation of Strength Self (missing Mana Scarab).", text);
        Assert.Equal(CastFailure.MissingComponents, CastTracker.FailureOf(text));
    }

    [Fact]
    public void A_heal_refused_as_busy_goes_out_again_and_keeps_the_turn()
    {
        var kit = new BuffsTestKit(new HealingModule());
        kit.SetVitals(40, 100, 100);
        kit.Start();
        kit.Tick();
        for (int i = 0; i < 3; i++)
        {
            kit.Host.ServerSays("You're too busy!", ChatMessageType.System);
            kit.Host.RaiseUseDone(TooBusy);
            kit.Tick(8);
            Assert.Equal(MacroState.Healing, kit.Engine.State);
        }
        Assert.Equal(new[] { HealSelf7, HealSelf7, HealSelf7, HealSelf7 }, kit.Casts());
        Assert.DoesNotContain(kit.Engine.LogLines.Select(l => l.Text), l => l.Contains("No way to heal"));
    }

    [Fact]
    public void A_heal_waits_for_the_buff_it_breaks_in_on()
    {
        var kit = new BuffsTestKit(new HealingModule(), new RebuffModule());
        Keep(kit, "Strength Self", "Armor Self");
        kit.Start();
        kit.Tick();
        kit.SetVitals(40, 100, 100);
        kit.Tick(4);
        Assert.Equal(MacroState.Healing, kit.Engine.State);
        Assert.Equal(new[] { Str8 }, kit.Casts()); // the server is still casting it
        kit.Host.RaiseUseDone(0);
        kit.Tick();
        Assert.Equal(new[] { Str8, HealSelf7 }, kit.Casts());
    }

    [Fact]
    public void A_heal_waits_for_the_attack_it_breaks_in_on_and_goes_before_the_next()
    {
        const uint Bolt = 9000;
        var combat = new CombatModule();
        var kit = new BuffsTestKit(new HealingModule(), combat);
        kit.Host.SpellTable[Bolt] = Spell(Bolt, "Flame Bolt I", MagicSchool.War, 900, 1, SpellFlags.Projectile, 0x10, SpellType.Projectile, 1);
        kit.Host.CombatSpellTable = kit.Host.SpellTable;
        kit.Host.Spellbook.Learn(Bolt);
        kit.Host.CombatStance = CombatStances.Magic;
        kit.Engine.Macro.CombatType = CombatType.Caster;
        combat.Settings.AttackAny = combat.Settings.ForceDefaultDmg = true;
        combat.Settings.DefaultDamage = DamageElement.Fire;
        combat.Targets.MonstersChanged();
        var wand = new WorldObject(0x80000040) { Name = "Wand", Type = ItemType.Caster, WielderId = FakeBotHost.Me };
        wand.Details.ValidLocations = wand.Details.CurrentWieldedLocation = AcClient.Core.World.Inventory.EquipMask.Held;
        kit.Host.Add(wand);
        kit.Host.Add(new WorldObject(0x80000100) { Name = "Fiun", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable,
            Position = new Position(0xA9B40011, new Vector3(13, 10, 0), Quaternion.Identity) });
        kit.Start();
        for (int i = 0; i < 40 && kit.Casts().Count == 0; i++) kit.Tick();
        Assert.Equal(new[] { Bolt }, kit.Casts());

        kit.SetVitals(40, 100, 100);
        kit.Tick(4);
        Assert.Equal(MacroState.Healing, kit.Engine.State);
        Assert.Equal(new[] { Bolt }, kit.Casts());
        kit.Host.RaiseUseDone(0); // the attack is over
        kit.Tick(2);
        Assert.Equal(new[] { Bolt, HealSelf7 }, kit.Casts());
    }
}
