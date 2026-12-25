using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Movement;

public class StandingJumpTests
{
    private const float Tick = 1 / 60f;

    private static (PlayerMotion Motion, StandingJump Jump) Start()
    {
        var motion = new PlayerMotion((x, y) => 0f) { JumpExtent = 1f, RunRate = 2f };
        motion.Reset(new Position(OutdoorCells.CellId(0x10, 0x10, 96, 20), new Vector3(96, 20, 0), OutdoorCells.RotationFor(0)));
        return (motion, new StandingJump());
    }

    private static float North(PlayerMotion m) => m.Position!.Value.Global.Y;

    [Fact]
    public void Space_then_forward_stands_still_and_leaps_forward()
    {
        var (motion, jump) = Start();
        float from = North(motion);
        motion.Update(jump.Filter(new(), charging: true), Tick);
        for (int i = 0; i < 60; i++) Assert.False(motion.Update(jump.Filter(new(Forward: 1), charging: true), Tick).SendMoveToState);
        Assert.Equal(from, North(motion));

        Assert.True(motion.Update(jump.Filter(new(Forward: 1, Jump: true), charging: false), Tick).Jumped);
        Assert.Equal(8f, motion.JumpVelocity.Y, 2);
        Assert.True(motion.JumpVelocity.Z > 5);
        for (int i = 0; i < 300 && !motion.OnGround; i++) motion.Update(jump.Filter(new(), charging: false), Tick);
        Assert.InRange(North(motion) - from, 11f, 14f); // about 1.57 s in the air at 8 m/s
    }

    [Fact]
    public void Turning_is_free_while_charging()
    {
        var (motion, jump) = Start();
        var keys = jump.Filter(new(Turn: 1), charging: true);
        Assert.Equal(1, keys.Turn);
        Assert.Equal(new MovementInput(Turn: 1), jump.Filter(new(Forward: 1, Strafe: 1, Turn: 1), charging: true)); // still a standing one
    }

    [Fact]
    public void Charging_on_the_run_keeps_running()
    {
        var (_, jump) = Start();
        jump.Filter(new(Forward: 1), charging: false);
        Assert.Equal(1, jump.Filter(new(Forward: 1), charging: true).Forward);
        Assert.Equal(1, jump.Filter(new(Forward: 1), charging: true).Forward);
    }

    [Fact]
    public void A_cancelled_charge_lets_go()
    {
        var (_, jump) = Start();
        jump.Filter(new(), charging: true);
        Assert.Equal(1, jump.Filter(new(Forward: 1), charging: false).Forward);
        Assert.Equal(1, jump.Filter(new(Forward: 1), charging: true).Forward);
    }
}
