using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class VitalsAndBanesTests
{
    private static Enchantment Mod(ushort spell, ushort category, uint type, uint key, float value, bool beneficial = true) =>
        new(spell, 1, category, 100, 0, 1800, FakeBotHost.Me, type | (beneficial ? Enchantment.BeneficialFlag : 0), key, value, 0);

    private static CharacterSheet Sheet()
    {
        var s = new CharacterSheet { Endurance = 200, Self = 150 };
        s.VitalRanks[0] = 50; s.VitalRanks[1] = 100; s.VitalRanks[2] = 50;
        s.VitalCurrent[0] = 100; s.VitalCurrent[1] = 200; s.VitalCurrent[2] = 150;
        return s;
    }

    [Fact]
    public void Endurance_and_vital_spells_raise_the_maximums()
    {
        var v = BuffedVitals.Of(Sheet(),
        [
            Mod(1, 1, BuffedVitals.AttributeFlag | BuffedVitals.AdditiveFlag, BuffedVitals.Endurance, 40),
            Mod(2, 2, BuffedVitals.SecondAttFlag | BuffedVitals.AdditiveFlag, BuffedVitals.MaxStamina, 60),
            Mod(3, 3, BuffedVitals.SecondAttFlag | BuffedVitals.MultiplicativeFlag, BuffedVitals.MaxMana, 1.5f),
        ]);
        Assert.Equal(170u, v[0].Max); // 240/2 + 50
        Assert.Equal(400u, v[1].Max); // 240 + 100 + 60
        Assert.Equal(300u, v[2].Max); // (150 + 50) * 1.5
    }

    [Fact]
    public void Vitae_lowers_every_maximum()
    {
        var vitae = new Enchantment(Enchantment.VitaeSpell, 0, 204, 0, 0, -1, 0, BuffedVitals.VitaeFlag | BuffedVitals.MultiplicativeFlag, 0, 0.9f, 0);
        var v = BuffedVitals.Of(Sheet(), [vitae]);
        Assert.Equal(270u, v[1].Max); // 300 * 0.9
        Assert.Equal(180u, v[2].Max);
    }

    [Fact]
    public void Stamina_is_judged_against_the_buffed_maximum()
    {
        // 45 of an unbuffed 100 is under the 50% line, but buffed to 80 it is over it.
        var kit = new BuffsTestKit(new RestamModule(), new HealingModule());
        kit.Host.Sheet.Endurance = 0;
        kit.SetVitals(100, 45, 100);
        kit.Host.Enchantments.Update(Mod(9, 9, BuffedVitals.SecondAttFlag | BuffedVitals.AdditiveFlag, BuffedVitals.MaxStamina, -20, beneficial: false));
        kit.Start();
        kit.Tick();
        Assert.Empty(kit.Casts());
    }

    [Fact]
    public void Topping_up_to_full_under_vitae_ends()
    {
        // With 10% vitae stamina can't pass 90 of the unbuffed 100; restam must still stop there.
        var kit = new BuffsTestKit(new RestamModule(), new HealingModule());
        kit.Host.Enchantments.Update(new Enchantment(Enchantment.VitaeSpell, 0, 204, 0, 0, -1, 0, BuffedVitals.VitaeFlag | BuffedVitals.MultiplicativeFlag, 0, 0.9f, 0));
        kit.SetVitals(90, 40, 90);
        kit.Start();
        kit.Tick();
        Assert.Equal(new[] { Revit7 }, kit.Casts());
        kit.SetVitals(90, 88, 90); // 88 of a real 90
        kit.Host.RaiseUseDone(0);
        kit.Tick(12);
        Assert.Single(kit.Casts());
    }

    [Fact]
    public void Waits_for_the_new_vitals_before_casting_again()
    {
        var kit = new BuffsTestKit(new RestamModule(), new HealingModule());
        kit.SetVitals(100, 45, 100);
        kit.Start();
        kit.Tick();
        Assert.Single(kit.Casts());
        // The cast lands, but the server's new stamina hasn't arrived yet.
        kit.Host.RaiseUseDone(0);
        kit.Tick(4);
        Assert.Single(kit.Casts());
        kit.SetVitals(100, 95, 100);
        kit.Tick(8);
        Assert.Single(kit.Casts());
    }

    [Fact]
    public void Banes_are_offered_and_cast_on_oneself()
    {
        var rebuff = new RebuffModule();
        var kit = new BuffsTestKit(rebuff);
        Assert.Contains("Impenetrability", RebuffModule.SelfBuffFamilies(kit.Host).Select(f => f.Name));
        rebuff.Settings.Buffs = ["Impenetrability"];
        // Item buffs can't be seen, so they are cast when the macro starts and then on a timer.
        rebuff.Settings.RebuffOnStart = true;
        kit.Start();
        kit.Tick();
        Assert.Equal($"Cast {Impen6} on {FakeBotHost.Me:X}", kit.Host.Sent.Single());
    }
}
