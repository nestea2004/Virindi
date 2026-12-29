using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Movement;
using Xunit;

namespace AcClient.Core.Tests.Movement;

public class DirectedJumpTests
{
    /// <summary>Keys held only on the frame the jump is let go carry the whole leap, at the heading given.</summary>
    [Theory]
    [InlineData(90, 1, 0, 1, 0)]    // facing east, forward
    [InlineData(90, -1, 0, -1, 0)]  // back
    [InlineData(180, 1, 0, 0, -1)]  // facing south, forward
    [InlineData(0, 0, -1, -1, 0)]   // facing north, left
    [InlineData(0, 0, 0, 0, 0)]     // in place
    public void Leaps_where_the_keys_point(float degrees, int forward, int strafe, int east, int north)
    {
        var (run, up) = Leap(degrees, forward, strafe, walk: false);
        Assert.True(up);
        Assert.Equal((east, north), (Sign(run.X), Sign(run.Y)));
        if (forward <= 0) return;
        var (walked, _) = Leap(degrees, forward, strafe, walk: true);
        Assert.True(walked.Length() < run.Length() * 0.9f); // shift: a shorter jump
    }

    private static int Sign(float v) => MathF.Abs(v) < 0.05f ? 0 : MathF.Sign(v);

    private static (Vector2 Moved, bool Jumped) Leap(float degrees, int forward, int strafe, bool walk)
    {
        var motion = new PlayerMotion((_, _) => 0f);
        motion.Reset(new Position(0xA9B40011, new Vector3(96, 96, 0), Quaternion.Identity));
        motion.Face(degrees * MathF.PI / 180);
        motion.JumpExtent = 0.5f;
        var from = motion.Position!.Value.Global;
        bool jumped = motion.Update(new MovementInput(forward, strafe, 0, walk, Jump: true), 1 / 60f).Jumped;
        for (int i = 0; i < 600 && !motion.OnGround; i++) motion.Update(MovementInput.None, 1 / 60f);
        Assert.True(motion.OnGround);
        return (new Vector2(motion.Position!.Value.Global.X - from.X, motion.Position!.Value.Global.Y - from.Y), jumped);
    }
}
