using System.Numerics;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using Xunit;

namespace AcClient.Core.Tests.Automation.Nav;

public class JumpModuleTests
{
    private readonly FakeBotHost _host = new();
    private readonly JumpModule _jump = new();
    private readonly MetaModule _meta = new();
    private readonly Walker _walker = new();
    private readonly BotEngine _engine;
    private DateTime _now = new(2026, 1, 1);

    /// <summary>Something else that would steer: it must be out of control while jumping.</summary>
    private sealed class Walker : BotModule
    {
        public int Ticks;
        public override MacroState State => MacroState.Nav;
        public override int Priority => 10;
        public override bool WantsControl(BotContext ctx) => true;
        public override BotStatus Tick(BotContext ctx) { Ticks++; ctx.Host.Steering.Steer(1, true); return BotStatus.Running; }
    }

    public JumpModuleTests()
    {
        _engine = new BotEngine(_host, [_jump, _meta, _walker]);
        Face(0);
        _engine.Tick(_now);
    }

    private void Face(double degrees) => _host.PlacePlayer(new Position(0xA9B40011, new Vector3(10, 10, 0),
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(-degrees * Math.PI / 180))));

    private void Go(double seconds) { for (double t = 0; t < seconds - 0.001; t += 0.1) _engine.Tick(_now = _now.AddSeconds(0.1)); }

    [Theory]
    [InlineData("jumpsw", "180 500", 180.0, 500, 1, 0, true)]
    [InlineData("jumpw", "1000", null, 1000, 1, 0, false)]   // one number is the time held
    [InlineData("jumpsx", "10", null, 10, -1, 0, true)]
    [InlineData("jumpswz", "0 100", 0.0, 100, 1, -1, true)]
    [InlineData("JumpC", "90 300", 90.0, 300, 0, 1, false)]
    [InlineData("jump", "", null, 0, 0, 0, false)]
    public void Reads_utilitybelts_jumps(string verb, string rest, double? heading, double ms, int forward, int strafe, bool walk) =>
        Assert.Equal(new JumpOrder(heading, ms, forward, strafe, walk), JumpOrder.Parse(verb, rest, out _));

    [Theory]
    [InlineData("jumpq", "100")]
    [InlineData("jumpw", "90 2000")]
    [InlineData("jumpw", "400 100")]
    [InlineData("jumpw", "north 100")]
    [InlineData("jumpw", "1 2 3")]
    public void Refuses_what_does_not_read(string verb, string rest)
    {
        Assert.Null(JumpOrder.Parse(verb, rest, out string error));
        Assert.NotEqual("", error);
    }

    [Fact]
    public void Turns_then_charges_then_leaps_and_gives_control_back_on_landing()
    {
        _engine.Start();
        Go(0.3);
        _meta.Ub(_engine.Context, "jumpsw 180 500");
        Go(0.5);
        Assert.Same(_jump, _engine.Current);
        Assert.Equal(MathF.PI, _host.FakeSteering.Heading!.Value, 3);
        Assert.False(_host.FakeSteering.Running);
        Assert.Null(_host.LastLeap);
        int walked = _walker.Ticks;

        Face(178); // near enough: the leap itself is exact
        Go(0.4);
        Assert.Null(_host.LastLeap); // still charging
        Go(0.3);
        var leap = _host.LastLeap!.Value;
        Assert.Equal((0.5f, 1, 0, true), (leap.Power, leap.Forward, leap.Strafe, leap.Walk));
        Assert.Equal(MathF.PI, leap.Heading!.Value, 3);

        _host.NavJumps++;
        _host.NavAirborne = true;
        Go(2);
        Assert.True(_jump.Jumping);
        Assert.Equal(walked, _walker.Ticks);
        _host.NavAirborne = false;
        Go(0.4);
        Assert.False(_jump.Jumping);
        Assert.True(_walker.Ticks > walked);
        Assert.Single(_host.Sent, "Jump");
    }

    [Fact]
    public void Works_with_the_macro_stopped_and_tries_three_times()
    {
        _meta.Ub(_engine.Context, "jumpw 100");
        Go(6);
        Assert.Equal(3, _host.Sent.Count(s => s == "Jump"));
        Assert.Null(_host.LastLeap!.Value.Heading);
        Assert.False(_jump.Jumping);
    }

    [Fact]
    public void The_players_keys_hold_it_off_and_stopping_the_macro_drops_it()
    {
        _engine.Start();
        _host.NavPlayerControlling = true;
        _meta.Ub(_engine.Context, "jumpw 0 100");
        Go(2);
        Assert.Null(_host.LastLeap);
        _engine.Stop();
        _host.NavPlayerControlling = false;
        Go(2);
        Assert.Null(_host.LastLeap);
        Assert.False(_jump.Jumping);
    }

    [Fact]
    public void Gives_up_when_it_cannot_turn_or_a_portal_takes_it()
    {
        _meta.Ub(_engine.Context, "jumpw 180 100");
        Go(JumpModule.TurnTimeout + 0.5);
        Assert.False(_jump.Jumping);
        _meta.Ub(_engine.Context, "jumpw 180 100");
        Go(0.3);
        _host.NavTeleporting = true;
        Go(0.2);
        Assert.False(_jump.Jumping);
        Assert.Null(_host.LastLeap);
    }

    [Fact]
    public void Virinditanks_jump_has_its_heading_first()
    {
        _meta.Vt(_engine.Context, "jump 0 false 300");
        Go(0.7);
        Assert.Equal((0.3f, 1, 0f), (_host.LastLeap!.Value.Power, _host.LastLeap.Value.Forward, _host.LastLeap.Value.Heading!.Value));
    }
}
