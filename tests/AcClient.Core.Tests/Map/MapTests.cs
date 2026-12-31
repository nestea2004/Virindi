using System.Diagnostics;
using System.IO.Compression;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Map;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Map;

public class MapCoordinateTests
{
    [Theory]
    [InlineData("42.1N, 33.6E", 42.1f, 33.6f)]
    [InlineData("21.5S, 1.8W", -21.5f, -1.8f)]
    [InlineData("33.6e 33.6s", -33.6f, 33.6f)]
    public void Parses_loc_style_text(string text, float ns, float ew)
    {
        var c = MapCoordinates.Parse(text);
        Assert.Equal(ns, c.NorthSouth, 3);
        Assert.Equal(ew, c.EastWest, 3);
    }

    [Fact]
    public void Fellows_and_allegiance_have_their_own_marks()
    {
        var us = new AcClient.Core.World.Social.Fellowship("Us", 0x50000002, true, true, true, false,
            [.. new uint[] { 0x50000002, 0x50000003 }.Select(g => new AcClient.Core.World.Social.Fellow(g, "", 1, default, default, default, false))]);
        WorldObject P(uint guid, uint monarch = 0) { var o = new WorldObject(guid) { Type = ItemType.Creature }; o.Details.MonarchId = monarch; return o; }
        Assert.Equal(BlipBond.FellowshipLeader, RadarBlips.BondOf(P(0x50000002, 0x50000009), us, 0x50000009));
        Assert.Equal(BlipBond.Fellow, RadarBlips.BondOf(P(0x50000003), us, 0));
        Assert.Equal(BlipBond.Allegiance, RadarBlips.BondOf(P(0x50000004, 0x50000009), us, 0x50000009));
        Assert.Equal(BlipBond.Allegiance, RadarBlips.BondOf(P(0x50000009), null, 0x50000009));
        Assert.Equal(BlipBond.None, RadarBlips.BondOf(P(0x50000005, 0x50000008), us, 0x50000009));
        Assert.Equal(BlipBond.None, RadarBlips.BondOf(P(0x50000005), null, 0));
    }

    [Fact]
    public void Round_trips_through_global_metres()
    {
        var c = MapCoordinates.Parse("42.1N, 33.6E");
        var g = c.Global;
        Assert.Equal("42.1N, 33.6E", MapCoordinates.FromGlobal(g.X, g.Y).ToString());
        // Holtburg is in landblock 0xA9B4.
        Assert.Equal(0xA9, (int)(g.X / 192));
        Assert.Equal(0xB4, (int)(g.Y / 192));
    }

    [Theory]
    [InlineData("")]
    [InlineData("42.1N")]
    [InlineData("42.1N, 33.6N")]
    [InlineData("abcN, 1E")]
    public void Rejects_bad_text(string text) => Assert.False(MapCoordinates.TryParse(text, out _));

    [Fact]
    public void Finds_the_town_you_are_in()
    {
        var holtburg = MapCoordinates.Parse("42.0N, 33.5E").Global;
        Assert.Equal("Holtburg", Towns.Near(holtburg.X, holtburg.Y)?.Name);
        var sea = MapCoordinates.Parse("90S, 90W").Global;
        Assert.Null(Towns.Near(sea.X, sea.Y));
    }
}

public class RadarBlipTests
{
    [Fact]
    public void Classifies_by_flags_and_type()
    {
        Assert.Equal(BlipKind.Player, RadarBlips.Classify(new WorldObject(0x50000001) { Type = ItemType.Creature }));
        Assert.Equal(BlipKind.PlayerKiller, RadarBlips.Classify(new WorldObject(0x50000002)
            { Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Player | ObjectDescriptionFlags.PlayerKiller }));
        Assert.Equal(BlipKind.Creature, RadarBlips.Classify(new WorldObject(0x80000001)
            { Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable }));
        Assert.Equal(BlipKind.Npc, RadarBlips.Classify(new WorldObject(0x80000002)
            { Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Stuck }));
        Assert.Equal(BlipKind.Vendor, RadarBlips.Classify(new WorldObject(0x80000003)
            { Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Vendor }));
        Assert.Equal(BlipKind.Portal, RadarBlips.Classify(new WorldObject(0x70000001) { Type = ItemType.Portal }));
        Assert.Equal(BlipKind.LifeStone, RadarBlips.Classify(new WorldObject(0x70000002)
            { Type = ItemType.LifeStone, DescriptionFlags = ObjectDescriptionFlags.LifeStone }));
        Assert.Equal(BlipKind.Door, RadarBlips.Classify(new WorldObject(0x70000003)
            { Type = ItemType.Misc, DescriptionFlags = ObjectDescriptionFlags.Door }));
        Assert.Equal(BlipKind.Item, RadarBlips.Classify(new WorldObject(0x80000004) { Type = ItemType.MeleeWeapon }));
    }

    [Fact]
    public void Server_colours_override_only_when_set()
    {
        Assert.Null(RadarBlips.ColourOf(RadarColor.Default));
        Assert.Equal(RadarBlips.ColourOf(BlipKind.Player), RadarBlips.ColourOf(RadarColor.White));
    }
}

public class MapRendererTests
{
    /// <summary>A 2×1-block island: grass in the west block with a road, sea in the east block.</summary>
    private static TerrainGrid Island()
    {
        var heights = Enumerable.Range(0, 256).Select(i => i * 2f).ToArray();
        return TerrainGrid.Load((x, y) => Block(x, y), heights, 0, 0, 2, 1);

        static Landblock Block(int x, int y)
        {
            var data = new byte[8 + 162 + 81 + 3];
            BitConverter.GetBytes(Landblock.FileId(x, y)).CopyTo(data, 0);
            for (int vx = 0; vx < 9; vx++)
            for (int vy = 0; vy < 9; vy++)
            {
                int i = vx * 9 + vy;
                var type = x == 0 ? TerrainType.Grassland : TerrainType.WaterDeepSea;
                ushort word = (ushort)((int)type << 2 | (x == 0 && vy == 4 ? 1 : 0));
                BitConverter.GetBytes(word).CopyTo(data, 8 + i * 2);
                data[8 + 162 + i] = (byte)(x == 0 ? 20 + vx * 4 : 0);
            }
            return Landblock.Parse(data);
        }
    }

    [Fact]
    public void Lays_out_blocks_and_puts_north_at_the_top()
    {
        var map = MapRenderer.Render(Island(), TerrainColours.Fallback, 2f, MapStyle.Local);
        Assert.Equal(32, map.Image.Width);
        Assert.Equal(16, map.Image.Height);

        // West half is land (more green than blue); east half sea (blue).
        var land = Pixel(map, 4, 2); var sea = Pixel(map, 28, 8);
        Assert.True(land.G > land.B);
        Assert.True(sea.B > sea.R && sea.B > sea.G);

        // The road runs east-west along the block's middle row of vertices (row 4 of 8 = the image middle).
        var road = Pixel(map, 4, 8);
        Assert.True(road.R > land.R, $"road {road} vs land {land}");

        // Pixel <-> global agrees with the block layout.
        var g = map.ToGlobal(16, 0);
        Assert.Equal(192f, g.X, 3);
        Assert.Equal(192f, g.Y, 3);
    }

    [Fact]
    public void Averages_cells_for_small_maps()
    {
        var map = MapRenderer.Render(Island(), TerrainColours.Fallback, 0.5f);
        Assert.Equal(8, map.Image.Width);
        Assert.Equal(4, map.Image.Height);
    }

    private static (byte R, byte G, byte B) Pixel(MapImage map, int x, int y)
    {
        int o = (y * map.Image.Width + x) * 4;
        return (map.Image.Pixels[o], map.Image.Pixels[o + 1], map.Image.Pixels[o + 2]);
    }
}

/// <summary>Against the real dats (skipped when they are not installed).</summary>
public class WorldMapDatTests(ITestOutputHelper output)
{
    private static readonly string AcFolder = TestDats.Folder;

    [Fact]
    public void Generates_the_world_map_and_writes_a_preview()
    {
        if (!File.Exists(Path.Combine(AcFolder, "client_cell_1.dat"))) return;
        using var dats = new DatCollection(AcFolder);
        output.WriteLine($"Region {dats.Region.Name}: {dats.Region.BlocksX}x{dats.Region.BlocksY} blocks");

        var clock = Stopwatch.StartNew();
        var grid = TerrainGrid.LoadWorld(dats);
        double load = clock.Elapsed.TotalMilliseconds;
        var library = new TextureLibrary(dats.Portal, dats.HighRes, preferHighRes: false);
        var textures = TerrainTextures.Load(dats.Portal, library, out _);
        var colours = textures is null ? TerrainColours.Fallback : TerrainColours.FromTextures(textures);
        double tex = clock.Elapsed.TotalMilliseconds - load;
        var map = MapRenderer.Render(grid, colours, 0.5f);
        double total = clock.Elapsed.TotalMilliseconds;
        output.WriteLine($"Loaded {grid.BlocksLoaded} landblocks in {load:0} ms, colours {tex:0} ms, rendered {map.Image.Width}x{map.Image.Height} in {total - load - tex:0} ms; total {total:0} ms");
        for (int t = 0; t < 21; t++) output.WriteLine($"  {(TerrainType)t}: {colours[t]}");

        Assert.True(grid.BlocksLoaded > 30000);
        Assert.InRange(map.Image.Width, 1000, 1040);

        // Holtburg is land, the far south-west corner is sea.
        var holtburg = map.ToPixel(Towns.All[0].Global.X, Towns.All[0].Global.Y);
        Assert.False(TerrainGrid.IsWater(grid.Types[grid.Index((int)(Towns.All[0].Global.X / 24), (int)(Towns.All[0].Global.Y / 24))]));
        output.WriteLine($"Holtburg at pixel {holtburg}");

        string dir = Environment.GetEnvironmentVariable("ACMAP_PREVIEW_DIR") ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        WritePng(Path.Combine(dir, "worldmap-test.png"), map.Image);
        var local = MapRenderer.Render(TerrainGrid.Load(dats.GetLandblock, dats.Region.LandHeights, 0xA9 - 2, 0xB4 - 2, 5, 5),
            colours, 8f, MapStyle.Local);
        WritePng(Path.Combine(dir, "holtburg-local-test.png"), local.Image);
    }

    /// <summary>Each town in the table should be on or beside a landblock with buildings.</summary>
    [Fact]
    public void Towns_sit_on_built_up_landblocks()
    {
        if (!File.Exists(Path.Combine(AcFolder, "client_cell_1.dat"))) return;
        using var dats = new DatCollection(AcFolder);
        var misses = new List<string>();
        foreach (var town in Towns.All)
        {
            int bx = (int)(town.Global.X / 192), by = (int)(town.Global.Y / 192);
            int best = int.MaxValue; string where = "";
            for (int dx = -2; dx <= 2; dx++)
            for (int dy = -2; dy <= 2; dy++)
            {
                var info = dats.GetLandblockInfo(bx + dx, by + dy);
                int buildings = info?.Buildings.Count ?? 0;
                if (buildings >= 2 && Math.Abs(dx) + Math.Abs(dy) < best) { best = Math.Abs(dx) + Math.Abs(dy); where = $"{bx + dx:X2}{by + dy:X2} ({buildings} buildings)"; }
            }
            output.WriteLine($"{town.Name,-16} {town.Coordinates} block {bx:X2}{by:X2}: nearest built-up {(best == int.MaxValue ? "none" : $"{where} at {best}")}");
            if (best > 1) misses.Add(town.Name);
        }
        Assert.True(misses.Count == 0, "Not near buildings: " + string.Join(", ", misses));
    }

    internal static void WritePng(string path, RgbaImage image)
    {
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BigEndian(header, 0, image.Width); BigEndian(header, 4, image.Height);
        header[8] = 8; header[9] = 6;
        Chunk(file, "IHDR", header);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < image.Height; y++)
            {
                z.WriteByte(0);
                z.Write(image.Pixels, y * image.Width * 4, image.Width * 4);
            }
        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BigEndian(len, 0, data.Length); s.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes); s.Write(data);
        var c = new byte[4]; BigEndian(c, 0, (int)(Crc(data, Crc(typeBytes, 0xFFFFFFFF)) ^ 0xFFFFFFFF)); s.Write(c);
    }

    private static uint Crc(byte[] data, uint crc)
    {
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }

    private static void BigEndian(byte[] b, int o, int v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }
}
