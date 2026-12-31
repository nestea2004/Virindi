using System.Diagnostics;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;
using AcClient.Core.World.Map;
using Godot;

namespace Virindi.Ui.Map;

/// <summary>
/// The map images the minimap and world map draw from, made from the dats on a background thread:
/// the whole of Dereth (2×2 cells per pixel, cached as user://worldmap.png after the first run)
/// and a detailed patch of 5×5 landblocks around the player (3 m per pixel, made as you travel).
/// Call <see cref="Poll"/> from the main thread (any frame); textures are created there.
/// </summary>
public static class WorldMapService
{
    public const string CachePath = "user://worldmap.png";
    /// <summary>World map resolution: 0.5 = one pixel per 2×2 landcells.</summary>
    public const float WorldPixelsPerCell = 0.5f;
    /// <summary>Local patch: landblocks either side of the centre block, and pixels per landcell.</summary>
    public const int LocalRadiusBlocks = 2;
    public const float LocalPixelsPerCell = 8f;

    private static DatCollection? _dats;
    private static Task<MapImage>? _worldTask;
    private static Task<MapImage>? _localTask;
    private static (int X, int Y) _localPending = (-1, -1);
    private static TerrainColours? _colours;
    private static readonly object ColourLock = new();

    /// <summary>The world map, once ready.</summary>
    public static MapImage? World { get; private set; }
    public static Texture2D? WorldTexture { get; private set; }

    /// <summary>The detailed patch around the player, once ready, and its centre landblock.</summary>
    public static MapImage? Local { get; private set; }
    public static Texture2D? LocalTexture { get; private set; }
    public static (int X, int Y) LocalCentre { get; private set; } = (-1, -1);

    /// <summary>The floor plan of the indoor cells in the landblock last asked for, once ready.</summary>
    public static FloorPlan? Plan { get; private set; }
    private static Task<FloorPlan>? _planTask;
    private static (int X, int Y) _planWanted = (-1, -1);
    private static AcClient.Core.Dat.Cells.CellLibrary? _cells;

    /// <summary>Makes sure <see cref="Plan"/> is landblock (x, y)'s, working it out if not. Main thread.</summary>
    public static void RequestPlan(DatCollection dats, int blockX, int blockY)
    {
        if (_planWanted == (blockX, blockY) || _planTask is not null) return; // one at a time; asked again as you move
        _planWanted = (blockX, blockY);
        Plan = null;
        var cells = _cells ??= new AcClient.Core.Dat.Cells.CellLibrary(dats);
        _planTask = Task.Run(() => FloorPlan.Load(cells, blockX, blockY));
    }

    /// <summary>Raised on the main thread when either image or the floor plan changes.</summary>
    public static event Action? Changed;

    /// <summary>The dats of the running client, found from any node under <see cref="Main"/>.</summary>
    public static DatCollection? FindDats(Node node)
    {
        for (Node? n = node; n is not null; n = n.GetParent())
            if (n is Main main) return main.Dats;
        return null;
    }

    /// <summary>Starts loading (from the cache) or generating the world map, once. Main thread.</summary>
    public static void RequestWorld(DatCollection dats)
    {
        _dats ??= dats;
        if (World is not null || _worldTask is not null) return;

        int wide = Math.Clamp(dats.Region.BlocksX, 1, 256), high = Math.Clamp(dats.Region.BlocksY, 1, 256);
        int expectedW = (int)(wide * TerrainGrid.CellsPerBlock * WorldPixelsPerCell);
        int expectedH = (int)(high * TerrainGrid.CellsPerBlock * WorldPixelsPerCell);
        if (Godot.FileAccess.FileExists(CachePath))
        {
            var clock = Stopwatch.StartNew();
            var cached = Image.LoadFromFile(CachePath);
            if (cached is not null && cached.GetWidth() == expectedW && cached.GetHeight() == expectedH)
            {
                cached.Convert(Image.Format.Rgba8);
                var rgba = new RgbaImage(expectedW, expectedH, cached.GetData(), false);
                SetWorld(new MapImage(rgba, 0, 0, wide, high), cached);
                GD.Print($"World map loaded from {CachePath} in {clock.ElapsedMilliseconds} ms.");
                return;
            }
            GD.Print("World map cache is the wrong size; regenerating.");
        }

        string cacheFile = ProjectSettings.GlobalizePath(CachePath);
        _worldTask = Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            var map = MapRenderer.RenderWorld(dats, WorldPixelsPerCell);
            long made = clock.ElapsedMilliseconds;
            lock (Saving)
            {
                if (_closing) return map; // the engine is going away: its images and files with it
                try
                {
                    var image = Image.CreateFromData(map.Image.Width, map.Image.Height, false, Image.Format.Rgba8, map.Image.Pixels);
                    image.SavePng(cacheFile);
                }
                catch (Exception e) { GD.PushWarning($"Could not cache the world map: {e.Message}"); }
                GD.Print($"World map generated from the dats in {made} ms ({map.Image.Width}x{map.Image.Height}), cached in {clock.ElapsedMilliseconds - made} ms.");
            }
            return map;
        });
    }

    private static readonly object Saving = new();
    private static volatile bool _closing;

    /// <summary>The game is quitting: a map still being drawn is no longer saved, and one being saved is waited for.</summary>
    public static void Close()
    {
        _closing = true;
        lock (Saving) { }
    }

    /// <summary>Makes sure the detailed patch is centred on landblock (x, y), starting a new one if not. Main thread.</summary>
    public static void RequestLocal(DatCollection dats, int blockX, int blockY)
    {
        _dats ??= dats;
        if (LocalCentre == (blockX, blockY) || _localPending == (blockX, blockY)) return;
        if (_localTask is not null) return; // one at a time; the next Poll asks again
        _localPending = (blockX, blockY);
        _localTask = Task.Run(() =>
        {
            var colours = Colours(dats);
            int r = LocalRadiusBlocks;
            var grid = TerrainGrid.Load(dats.GetLandblock, dats.Region.LandHeights, blockX - r, blockY - r, 2 * r + 1, 2 * r + 1);
            return MapRenderer.Render(grid, colours, LocalPixelsPerCell, MapStyle.Local);
        });
    }

    /// <summary>Picks up finished images. Call from the main thread each frame.</summary>
    public static void Poll()
    {
        if (_planTask is { IsCompleted: true } plan)
        {
            _planTask = null;
            if (plan.IsCompletedSuccessfully) { Plan = plan.Result; Changed?.Invoke(); }
            else GD.PushWarning($"Floor plan failed: {plan.Exception?.GetBaseException().Message}");
        }
        if (_worldTask is { IsCompleted: true } world)
        {
            _worldTask = null;
            if (world.IsCompletedSuccessfully)
                SetWorld(world.Result, Image.CreateFromData(world.Result.Image.Width, world.Result.Image.Height, false,
                    Image.Format.Rgba8, world.Result.Image.Pixels));
            else GD.PushWarning($"World map generation failed: {world.Exception?.GetBaseException().Message}");
        }
        if (_localTask is { IsCompleted: true } local)
        {
            _localTask = null;
            var centre = _localPending;
            _localPending = (-1, -1);
            if (local.IsCompletedSuccessfully)
            {
                var m = local.Result;
                var image = Image.CreateFromData(m.Image.Width, m.Image.Height, false, Image.Format.Rgba8, m.Image.Pixels);
                image.GenerateMipmaps();
                Local = m;
                LocalTexture = ImageTexture.CreateFromImage(image);
                LocalCentre = centre;
                Changed?.Invoke();
            }
            else GD.PushWarning($"Local map failed: {local.Exception?.GetBaseException().Message}");
        }
    }

    /// <summary>For previews and tests: blocks until pending images are done, then polls.</summary>
    public static void WaitForPending()
    {
        try { _worldTask?.Wait(); } catch (AggregateException) { }
        try { _planTask?.Wait(); } catch (AggregateException) { }
        try { _localTask?.Wait(); } catch (AggregateException) { }
        Poll();
    }

    private static void SetWorld(MapImage map, Image image)
    {
        image.GenerateMipmaps();
        World = map;
        WorldTexture = ImageTexture.CreateFromImage(image);
        Changed?.Invoke();
    }

    /// <summary>Terrain colours from the dat textures, worked out once (they take a few hundred ms).</summary>
    private static TerrainColours Colours(DatCollection dats)
    {
        lock (ColourLock)
        {
            if (_colours is not null) return _colours;
            var library = new TextureLibrary(dats.Portal, dats.HighRes, preferHighRes: false);
            var textures = TerrainTextures.Load(dats.Portal, library, out _);
            return _colours = textures is null ? TerrainColours.Fallback : TerrainColours.FromTextures(textures);
        }
    }
}
