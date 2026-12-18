using System.Numerics;
using AcClient.Core.World;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Physics;

/// <summary>PlayerMotion driven by an external collision resolver (ResolvesGround + ApplyResolved).</summary>
public class ResolvedMotionTests
{
    private const float Tick = 1f / 60f;

    private static PlayerMotion Start(float z = 10)
    {
        var motion = new PlayerMotion((_, _) => 0f) { ResolvesGround = true };
        motion.Reset(new Position(OutdoorCells.CellId(0xA9, 0xB4, 50, 50), new Vector3(50, 50, z), OutdoorCells.RotationFor(0)));
        return motion;
    }

    private static Vector3 Global(PlayerMotion m) => m.Position!.Value.Global;

    [Fact]
    public void Update_leaves_z_to_the_resolver()
    {
        var motion = Start();
        motion.Update(new MovementInput(Forward: 1), Tick);
        Assert.Equal(10f, motion.Position!.Value.Local.Z, 3); // no snapping to the 0 m terrain
        Assert.True(motion.OnGround);
    }

    [Fact]
    public void Walking_off_a_ledge_falls_and_landing_reports_it()
    {
        var motion = Start();
        motion.Update(new MovementInput(Forward: 1), Tick);
        Assert.False(motion.ApplyResolved(Global(motion), onGround: false, indoorCell: 0));
        Assert.False(motion.OnGround);

        float z0 = Global(motion).Z;
        for (int i = 0; i < 10; i++) motion.Update(new MovementInput(Forward: 1), Tick);
        Assert.True(Global(motion).Z < z0, "falls");
        Assert.True(Global(motion).Y > 50.1f, "keeps its forward speed");

        Assert.True(motion.ApplyResolved(Global(motion) with { Z = 5 }, onGround: true, indoorCell: 0));
        Assert.True(motion.OnGround);
        Assert.Equal(5f, motion.Position!.Value.Local.Z, 3);
    }

    [Fact]
    public void Indoor_cell_is_reported_and_kept_past_the_landblock_edge()
    {
        var motion = Start();
        var g = Global(motion);
        motion.ApplyResolved(g, onGround: true, indoorCell: 0xA9B40105);
        Assert.Equal(0xA9B40105u, motion.Position!.Value.Cell);

        // An indoor position stays in its cell's landblock even beyond 192 m.
        motion.ApplyResolved(new Vector3(0xA9 * 192f + 195f, g.Y, g.Z), onGround: true, indoorCell: 0xA9B40105);
        Assert.Equal(195f, motion.Position!.Value.Local.X, 3);

        motion.ApplyResolved(new Vector3(0xA9 * 192f + 195f, g.Y, g.Z), onGround: true, indoorCell: 0);
        var p = motion.Position!.Value;
        Assert.Equal(0xAA, p.LandblockX);
        Assert.False(p.IsIndoors);
        Assert.Equal(3f, p.Local.X, 3);
    }

    [Fact]
    public void A_ceiling_stops_the_rise()
    {
        var motion = Start();
        motion.Update(new MovementInput(Jump: true), Tick);
        Assert.False(motion.OnGround);
        motion.ApplyResolved(Global(motion), onGround: false, indoorCell: 0, blockedAbove: true);
        float z = Global(motion).Z;
        motion.Update(MovementInput.None, Tick);
        Assert.True(Global(motion).Z <= z);
    }
}
