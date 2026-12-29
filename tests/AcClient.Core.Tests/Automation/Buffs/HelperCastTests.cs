using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Tests.Automation.Buffs;

public class HelperCastTests
{
    [Fact]
    public void Random_helpers_require_opt_in_and_nearby_player_and_wait_between_casts()
    {
        var kit = new BuffsTestKit(new RandomHelperModule());
        var ctx = kit.Engine.Context;
        var h = kit.Host;
        h.Add(new WorldObject(1) { Type = ItemType.Creature, Name = "NPC", Position = h.Player!.Position });
        kit.Start();
        kit.Tick();
        Assert.True(MetaOptions.Set(ctx, "RandomHelperBuffs", "true"));
        Assert.False(MetaOptions.Set(ctx, "RandomHelperIntervalSeconds", "0"));
        Assert.True(MetaOptions.Set(ctx, "RandomHelperIntervalSeconds", "20"));
        kit.Tick(5);
        Assert.Empty(kit.Casts());
        h.Add(new WorldObject(0x50000002) { Type = ItemType.Creature, Name = "Friend", Position = h.Player!.Position });
        kit.Tick(4);
        Assert.Equal("Cast 1327 on 50000002", Assert.Single(h.Sent));
        h.RaiseUseDone();
        kit.Tick(15);
        Assert.Single(kit.Casts());
        kit.Advance(TimeSpan.FromSeconds(21));
        kit.Tick();
        Assert.Equal(2, kit.Casts().Count);
    }

    [Fact]
    public void Self_dispel_requires_a_vulnerability_and_known_spell()
    {
        var kit = new BuffsTestKit(new SelfDispelModule());
        var h = kit.Host;
        h.SpellTable[101] = BuffsTestKit.Spell(101, "Eradicate Life Magic Self", MagicSchool.Life, 33, 7,
            SpellFlags.SelfTargeted | SpellFlags.Beneficial, SpellInfo.CreatureTarget, SpellType.Dispel);
        h.SpellTable[102] = BuffsTestKit.Spell(102, "Acid Vulnerability Other VI", MagicSchool.Life, 34, 6,
            SpellFlags.None, SpellInfo.CreatureTarget);
        h.Spellbook.Reset(h.SpellTable.Keys, Array.Empty<IReadOnlyList<uint>>());
        kit.Engine.Module<SelfDispelModule>().Settings.CastDispelSelf = true;
        kit.Start();
        kit.Tick(5);
        Assert.Empty(kit.Casts());
        h.Enchantments.Update(new Enchantment(102, 1, 34, 200, 0, 60, 2, 0, 0, 1, 0));
        kit.Tick(4);
        Assert.Equal("Cast 101 on 50000001", Assert.Single(h.Sent));
        h.RaiseUseDone();
        kit.Tick(12);
        Assert.Single(kit.Casts());
    }
}
