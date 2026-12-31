using System.Buffers.Binary;
using AcClient.Core.Dat;
using AcClient.Core.Dat.Sound;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Sound;

/// <summary>Opens the retail portal dat (read-only) once for the sound tests, if it exists.</summary>
public sealed class SoundDatFixture : IDisposable
{
    public static readonly string Folder = TestDats.Folder;
    public static readonly string OutFolder = Path.Combine(Path.GetTempPath(), "virindi-tests", "sound");

    public SoundDatFixture()
    {
        string portal = Path.Combine(Folder, "client_portal.dat");
        if (!File.Exists(portal)) return;
        Portal = new DatDatabase(portal);
        Library = new SoundLibrary(Portal);
        Entries = Portal.Entries().ToArray();
    }

    public DatDatabase? Portal { get; }
    public SoundLibrary? Library { get; }
    public DatEntry[] Entries { get; } = [];

    public IEnumerable<uint> Ids(uint type) => Entries.Where(e => e.Id >> 24 == type).Select(e => e.Id).Order();

    public void Dispose() => Portal?.Dispose();
}

/// <summary>Parses waves, sound tables, sound hooks and the region ambience from the real dats.</summary>
public class SoundDatTests : IClassFixture<SoundDatFixture>
{
    private readonly SoundDatFixture _dats;
    private readonly ITestOutputHelper _out;

    public SoundDatTests(SoundDatFixture dats, ITestOutputHelper output)
    {
        _dats = dats;
        _out = output;
    }

    [Fact]
    public void Waves_parse_with_format_histogram()
    {
        if (_dats.Library is not { } lib) return;
        var ids = _dats.Ids(0x0A).ToArray();
        int ok = 0;
        var formats = new Dictionary<string, int>();
        double seconds = 0;
        foreach (uint id in ids)
        {
            if (lib.GetWave(id) is not { } w) continue;
            ok++;
            seconds += w.Duration;
            string key = w.IsMp3 ? $"MP3 {w.Channels}ch {w.SampleRate}Hz" : $"{w.Format} {w.BitsPerSample}-bit {w.Channels}ch {w.SampleRate}Hz";
            formats[key] = formats.GetValueOrDefault(key) + 1;
            if (w.IsPcm) Assert.Equal(0, w.Data.Length % w.BlockAlign);
        }
        _out.WriteLine($"Waves: {ok}/{ids.Length} parsed, {seconds / 60:F1} minutes in all");
        foreach (var (k, n) in formats.OrderByDescending(p => p.Value)) _out.WriteLine($"  {n,5}  {k}");
        foreach (var (id, why) in lib.Failures.Where(f => f.Key >> 24 == 0x0A).Take(10)) _out.WriteLine($"  fail 0x{id:X8}: {why}");
        Assert.NotEmpty(ids);
        Assert.Equal(ids.Length, ok);
    }

    [Fact]
    public void Sound_tables_all_parse_and_reference_real_waves()
    {
        if (_dats.Library is not { } lib || _dats.Portal is not { } portal) return;
        var ids = _dats.Ids(0x20).ToArray();
        int ok = 0, entries = 0, missing = 0;
        var types = new Dictionary<SoundType, int>();
        var sums = new Dictionary<string, int>();
        foreach (uint id in ids)
        {
            if (lib.GetSoundTable(id) is not { } t) continue;
            ok++;
            foreach (var (type, list) in t.Sounds)
            {
                types[type] = types.GetValueOrDefault(type) + 1;
                string sum = $"{Math.Round(list.Sum(e => e.Probability), 1):F1}";
                sums[sum] = sums.GetValueOrDefault(sum) + 1;
                foreach (var e in list)
                {
                    entries++;
                    if (!portal.Contains(e.WaveId)) missing++;
                }
            }
        }
        _out.WriteLine($"Sound tables: {ok}/{ids.Length} parsed, {entries} entries, {missing} point at missing waves");
        _out.WriteLine("Most common: " + string.Join(", ", types.OrderByDescending(p => p.Value).Take(15).Select(p => $"{p.Key} {p.Value}")));
        _out.WriteLine("Probability sums: " + string.Join(", ", sums.OrderByDescending(p => p.Value).Select(p => $"{p.Key}: {p.Value}")));
        foreach (var (id, why) in lib.Failures.Where(f => f.Key >> 24 == 0x20).Take(10)) _out.WriteLine($"  fail 0x{id:X8}: {why}");
        Assert.NotEmpty(ids);
        Assert.Equal(ids.Length, ok);
        Assert.True(missing <= entries / 100, $"{missing} of {entries} entries point at missing waves");
    }

    [Fact]
    public void Region_ambience_parses()
    {
        if (_dats.Library is not { } lib) return;
        var amb = lib.Ambience;
        Assert.NotNull(amb);
        int sounds = amb!.Sets.Sum(s => s.Sounds.Count);
        _out.WriteLine($"Ambient sets: {amb.Sets.Count} ({sounds} sounds), scene types: {amb.SceneTypeSets.Count}, terrain types: {amb.TerrainSceneTypes.Count}");
        _out.WriteLine("Scene type -> set: " + string.Join(" ", amb.SceneTypeSets.Select(s => s.ToString())));
        foreach (var set in amb.Sets.Take(12))
            _out.WriteLine($"  set {set.Index}: table 0x{set.SoundTableId:X8} " +
                string.Join(", ", set.Sounds.Select(s => $"{s.Type} v{s.Volume:F2} {(s.IsContinuous ? "loop" : $"p{s.BaseChance:F2} {s.MinRate:F0}-{s.MaxRate:F0}s")}")));
        for (int t = 0; t < amb.TerrainSceneTypes.Count; t++)
            _out.WriteLine($"  terrain {t,2} {amb.TerrainNames[t],-20} -> set {amb.ForTerrain(t)?.Index.ToString() ?? "-"}");
        Assert.NotEmpty(amb.Sets);
        foreach (var set in amb.Sets)
            if (set.Sounds.Count > 0) Assert.NotNull(lib.GetSoundTable(set.SoundTableId));
    }

    [Fact]
    public void Animation_sound_hooks_read()
    {
        if (_dats.Library is not { } lib) return;
        var ids = _dats.Ids(0x03).ToArray();
        int withSound = 0;
        var kinds = new Dictionary<string, int>();
        foreach (uint id in ids)
        {
            var hooks = lib.GetHooks(id);
            if (hooks.Count > 0) withSound++;
            foreach (var h in hooks)
            {
                string key = h.Kind == SoundHookKind.Table ? $"Table {h.SoundType}" : h.Kind.ToString();
                kinds[key] = kinds.GetValueOrDefault(key) + 1;
            }
        }
        int failed = lib.Failures.Count(f => f.Key >> 24 == 0x03);
        _out.WriteLine($"Animations: {ids.Length}, {withSound} with sound hooks, {failed} failed");
        foreach (var (k, n) in kinds.OrderByDescending(p => p.Value).Take(20)) _out.WriteLine($"  {n,5}  {k}");
        foreach (var (id, why) in lib.Failures.Where(f => f.Key >> 24 == 0x03).Take(5)) _out.WriteLine($"  fail 0x{id:X8}: {why}");
        Assert.Equal(0, failed);
        Assert.True(withSound > 0);
    }

    [Fact]
    public void Sample_waves_export_with_valid_headers()
    {
        if (_dats.Library is not { } lib) return;
        bool write = Directory.Exists(Path.GetDirectoryName(SoundDatFixture.OutFolder));
        if (write) Directory.CreateDirectory(SoundDatFixture.OutFolder);

        var waves = _dats.Ids(0x0A).Select(lib.GetWave).OfType<Wave>().ToArray();
        var pcm = waves.Where(w => w.IsPcm).GroupBy(w => (w.BitsPerSample, w.Channels)).Select(g => g.First());
        var mp3 = waves.Where(w => w.IsMp3).Take(2);
        foreach (var w in pcm.Concat(mp3))
        {
            if (w.IsPcm)
            {
                var file = w.ToWavFile();
                Assert.Equal("RIFF"u8.ToArray(), file[..4]);
                Assert.Equal(file.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)));
                Assert.Equal("WAVE"u8.ToArray(), file[8..12]);
                Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(20)));
                Assert.Equal(w.SampleRate, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(24)));
                Assert.Equal(w.SampleRate * w.BlockAlign, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(28)));
                Assert.Equal("data"u8.ToArray(), file[36..40]);
                Assert.Equal(w.Data.Length, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(40)));
                Assert.Equal(44 + w.Data.Length, file.Length);
                if (write) File.WriteAllBytes(Path.Combine(SoundDatFixture.OutFolder, $"{w.Id:X8}.wav"), file);
            }
            else
            {
                // An MP3 stream starts with an ID3 tag or a frame sync (11 set bits).
                bool sync = w.Data.Length > 2 && (w.Data[0] == 0xFF && (w.Data[1] & 0xE0) == 0xE0 || "ID3"u8.SequenceEqual(w.Data.AsSpan(0, 3)));
                Assert.True(sync, $"MP3 wave 0x{w.Id:X8} has no frame sync");
                if (write) File.WriteAllBytes(Path.Combine(SoundDatFixture.OutFolder, $"{w.Id:X8}.mp3"), w.Data);
            }
            _out.WriteLine($"0x{w.Id:X8} {w.Format} {w.BitsPerSample}-bit {w.Channels}ch {w.SampleRate}Hz {w.Data.Length} bytes {w.Duration:F2}s");
        }
    }

    [Fact]
    public void The_interface_sounds_are_in_the_dat()
    {
        if (_dats.Library is not { } library) return;
        foreach (uint id in _dats.Ids(0x20))
        {
            var sounds = library.GetSoundTable(id)!.Sounds.Where(s => s.Key is >= SoundType.UiEnterPortal and <= SoundType.UiNewTargetSelected or >= SoundType.RaiseTrait and <= SoundType.DropItem);
            string line = string.Join(" ", sounds.Select(s => $"{s.Key}={string.Join("/", s.Value.Select(e => $"{e.WaveId:X8}@{e.Volume:0.##}p{e.Probability:0.##}"))}"));
            if (line != "") _out.WriteLine($"{id:X8}: {line}");
        }
    }
}
