using System.Buffers.Binary;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Textures;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Textures;

/// <summary>Opens the retail dats (read-only) once for the texture tests, if they exist.</summary>
public sealed class RetailDatFixture : IDisposable
{
    public static readonly string Folder = TestDats.Folder;
    public static readonly string PngFolder = Path.Combine(Path.GetTempPath(), "virindi-tests", "textures");

    public RetailDatFixture()
    {
        string portal = Path.Combine(Folder, "client_portal.dat");
        if (!File.Exists(portal)) return;
        Portal = new DatDatabase(portal);
        string high = Path.Combine(Folder, "client_highres.dat");
        if (File.Exists(high)) HighRes = new DatDatabase(high);
        Library = new TextureLibrary(Portal, HighRes);
    }

    public DatDatabase? Portal { get; }
    public DatDatabase? HighRes { get; }
    public TextureLibrary? Library { get; }

    /// <summary>Writes a PNG to the scratch folder (only if that folder's parent exists).</summary>
    public static string? SavePng(string name, RgbaImage image)
    {
        if (!Directory.Exists(Path.GetDirectoryName(PngFolder))) return null;
        Directory.CreateDirectory(PngFolder);
        string path = Path.Combine(PngFolder, name + ".png");
        PngWriter.Write(path, image);
        return path;
    }

    public void Dispose()
    {
        Portal?.Dispose();
        HighRes?.Dispose();
    }
}

/// <summary>Decodes textures, surfaces and terrain textures from the real retail dats.</summary>
public class RealDatTextureTests : IClassFixture<RetailDatFixture>
{
    private readonly RetailDatFixture _dats;
    private readonly ITestOutputHelper _out;

    public RealDatTextureTests(RetailDatFixture dats, ITestOutputHelper output)
    {
        _dats = dats;
        _out = output;
    }

    private bool Skip()
    {
        if (_dats.Library is not null) return false;
        _out.WriteLine($"Skipped: no client_portal.dat in {RetailDatFixture.Folder}.");
        return true;
    }

    [Fact]
    public void DecodesRenderSurfacesAcrossFormats()
    {
        if (Skip()) return;
        var lib = _dats.Library!;

        // Histogram of every 0x06 in each dat (format is at offset 16 of the file).
        var byFormat = new Dictionary<SurfacePixelFormat, List<uint>>();
        foreach (var (name, dat) in new[] { ("portal", _dats.Portal), ("highres", _dats.HighRes) })
        {
            if (dat is null) continue;
            var hist = new Dictionary<SurfacePixelFormat, int>();
            foreach (var e in dat.Entries())
            {
                if (e.Id >> 24 != 0x06) continue;
                var data = dat.Read(e.Id);
                if (data is null || data.Length < 20) continue;
                var f = (SurfacePixelFormat)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
                hist[f] = hist.GetValueOrDefault(f) + 1;
                if (!byFormat.TryGetValue(f, out var list)) byFormat[f] = list = new();
                list.Add(e.Id);
            }
            _out.WriteLine($"{name}: {hist.Values.Sum()} RenderSurfaces: " +
                string.Join(", ", hist.OrderByDescending(h => h.Value).Select(h => $"{h.Key}={h.Value}")));
        }

        // Decode an evenly spread sample of each format.
        int total = 0, ok = 0;
        foreach (var (format, ids) in byFormat.OrderByDescending(kv => kv.Value.Count))
        {
            var sample = Spread(ids, 60);
            int good = 0;
            var reasons = new Dictionary<string, int>();
            foreach (uint id in sample)
            {
                var img = lib.GetTexture(id);
                if (img is not null)
                {
                    good++;
                    Assert.Equal(img.Width * img.Height * 4, img.Pixels.Length);
                    if (good <= 2) RetailDatFixture.SavePng($"format_{format}_{id:X8}", img);
                }
                else
                {
                    string why = lib.GetFailureReason(id) ?? "?";
                    why = why.Length > 70 ? why[..70] : why;
                    reasons[why] = reasons.GetValueOrDefault(why) + 1;
                }
            }
            total += sample.Count;
            ok += good;
            _out.WriteLine($"  {format,-20} {good}/{sample.Count} decoded" +
                (reasons.Count > 0 ? "  failures: " + string.Join("; ", reasons.Select(r => $"{r.Value}x {r.Key}")) : ""));
            if (PixelDecoder.IsSupported(format))
                Assert.True(good >= sample.Count * 0.95, $"{format}: only {good}/{sample.Count} decoded");
        }
        _out.WriteLine($"Total: {ok}/{total} sampled RenderSurfaces decoded.");
        Assert.True(total >= 300);
    }

    [Fact]
    public void ResolvesSurfaces()
    {
        if (Skip()) return;
        var lib = _dats.Library!;
        var ids = _dats.Portal!.Entries().Where(e => e.Id >> 24 == 0x08).Select(e => e.Id).ToList();
        var sample = Spread(ids, 500);

        int ok = 0, solid = 0, clip = 0, translucent = 0, alphaImages = 0;
        var flagHist = new Dictionary<SurfaceFlags, int>();
        var failures = new List<string>();
        foreach (uint id in sample)
        {
            var info = lib.GetSurfaceInfo(id);
            Assert.NotNull(info);
            flagHist[info.Flags] = flagHist.GetValueOrDefault(info.Flags) + 1;
            if (info.IsSolid) solid++;
            if (info.IsClipMap) clip++;
            if (info.IsTranslucent) translucent++;

            var img = lib.GetSurface(id);
            if (img is null) { failures.Add($"0x{id:X8}: {lib.GetFailureReason(id)}"); continue; }
            ok++;
            if (img.HasAlpha) alphaImages++;
            if (info.IsSolid && solid <= 5)
                _out.WriteLine($"  solid 0x{id:X8} colour 0x{info.ColorArgb:X8} translucency {info.Translucency} -> rgba {string.Join(",", img.Pixels)}");
            if (info.IsClipMap && clip <= 3) RetailDatFixture.SavePng($"surface_clip_{id:X8}", img);
        }
        _out.WriteLine($"{ids.Count} surfaces in portal; sampled {sample.Count}: {ok} resolved, {solid} solid, " +
            $"{clip} clipmap, {translucent} translucent, {alphaImages} images with alpha.");
        _out.WriteLine("Flag combinations: " + string.Join(", ", flagHist.OrderByDescending(f => f.Value).Select(f => $"[{f.Key}]={f.Value}")));
        foreach (var f in failures.Take(15)) _out.WriteLine("  failed " + f);
        Assert.True(ok >= sample.Count * 0.9, $"only {ok}/{sample.Count} surfaces resolved");
    }

    [Fact]
    public void TerrainTableYieldsGroundTextures()
    {
        if (Skip()) return;
        var lib = _dats.Library!;
        var terrain = TerrainTextures.Load(_dats.Portal!, lib, out string? error);
        Assert.True(terrain is not null, error);

        _out.WriteLine($"BaseTexSize {terrain.BaseTextureSize}; {terrain.CornerMaps.Count} corner, {terrain.SideMaps.Count} side, {terrain.RoadMaps.Count} road alpha maps.");
        foreach (var e in terrain.Entries.Values.OrderBy(e => e.Type))
        {
            var img = terrain.GetTerrainTexture(e.Type);
            uint? rs = lib.ResolveRenderSurfaceId(e.TextureId);
            var tex = rs is uint r ? lib.GetRenderSurface(r) : null;
            string name = (int)e.Type < terrain.TerrainNames.Count ? terrain.TerrainNames[(int)e.Type] : "";
            _out.WriteLine($"  {(int)e.Type,2} {e.Type,-22} '{name}' tex 0x{e.TextureId:X8} -> 0x{rs ?? 0:X8} " +
                $"{tex?.Format} {img?.Width}x{img?.Height} tiling {e.Tiling} detail 0x{e.DetailTextureId:X8}" +
                (img is null ? $"  FAILED: {lib.GetFailureReason(e.TextureId)}" : ""));
            if (img is not null) RetailDatFixture.SavePng($"terrain_{(int)e.Type:D2}_{e.Type}", img);
        }
        foreach (var m in terrain.CornerMaps.Concat(terrain.SideMaps).Concat(terrain.RoadMaps).Take(3))
        {
            var img = lib.GetTexture(m.TextureId);
            _out.WriteLine($"  alpha map code {m.Code} 0x{m.TextureId:X8}: {(img is null ? lib.GetFailureReason(m.TextureId) : $"{img.Width}x{img.Height}")}");
            if (img is not null) RetailDatFixture.SavePng($"alphamap_{m.TextureId:X8}", img);
        }

        foreach (var type in new[] { TerrainType.Grassland, TerrainType.LushGrass, TerrainType.PackedDirt, TerrainType.Snow, TerrainType.WaterDeepSea })
        {
            var img = terrain.GetTerrainTexture(type);
            Assert.True(img is not null, $"{type}: {lib.GetFailureReason(terrain.GetTextureId(type) ?? 0)}");
            Assert.True(img.Width >= 32 && img.Height >= 32);
        }
    }

    [Fact]
    public void MissingIdsReturnNullWithReason()
    {
        if (Skip()) return;
        var lib = _dats.Library!;
        Assert.Null(lib.GetTexture(0x06FFFFF0));
        Assert.NotNull(lib.GetFailureReason(0x06FFFFF0));
        Assert.Null(lib.GetSurface(0x08FFFFF0));
        Assert.Null(lib.GetTexture(0x01000001));
        Assert.NotNull(lib.GetFailureReason(0x01000001));
    }

    private static List<uint> Spread(List<uint> ids, int count)
    {
        if (ids.Count <= count) return ids;
        return Enumerable.Range(0, count).Select(i => ids[(int)((long)i * ids.Count / count)]).ToList();
    }
}
