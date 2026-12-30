using System.Numerics;
using AcClient.Core.World.Map;

namespace AcClient.Core.Tests.Map;

public class AtlasTests
{
    [Fact]
    public void A_dungeon_entered_by_a_portal_has_one_and_places_know_their_room()
    {
        var places = MapPlaces.Parse("""
            {"locations":[
              {"name":"Deep Hole","type":"Dungeon","ns":-21.54,"ew":-1.7,"cell":"7D640150","lb":"545A"},
              {"name":"Deep Hole Portal","type":"Portal","ns":-21.54,"ew":-1.7,"cell":"7D640150","dest":{"cell":"545A013C"}},
              {"name":"Stairs Down","type":"Dungeon","ns":10,"ew":10,"cell":"8E8E0001","lb":"0123"},
              {"name":"Way Off","type":"Portal","ns":5,"ew":5,"cell":"8E8E0002","dest":{"cell":"A9B40001"}}]}
            """);
        var hole = Assert.Single(places, p => p.Name.StartsWith("Deep Hole"));
        Assert.True(hole.HasPortal);
        Assert.Equal(0x7D640150u, hole.Room);
        Assert.False(places.Single(p => p.Name == "Stairs Down").HasPortal);
        var way = places.Single(p => p.Name == "Way Off");
        Assert.True(way.HasPortal);
        Assert.Equal(0u, way.Room);
    }

    [Theory]
    [InlineData("42.1N, 33.6E", 42.1f, 33.6f)]
    [InlineData("https://example.test/map/?coords=42.1N%2C33.6E&zoom=1075.12&theme=dark", 42.1f, 33.6f)]
    [InlineData("  8.1s 73.0w ", -8.1f, -73f)]
    [InlineData("Your location is: 0.0N, 101.9W", 0f, -101.9f)]
    public void Coordinates_are_found_in_what_is_typed_or_pasted(string text, float ns, float ew)
    {
        Assert.True(MapPlaces.TryFindCoordinates(text, out var at));
        Assert.Equal(ns, at.NorthSouth, 3);
        Assert.Equal(ew, at.EastWest, 3);
    }

    [Theory, InlineData("Holtburg"), InlineData(""), InlineData("120.0N, 5.0E"), InlineData("100% sure")]
    public void Other_text_has_none(string text) => Assert.False(MapPlaces.TryFindCoordinates(text, out _));

    private const string File = """
        {"locations":[
          {"name":"Holtburg","type":"Town","ns":42.08,"ew":33.6},
          {"name":"Hidden Camp","type":"Town","ns":-50.0,"ew":-20.0},
          {"name":"Test Cave","type":"Dungeon","ns":41.2,"ew":33.3,"lb":"01F6","minLevel":15},
          {"name":"Test Cave Portal","type":"Portal","ns":41.21,"ew":33.32,"dest":{"cell":"01F60100","place":"dungeon"}},
          {"name":"Portal to Arwic","type":"Portal","ns":42.0,"ew":33.0,"dest":{"cell":"C6A90001","ns":33.6,"ew":56.8}},
          {"name":"Deep Vendor","type":"Vendor","cell":"00070114","place":"dungeon"},
          {"name":"Life Stone","type":"Lifestone","ns":42.0,"ew":34.9}
        ]}
        """;

    [Fact]
    public void Places_on_the_surface_are_read_once_each()
    {
        var places = MapPlaces.Parse(File);
        Assert.Single(places, p => p.Name == "Holtburg"); // known already
        Assert.False(places.Single(p => p.Name == "Hidden Camp").Major);
        var cave = places.Single(p => p.Kind == PlaceKind.Dungeon);
        Assert.Equal((0x01F6u, 15), (cave.Landblock, cave.MinLevel));
        Assert.DoesNotContain(places, p => p.Name is "Test Cave Portal" or "Deep Vendor"); // its dungeon says it; and one below ground
        Assert.Equal("33.6N, 56.8E", places.Single(p => p.Kind == PlaceKind.Portal).Destination);
    }

    [Fact]
    public void A_portal_knows_where_it_sends_you()
    {
        const string json = """
            {"locations":[
              {"name":"To Arwic","type":"Portal","ns":42.0,"ew":33.0,"dest":{"cell":"C6A90001","ns":33.6,"ew":56.8}},
              {"name":"To a cell","type":"Portal","ns":1,"ew":1,"dest":{"cell":"A9B4000A"}},
              {"name":"Down","type":"Portal","ns":2,"ew":2,"dest":{"cell":"545A013C"}},
              {"name":"Nobody knows","type":"Portal","ns":3,"ew":3},
              {"name":"Way Out","type":"Portal","cell":"545A0101","dest":{"cell":"7D640001","ns":-21.5,"ew":-1.7}}]}
            """;
        var places = MapPlaces.Parse(json);
        PortalExit? Exit(string name) => places.Single(p => p.Name == name).Exit;
        Assert.Equal(new PortalExit(new MapCoordinates(33.6f, 56.8f)), Exit("To Arwic"));
        var cell = Exit("To a cell")!.Surface!.Value.Global; // cell 10: the second column east, the second row north
        Assert.Equal(0xA9 * 192 + 36, cell.X, 0.1f);
        Assert.Equal(0xB4 * 192 + 36, cell.Y, 0.1f);
        Assert.Equal(new PortalExit(null, 0x545A), Exit("Down"));
        Assert.Null(Exit("Nobody knows"));
        Assert.Equal(new MapCoordinates(-21.5f, -1.7f), MapPlaces.Rooms(json, 0x545A).Single(m => m.Name == "Way Out").Exit!.Surface);
    }

    [Fact]
    public void A_dungeon_is_travelled_to_by_the_entrance_picked_or_the_one_with_a_portal()
    {
        var walk = new MapPlace(PlaceKind.Dungeon, "Old Stairs", new MapCoordinates(10, 10), Landblock: 0x545A);
        var portal = new MapPlace(PlaceKind.Dungeon, "Deep Hole", new MapCoordinates(-21.54f, -1.7f), Landblock: 0x545A) { HasPortal = true };
        var other = new MapPlace(PlaceKind.Dungeon, "Elsewhere", new MapCoordinates(1, 1), Landblock: 0x0123);
        MapPlace[] places = [walk, portal, other];
        Assert.Same(portal, MapPlaces.EntranceOf(places, 0x545A));
        Assert.Same(walk, MapPlaces.EntranceOf(places, 0x545A, walk));
        Assert.Same(portal, MapPlaces.EntranceOf(places, 0x545A, other)); // what is picked on the map leads elsewhere
        Assert.Null(MapPlaces.EntranceOf(places, 0x9999));
        Assert.Null(MapPlaces.EntranceOf([new MapPlace(PlaceKind.Dungeon, "Unknown rooms", default)], 0));
        Assert.Equal("21.54S, 1.70W Deep Hole", portal.TravelTarget);
    }

    [Fact]
    public void Search_puts_names_that_start_with_the_text_first()
    {
        var places = MapPlaces.Parse(File);
        Assert.Equal("Test Cave", MapPlaces.Search(places, "cave").First().Name);
        Assert.Equal("Arwic", MapPlaces.Search(places, "arwic").First().Name); // the town before "Portal to Arwic"
        Assert.Empty(MapPlaces.Search(places, "zzz"));
    }

    private static TerrainQuadtree Tree(out int cells)
    {
        cells = 2040;
        int v = cells + 1;
        var h = new float[v * v];
        for (int i = 0; i < h.Length; i++) h[i] = (i * 7919L % 300);
        return new TerrainQuadtree(h, v, 24f);
    }

    [Theory]
    [InlineData(24000, 24000, 500)]
    [InlineData(100, 48900, 90)]
    [InlineData(20000, 30000, 9000)]
    [InlineData(24480, 24480, 140000)]
    public void Patches_cover_the_world_once_and_neighbours_differ_by_one_level(float x, float y, float z)
    {
        var tree = Tree(out int cells);
        Assert.Equal(7, tree.Levels);
        var patches = new List<TerrainQuadtree.Patch>();
        tree.Select(new Vector3(x, y, z), 2600, (_, _) => true, patches);
        const int unit = TerrainQuadtree.PatchQuads;
        int n = (cells + unit - 1) / unit;
        var level = new int[n, n];
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) level[i, j] = -1;
        foreach (var p in patches)
        {
            int span = 1 << p.Level;
            for (int i = p.X / unit; i < Math.Min(p.X / unit + span, n); i++)
            for (int j = p.Y / unit; j < Math.Min(p.Y / unit + span, n); j++)
            {
                Assert.Equal(-1, level[i, j]);
                level[i, j] = p.Level;
            }
        }
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            Assert.NotEqual(-1, level[i, j]);
            if (i > 0) Assert.InRange(Math.Abs(level[i, j] - level[i - 1, j]), 0, 1);
            if (j > 0) Assert.InRange(Math.Abs(level[i, j] - level[i, j - 1]), 0, 1);
        }
    }

    [Fact]
    public void Ground_off_screen_is_left_out()
    {
        var tree = Tree(out _);
        var all = new List<TerrainQuadtree.Patch>();
        var some = new List<TerrainQuadtree.Patch>();
        var eye = new Vector3(20000, 20000, 1000);
        tree.Select(eye, 2600, (_, _) => true, all);
        tree.Select(eye, 2600, (min, max) => max.X > 20000 && min.X < 21000 && max.Y > 20000 && min.Y < 21000, some);
        Assert.InRange(some.Count, 1, all.Count / 4);
        Assert.Subset(all.ToHashSet(), some.ToHashSet());
    }
}
