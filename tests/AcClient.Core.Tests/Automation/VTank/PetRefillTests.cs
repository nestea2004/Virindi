using AcClient.Core.Automation;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Xunit;

namespace AcClient.Core.Tests.Automation.VTank;

public class PetRefillTests
{
    private readonly FakeBotHost _host = new();
    private readonly MaintenanceModule _module = new();
    private readonly BotEngine _engine;
    private readonly WorldObject _device;
    private readonly DateTime _start = new(2026, 12, 1);

    public PetRefillTests()
    {
        var combat = new CombatModule();
        _engine = new BotEngine(_host, [_module, combat]);
        _module.Settings.SummonPets = true;
        _module.Settings.PetDevices = ["Fire Essence"];
        _module.Settings.PetMonsterDensity = 5;
        combat.Settings.Enabled = combat.Settings.AttackAny = true;
        _device = _host.Carry(new WorldObject(1) { Name = "Fire Essence", Details = { Structure = 2, MaxStructure = 50 } });
        _host.Carry(new WorldObject(2) { Name = "Encapsulated Spirit", WeenieClassId = 49485 });
        _engine.Start();
    }

    [Fact]
    public void Idle_refill_is_opt_in_and_waits_for_an_updated_charge_count()
    {
        _engine.Tick(_start);
        Assert.Empty(_host.Sent);
        Assert.True(MetaOptions.Set(_engine.Context, "PetRefillCount-Idle", "2"));
        Assert.False(MetaOptions.Set(_engine.Context, "PetRefillCount-Idle", "2.5"));
        Assert.False(MetaOptions.Set(_engine.Context, "PetRefillCount-Idle", "51"));
        _engine.Tick(_start.AddSeconds(1));
        Assert.Equal("UseWith 2 1", Assert.Single(_host.Sent));
        _host.RaiseUseDone();
        _engine.Tick(_start.AddSeconds(6));
        Assert.Single(_host.Sent);
        _device.Details.Structure = 50;
        _engine.Tick(_start.AddSeconds(7));
        Assert.Single(_host.Sent);
        _device.Details.Structure = 0;
        _engine.Tick(_start.AddSeconds(8));
        Assert.Equal(2, _host.Sent.Count);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Nearby_target_selects_normal_threshold(int count, bool expected)
    {
        _module.Settings.PetRefillIdle = 9;
        Assert.True(MetaOptions.Set(_engine.Context, "PetRefillCount-Normal", count.ToString()));
        _host.Add(new WorldObject(4) { Name = "Drudge", Type = ItemType.Creature,
            DescriptionFlags = ObjectDescriptionFlags.Attackable, Position = _host.Player!.Position });
        _engine.Tick(_start);
        Assert.Equal(expected, _host.Sent.Contains("UseWith 2 1"));
    }

    [Fact]
    public void Explicit_refusal_allows_retry_after_backoff()
    {
        _module.Settings.PetRefillIdle = 2;
        _engine.Tick(_start);
        _host.RaiseUseDone(0x001D);
        _engine.Tick(_start.AddSeconds(15));
        Assert.Single(_host.Sent);
        _engine.Tick(_start.AddSeconds(31));
        Assert.Equal(2, _host.Sent.Count(s => s == "UseWith 2 1"));
    }

    [Fact]
    public void Empty_only_mode_requires_exact_name_and_known_charges()
    {
        _module.Settings.PetRefillIdle = 0;
        _device.Details.Structure = null;
        _host.Carry(new WorldObject(3) { Name = "Fire Essence II", Details = { Structure = 0 } });
        _engine.Tick(_start);
        Assert.Equal("Appraise 1", Assert.Single(_host.Sent));
        _device.Details.Structure = 0;
        _host.Remove(2);
        _engine.Tick(_start.AddSeconds(2));
        Assert.Single(_host.Sent);
    }
}
