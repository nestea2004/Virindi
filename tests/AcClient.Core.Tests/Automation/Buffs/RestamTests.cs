using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.World;
using Xunit;
using static AcClient.Core.Tests.Automation.Buffs.BuffsTestKit;

namespace AcClient.Core.Tests.Automation.Buffs;

public class RestamTests
{
    private static (BuffsTestKit Kit, RestamModule Restam) Make()
    {
        var restam = new RestamModule();
        var kit = new BuffsTestKit(restam, new HealingModule());
        kit.Start();
        return (kit, restam);
    }

    [Theory]
    // health, stamina, mana -> spell
    [InlineData(100u, 100u, 45u, S2M7)]   // mana low, stamina to spare: stamina to mana
    [InlineData(100u, 45u, 45u, Revit7)]  // both low: revitalize first
    [InlineData(100u, 100u, 35u, S2M3)]   // mana nearly gone, stamina >= 40: quick stamina to mana
    [InlineData(100u, 30u, 35u, Revit3)]  // mana nearly gone, stamina short: quick revitalize
    [InlineData(100u, 45u, 100u, Revit7)] // only stamina low: revitalize
    public void Chooses_the_regeneration_spell_like_lifetank(uint health, uint stamina, uint mana, uint expected)
    {
        var (kit, _) = Make();
        kit.SetVitals(health, stamina, mana);
        kit.Tick();
        Assert.Equal(MacroState.Restam, kit.Engine.State);
        Assert.Equal(new[] { expected }, kit.Casts());
    }

    [Fact]
    public void Health_to_mana_when_chosen_and_health_is_fine()
    {
        var (kit, restam) = Make();
        restam.Settings.ManaRegenAction = RegenAction.HealthToMana;
        kit.SetVitals(100, 100, 45);
        kit.Tick();
        Assert.Equal(new[] { H2M7 }, kit.Casts());
    }

    [Fact]
    public void Drain_mana_on_the_nearest_monster_in_range()
    {
        var (kit, restam) = Make();
        restam.Settings.ManaRegenAction = RegenAction.DrainMana;
        var me = kit.Host.Player!;
        kit.Host.Add(new WorldObject(0x80001) { Name = "Drudge", Type = ItemType.Creature, DescriptionFlags = AcClient.Core.World.Interaction.ObjectDescriptionFlags.Attackable,
            Position = me.Position!.Value with { Local = me.Position.Value.Local + new System.Numerics.Vector3(5, 0, 0) } });
        kit.SetVitals(100, 100, 45);
        kit.Tick();
        Assert.Equal($"Cast {DrainMana6} on 80001", kit.Host.Sent.Single());
    }

    [Fact]
    public void Drain_falls_back_on_stamina_to_mana_with_no_monster_near()
    {
        var (kit, restam) = Make();
        restam.Settings.ManaRegenAction = RegenAction.DrainMana;
        kit.SetVitals(100, 100, 45);
        kit.Tick();
        Assert.Equal(new[] { S2M7 }, kit.Casts());
    }

    [Fact]
    public void Drinks_a_stamina_potion_when_allowed_and_tops_up_to_ninety()
    {
        var (kit, restam) = Make();
        restam.Settings.UseStamPotion = true;
        kit.Carry(0x900, "Stamina Elixir");
        kit.SetVitals(100, 40, 100);
        kit.Tick();
        Assert.Equal("Use 900", kit.Host.Sent.Single());

        kit.Host.RaiseUseDone(0);
        kit.SetVitals(100, 85, 100); // above the threshold but under 90%: keep going
        kit.Tick(4);
        Assert.Equal(2, kit.Host.Sent.Count(s => s == "Use 900"));

        kit.Host.RaiseUseDone(0);
        kit.SetVitals(100, 95, 100);
        kit.Tick(4);
        Assert.Equal(MacroState.Idle, kit.Engine.State);
    }

    [Fact]
    public void Pauses_after_repeated_failures()
    {
        var (kit, _) = Make();
        kit.SetVitals(100, 100, 45);
        for (int i = 0; i < 3; i++)
        {
            kit.Tick();
            kit.Host.ServerSays("You don't have enough Mana to cast this spell.");
            kit.Host.RaiseUseDone(0x0401);
        }
        kit.Tick(3);
        int casts = kit.Casts().Count;
        kit.Tick(20);
        Assert.Equal(casts, kit.Casts().Count);
        Assert.Equal(MacroState.Idle, kit.Engine.State);
    }
}
