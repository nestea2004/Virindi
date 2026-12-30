using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Models;
using AcClient.Core.Messages;
using AcClient.Core.World.Movement;

namespace AcClient.Core.Tests.Movement;

public class RemoteBodyTests
{
    private const float Dt = 1 / 60f, PlayerRadius = 0.68f, PlayerSolid = 0.48f;

    private static RemoteBody Monster(Vector2 at, float radius = 0.68f)
    {
        var b = new RemoteBody { Radius = radius, SolidRadius = radius * 0.7f };
        b.Place(at, 0);
        return b;
    }

    [Fact]
    public void Sliding_past_a_neighbour_cannot_push_a_creature_through_the_side_wall()
    {
        var body = Monster(Vector2.Zero);
        body.Carry(new Vector2(0, 3), 0);
        var neighbour = Player(new Vector2(0.4f, 0.7f));
        body.Step(Dt, 0, [neighbour], step => new Vector2(Math.Max(step.X, 0), step.Y));
        Assert.Equal(0, body.Position.X);
        Assert.True(body.Position.Y > 0);
    }

    [Fact]
    public void A_turn_to_face_someone_is_over_once_it_faces_them()
    {
        var m = Monster(Vector2.Zero);
        m.FaceTarget(() => new(Vector2.UnitX * 2, PlayerRadius));
        Assert.True(m.Turning);
        m.Step(Dt, 0, []);
        Assert.True(m.Turning);
        for (int i = 0; i < 30; i++) m.Step(Dt, 0, []);
        Assert.False(m.Turning);
        Assert.Equal(MathF.PI / 2, m.Heading, 4);
    }

    [Fact]
    public void A_turn_to_face_someone_who_is_gone_is_over()
    {
        var m = Monster(Vector2.Zero);
        m.FaceTarget(() => null);
        m.Step(Dt, 0, []);
        Assert.False(m.Turning);
    }

    [Fact]
    public void In_range_creature_finishes_turning_and_tracks_during_a_stationary_attack()
    {
        var m = Monster(Vector2.Zero);
        var foe = Vector2.UnitX * 2;
        RemoteBody.Goal? Target() => new(foe, PlayerRadius);
        m.Chase(Target, 1, false);
        m.FaceTarget(Target);
        for (int i = 0; i < 30; i++) m.Step(Dt, 0, []);
        Assert.True(m.Arrived);
        Assert.Equal(MathF.PI / 2, m.Heading, 4);
        m.Carry(default, 0);
        foe = -Vector2.UnitX * 5;
        for (int i = 0; i < 90; i++) m.Step(Dt, 0, []);
        m.ContinueFacing();
        for (int i = 0; i < 60; i++) m.Step(Dt, 0, []);
        m.Correct(default, 0);
        Assert.Equal(-MathF.PI / 2, m.Heading, 4);
        Assert.Equal(Vector2.Zero, m.Position);
        for (int i = 0; i < 70; i++) m.Step(Dt, 0, []);
        Assert.False(m.Busy);
    }

    [Fact]
    public void New_movement_or_missing_target_releases_facing()
    {
        var m = Monster(Vector2.Zero);
        m.FaceTarget(() => null);
        m.Step(Dt, 0, []);
        Assert.False(m.Busy);
        m.FaceTarget(() => new(Vector2.UnitX, 0));
        m.Carry(Vector2.UnitY, 0);
        m.Step(Dt, 0, []);
        Assert.Equal(0, m.Heading);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(200)]
    public void Blocked_stride_pauses_without_abandoning_the_chase(int fps)
    {
        var m = Monster(Vector2.Zero);
        m.Carry(new Vector2(0, 5), 0);
        m.Chase(() => new RemoteBody.Goal(new Vector2(0, 10), 0), 0, false);
        for (int i = 0; i < fps / 2; i++) m.Step(1f / fps, 0, [], _ => Vector2.Zero);
        Assert.True(m.StrideStopped);
        Assert.True(m.Chasing);
        Assert.False(m.Arrived);
        m.Step(1f / fps, 0, []);
        Assert.False(m.StrideStopped);
        Assert.True(m.Position.Y > 0);
    }

    [Fact]
    public void Expiring_run_rests_until_the_next_order()
    {
        var m = Monster(Vector2.Zero);
        m.Carry(new Vector2(0, 5), 0);
        for (int i = 0; i < 130; i++) m.Step(Dt, 0, []);
        Assert.True(m.StrideStopped);
        m.Carry(new Vector2(0, 5), 0);
        m.Step(Dt, 0, []);
        Assert.False(m.StrideStopped);
    }

    private static BodyObstacle Solid(RemoteBody b) => new(b.Position, b.SolidRadius, 0, b.Height);
    private static BodyObstacle Player(Vector2 at) => new(at, PlayerSolid, 0, 1.8f);

    [Theory]
    [InlineData(0.2f)] // a rat
    [InlineData(0.68f)]
    [InlineData(3f)]   // a golem
    public void It_stops_with_the_asked_gap_between_the_edges_whatever_its_size(float radius)
    {
        var player = Vector2.Zero;
        var m = Monster(new Vector2(0, 20), radius);
        m.Carry(new Vector2(0, 10), 0);
        m.Chase(() => new RemoteBody.Goal(player, PlayerRadius), 0.6f, stick: false);
        float nearest = float.MaxValue;
        for (int i = 0; i < 240; i++)
        {
            m.Step(Dt, 0, [Player(player)]);
            nearest = MathF.Min(nearest, m.Position.Length() - radius - PlayerRadius);
        }
        Assert.True(m.Arrived);
        Assert.Equal(0.6f, nearest, 0.01f);
        Assert.Equal(MathF.PI, MathF.Abs(m.Heading), 0.01f); // facing south, at the player
    }

    [Fact]
    public void It_sets_off_again_when_the_player_runs_on()
    {
        var player = Vector2.Zero;
        var m = Monster(new Vector2(0, 5));
        m.Carry(new Vector2(0, 8), 0);
        m.Chase(() => new RemoteBody.Goal(player, PlayerRadius), 0.6f, stick: false);
        for (int i = 0; i < 60; i++) m.Step(Dt, 0, []);
        Assert.True(m.Arrived);
        player = new Vector2(0, -6);
        m.Step(Dt, 0, []);
        Assert.False(m.Arrived);
        for (int i = 0; i < 90; i++) m.Step(Dt, 0, []);
        Assert.True(m.Arrived);
        Assert.Equal(0.6f + 2 * PlayerRadius, Vector2.Distance(player, m.Position), 0.02f);
    }

    [Fact]
    public void A_pack_spreads_round_the_player_without_running_into_each_other_or_past()
    {
        var player = Vector2.Zero;
        var pack = Enumerable.Range(0, 6).Select(i => Monster(new Vector2(i * 1.1f - 2.6f, 12 + i % 2 * 1.3f))).ToList();
        foreach (var m in pack)
        {
            m.Carry(new Vector2(0, 9), 0);
            m.Chase(() => new RemoteBody.Goal(player, PlayerRadius), 0.6f, stick: true);
        }
        for (int i = 0; i < 300; i++)
        {
            foreach (var m in pack)
                m.Step(Dt, 0, [Player(player), .. pack.Where(o => o != m).Select(Solid)]);
            for (int a = 0; a < pack.Count; a++)
            {
                Assert.True(pack[a].Position.Length() >= pack[a].SolidRadius + PlayerSolid - 0.01f, $"inside the player at step {i}");
                Assert.True(pack[a].Position.Y > 0 || pack[a].Position.Length() < 4, $"ran past at step {i}");
                for (int b = a + 1; b < pack.Count; b++)
                    Assert.True(Vector2.Distance(pack[a].Position, pack[b].Position) >= pack[a].SolidRadius * 2 - 0.01f, $"{a} in {b} at step {i}");
            }
        }
        Assert.All(pack, m => Assert.InRange(m.Position.Length(), 1f, 5f));
    }

    [Fact]
    public void The_servers_position_is_glided_to()
    {
        var m = Monster(Vector2.Zero);
        Assert.True(m.Correct(new Vector2(2, 0), 1f));
        Assert.Equal(1f, m.Heading);
        float largest = 0;
        for (int i = 0; i < 120; i++)
        {
            var before = m.Position;
            m.Step(Dt, 0, []);
            largest = MathF.Max(largest, Vector2.Distance(before, m.Position));
        }
        Assert.InRange(largest, 0.01f, 0.3f);
        Assert.Equal(2f, m.Position.X, 0.06f);
        Assert.False(m.Busy);
    }

    [Fact]
    public void Far_off_it_is_put_there()
    {
        var m = Monster(Vector2.Zero);
        Assert.False(m.Correct(new Vector2(50, 0), 0));
        Assert.Equal(new Vector2(50, 0), m.Position);
    }

    [Fact]
    public void A_position_inside_the_player_leaves_it_at_the_players_edge()
    {
        var m = Monster(new Vector2(0, 2));
        m.Correct(new Vector2(0, 0.3f), 0);
        for (int i = 0; i < 180; i++) m.Step(Dt, 0, [Player(Vector2.Zero)]);
        Assert.InRange(m.Position.Length(), PlayerSolid + m.SolidRadius - 0.01f, 1.3f);
        Assert.False(m.Busy);
    }

    [Fact]
    public void Shut_off_from_the_servers_position_by_a_wall_it_is_put_there_in_the_end()
    {
        var m = Monster(Vector2.Zero);
        m.Correct(new Vector2(5, 0), 0);
        for (int i = 0; i < 90; i++) m.Step(Dt, 0, [], _ => Vector2.Zero);
        Assert.Equal(5f, m.Position.X, 0.01f);
    }

    [Fact]
    public void One_that_strikes_keeps_at_arms_length_for_a_second()
    {
        var player = Vector2.Zero;
        var m = Monster(new Vector2(0, 2));
        m.Carry(new Vector2(0, 6), 0);
        m.Carry(default, 0); // the swing
        m.StickTo(() => new RemoteBody.Goal(player, PlayerRadius));
        for (int i = 0; i < 50; i++)
        {
            player += new Vector2(0, -8 * Dt); // running from it
            m.Step(Dt, 0, [Player(player)]);
        }
        Assert.Equal(0.3f + 2 * PlayerRadius, Vector2.Distance(player, m.Position), 0.02f);
        for (int i = 0; i < 60; i++) m.Step(Dt, 0, []);
        var stood = m.Position;
        player += new Vector2(0, -20);
        m.Step(Dt, 0, []);
        Assert.Equal(stood, m.Position); // and then lets go
    }

    [Fact]
    public void A_move_to_a_spot_ends_there()
    {
        var m = Monster(Vector2.Zero);
        m.Carry(new Vector2(0, 5), 0);
        m.Chase(() => new RemoteBody.Goal(new Vector2(0, 4), 0), -m.Radius, stick: false);
        for (int i = 0; i < 240; i++) m.Step(Dt, 0, []);
        Assert.Equal(4f, m.Position.Y, 0.01f);
    }

    [Fact]
    public void Short_ways_are_walked_unless_it_must_run()
    {
        var order = new MotionTarget(1, 0, default, 0, 2, 0.6f, MoveToFlags.CanWalk | MoveToFlags.CanRun, 15);
        Assert.True(order.Walks(10));
        Assert.False(order.Walks(20));
        Assert.False((order with { Flags = MoveToFlags.CanRun }).Walks(1)); // a monster on the attack
    }

    [Fact]
    public void A_persons_solid_body_is_narrower_than_the_radius_distances_go_by()
    {
        if (!File.Exists(TestDats.File("client_portal.dat"))) return;
        using var dats = new DatCollection(TestDats.Folder);
        var human = new ModelLibrary(dats.Portal).GetSetup(0x02000001)!;
        float solid = human.CylSpheres.Count > 0 ? human.CylSpheres.Max(c => c.Radius) : human.Spheres.Max(s => s.Radius);
        Assert.Equal(PlayerSolid, solid, 0.02f);
        Assert.Equal(PlayerRadius, human.Radius, 0.02f);
    }
}
