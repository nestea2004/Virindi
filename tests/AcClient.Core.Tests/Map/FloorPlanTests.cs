using System.Numerics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Cells;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Map;
using Xunit;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Map;

public class FloorPlanTests(ITestOutputHelper output)
{
    /// <summary>Real dungeons: a floor at the foot of nearly every cell, with walls round them.</summary>
    [Theory]
    [InlineData(0x00, 0x02)]
    [InlineData(0x00, 0x07)]
    [InlineData(0x01, 0xF5)]
    public void A_dungeon_has_floors_and_walls(int x, int y)
    {
        if (!File.Exists(TestDats.File("client_cell_1.dat"))) return;
        using var dats = new DatCollection(TestDats.Folder);
        var library = new CellLibrary(dats);
        var cells = library.ReadCells(x, y);
        var plan = FloorPlan.Load(library, x, y);
        output.WriteLine($"{x:X2}{y:X2}: {cells.Count} cells; " + string.Join("; ", plan.Levels.Select(l => $"{l.Low:0.0}..{l.High:0.0}: {l.Floor.Count / 3} tris, {l.Walls.Count / 2} walls")));
        Assert.NotEmpty(cells);
        Assert.Contains(plan.Levels, l => l.Walls.Count > 0);
        Assert.All(plan.Levels, l =>
        {
            Assert.Equal(0, l.Floor.Count % 3);
            Assert.Equal(0, l.Walls.Count % 2);
            Assert.True(l.Low <= l.High);
        });

        // Floors, not ceilings: some level starts or passes at the foot of nearly every cell.
        int found = 0, all = 0;
        foreach (var cell in cells)
        {
            if (library.GetStructure(cell) is not { } shape || shape.Vertices.Count == 0) continue;
            float foot = shape.Vertices.Values.Min(v => Vector3.Transform(v.Position, cell.Frame.Orientation).Z) + cell.Frame.Origin.Z;
            all++;
            if (plan.Levels.Any(l => foot >= l.Low - 1f && foot <= l.High + 1f)) found++;
        }
        Assert.True(found > all * 0.8, $"{found} of {all} cells have a floor at their foot");
    }

    [Fact]
    public void Heights_off_a_level()
    {
        var level = new PlanLevel(0, 6, [], []);
        Assert.Equal(0, level.HeightOff(3));
        Assert.Equal(2, level.HeightOff(8));
        Assert.Equal(-1, level.HeightOff(-1));
    }

    [Fact]
    public void The_radar_leaves_out_scenery_but_keeps_what_matters()
    {
        static WorldObject O(ItemType type, ObjectDescriptionFlags flags = 0, RadarBehavior show = 0)
        {
            var o = new WorldObject(0x80000001) { Type = type, DescriptionFlags = flags };
            o.Details.RadarBehavior = (byte)show;
            return o;
        }
        Assert.False(RadarBlips.IsShown(O(ItemType.Misc)));
        Assert.True(RadarBlips.IsShown(O(ItemType.Misc, show: RadarBehavior.ShowAlways)));
        Assert.False(RadarBlips.IsShown(O(ItemType.Misc, ObjectDescriptionFlags.Door)));
        Assert.False(RadarBlips.IsShown(O(ItemType.Misc, ObjectDescriptionFlags.Door, RadarBehavior.ShowAlways)));
        Assert.True(RadarBlips.IsShown(O(ItemType.Portal)));
        Assert.True(RadarBlips.IsShown(O(ItemType.Creature, ObjectDescriptionFlags.Attackable)));
        Assert.False(RadarBlips.IsShown(O(ItemType.Creature, ObjectDescriptionFlags.Attackable, RadarBehavior.ShowNever)));
        Assert.Equal("Monster", RadarBlips.NameOf(BlipKind.Creature));
    }
}
