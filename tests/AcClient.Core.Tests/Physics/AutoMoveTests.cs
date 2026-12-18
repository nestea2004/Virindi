using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Physics;

/// <summary>Server-ordered MoveTo / TurnTo steering, run through the real prediction.</summary>
public class AutoMoveTests
{
    private const float Tick = 1f / 30f;

    private static PlayerMotion At(float x, float y, float heading)
    {
        var m = new PlayerMotion((_, _) => 0f);
        m.Reset(new Position(OutdoorCells.CellId(0xA9, 0xB4, x, y), new Vector3(x, y, 0), OutdoorCells.RotationFor(heading)));
        return m;
    }

    private static int Drive(PlayerMotion motion, AutoMove auto, int maxTicks = 600)
    {
        for (int i = 0; i < maxTicks; i++)
        {
            var p = motion.Position!.Value;
            if (auto.Next(p.Global, motion.Heading) is not { } input) { motion.Update(MovementInput.None, Tick); return i; }
            motion.Update(input, Tick);
        }
        return -1;
    }

    [Fact]
    public void Move_to_object_arrives_in_range_and_faces_it()
    {
        var motion = At(50, 50, heading: MathF.PI); // facing south, target to the north-east
        var target = new Vector3(0xA9 * 192f + 60, 0xB4 * 192f + 58, 0);
        var auto = new AutoMove(() => target, move: true, arriveDistance: 1.5f);
        Assert.True(Drive(motion, auto) > 0);

        var p = motion.Position!.Value.Global;
        float distance = new Vector2(target.X - p.X, target.Y - p.Y).Length();
        Assert.InRange(distance, 0.5f, 1.6f);
        float facing = MathF.Atan2(target.X - p.X, target.Y - p.Y) - motion.Heading;
        Assert.True(MathF.Abs(MathF.Atan2(MathF.Sin(facing), MathF.Cos(facing))) < 0.15f);
        Assert.True(motion.State.IsIdle);
    }

    [Fact]
    public void Turn_to_heading_stops_near_it()
    {
        var motion = At(50, 50, heading: 0);
        var auto = new AutoMove(null, move: false, arriveDistance: 0, finalHeading: MathF.PI / 2);
        Assert.True(Drive(motion, auto) > 0);
        Assert.InRange(motion.Heading, MathF.PI / 2 - 0.15f, MathF.PI / 2 + 0.15f);
    }

    [Fact]
    public void A_vanished_target_ends_the_order()
    {
        var auto = new AutoMove(() => null, move: true, arriveDistance: 1);
        Assert.Null(auto.Next(Vector3.Zero, 0));
    }
}
