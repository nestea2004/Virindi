using System.Numerics;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Scenery;

namespace AcClient.Core.Tests.Cells;

public class GroundHolesTests
{
    private static (Plane[], Vector3[]) Box(Vector3 min, Vector3 max) =>
        ([], [min, max, new(min.X, max.Y, min.Z), new(max.X, min.Y, max.Z)]); // its own box bounds it

    private static readonly Vector3 A = new(0, 0, 0), B = new(24, 0, 0), C = new(0, 24, 0);

    private static float Area(List<Vector3> weights)
    {
        float area = 0;
        Vector3 At(Vector3 w) => A * w.X + B * w.Y + C * w.Z;
        for (int i = 0; i < weights.Count; i += 3)
        {
            float z = Vector3.Cross(At(weights[i + 1]) - At(weights[i]), At(weights[i + 2]) - At(weights[i])).Z;
            Assert.True(z >= -1e-3f); // wound as before
            area += z / 2;
        }
        return area;
    }

    [Fact]
    public void A_passage_through_the_ground_leaves_a_hole_its_own_size()
    {
        var left = new GroundHoles([Box(new(2, 2, -3), new(4, 5, 2))]).Cut(A, B, C);
        Assert.Equal(288 - 6, Area(left!), 2);
    }

    [Fact]
    public void Two_rooms_side_by_side_leave_one_hole()
    {
        var left = new GroundHoles([Box(new(2, 2, -3), new(4, 5, 2)), Box(new(4, 2, -3), new(6, 5, 2))]).Cut(A, B, C);
        Assert.Equal(288 - 12, Area(left!), 2);
    }

    [Fact]
    public void A_building_loses_its_underside_over_the_stairs_but_no_floor()
    {
        var holes = new GroundHoles([Box(new(2, 2, -3), new(4, 5, 2))]);
        Assert.NotNull(holes.OpenUnderside(new([A, C, B]), Matrix4x4.Identity)); // faces down
        Assert.Null(holes.OpenUnderside(new([A, B, C]), Matrix4x4.Identity));
        Assert.Null(holes.OpenUnderside(new([A, C, B]), Matrix4x4.CreateTranslation(100, 0, 0)));
    }

    [Fact]
    public void A_trapdoor_in_a_floor_on_the_ground_opens_it_too()
    {
        var holes = new GroundHoles([Box(new(2, 2, -5), new(8, 8, 0)), Box(new(2, 2, 0), new(8, 8, 3))]);
        Assert.Null(holes.Cut(A, B, C));
        holes.AddOpening([new(3, 3, 0), new(5, 3, 0), new(5, 4, 0), new(3, 4, 0)], Vector3.Zero, Quaternion.Identity);
        holes.AddOpening([new(6, 3, 0), new(6, 5, 0), new(6, 5, 2), new(6, 3, 2)], Vector3.Zero, Quaternion.Identity); // a doorway: no hole
        Assert.Equal(288 - 2, Area(holes.Cut(A, B, C)!), 2);
    }

    [Fact]
    public void Floors_on_the_ground_rooms_under_it_and_rooms_elsewhere_leave_it_whole()
    {
        Assert.Null(new GroundHoles([Box(new(2, 2, 0), new(4, 5, 3)), Box(new(2, 2, -5), new(4, 5, -1)), Box(new(20, 20, -3), new(23, 23, 3))]).Cut(A, B, C));
    }

    /// <summary>A flat roof as a model, its corners given anticlockwise from above.</summary>
    private static ModelMesh Roof(params Vector3[] corners)
    {
        var part = new ModelSubmesh();
        part.Positions.AddRange(corners);
        for (int i = 1; i + 1 < corners.Length; i++) part.Indices.AddRange([0, i, i + 1]);
        return new ModelMesh { Submeshes = [part] };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // faces down: hides the hole just as well
    public void Ground_is_missed_only_where_a_room_reaches_out_from_under_its_building(bool down)
    {
        var holes = new GroundHoles([Box(new(2, 2, -3), new(6, 5, 2))]);
        Assert.Equal(12, Area(holes.Bare(A, B, C)!), 2);
        Vector3[] roof = [new(0, 0, 4), new(4, 0, 4), new(4, 6, 4), new(0, 6, 4)];
        if (down) Array.Reverse(roof);
        holes.AddCover(Roof(roof), Matrix4x4.CreateTranslation(1, 0, 0));
        Assert.Equal(3, Area(holes.Bare(A, B, C)!), 2);
        Assert.Equal(288 - 12, Area(holes.Cut(A, B, C)!), 2); // the hole itself is as it was
        holes.AddCover(Roof(roof), Matrix4x4.CreateTranslation(3, 0, 0));
        Assert.Null(holes.Bare(A, B, C));
    }

    [Fact]
    public void Whole_ground_misses_nothing() => Assert.Null(new GroundHoles([Box(new(2, 2, 0), new(4, 5, 3))]).Bare(A, B, C));
}
