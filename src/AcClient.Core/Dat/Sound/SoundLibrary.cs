namespace AcClient.Core.Dat.Sound;

/// <summary>
/// Loads and caches Waves (0x0A), SoundTables (0x20), animation sound hooks (0x03) and the
/// region's ambience. Never throws on bad files: failed loads return null (or no hooks) and
/// record a reason in <see cref="Failures"/>. Thread-safe.
/// </summary>
public sealed class SoundLibrary
{
    private readonly Func<uint, byte[]?> _read;
    private readonly Dictionary<uint, Wave?> _waves = new();
    private readonly Dictionary<uint, SoundTable?> _tables = new();
    private readonly Dictionary<uint, SoundHook[]> _hooks = new();
    private readonly Dictionary<uint, string> _failures = new();
    private readonly object _lock = new();
    private RegionAmbience? _ambience;
    private bool _ambienceLoaded;

    public SoundLibrary(DatDatabase portal) : this(portal.Read) { }

    /// <summary>Uses any file source that returns bytes by id, or null.</summary>
    public SoundLibrary(Func<uint, byte[]?> read) => _read = read;

    public IReadOnlyDictionary<uint, string> Failures { get { lock (_lock) return new Dictionary<uint, string>(_failures); } }

    public Wave? GetWave(uint id)
    {
        if (id >> 24 != 0x0A) return null;
        lock (_lock)
        {
            if (!_waves.TryGetValue(id, out var wave)) _waves[id] = wave = Load(id, Wave.Parse);
            return wave;
        }
    }

    public SoundTable? GetSoundTable(uint id)
    {
        if (id >> 24 != 0x20) return null;
        lock (_lock)
        {
            if (!_tables.TryGetValue(id, out var table)) _tables[id] = table = Load(id, SoundTable.Parse);
            return table;
        }
    }

    /// <summary>The sound hooks of an Animation (0x03), by frame; empty when it has none or fails to load.</summary>
    public IReadOnlyList<SoundHook> GetHooks(uint animationId)
    {
        if (animationId >> 24 != 0x03) return [];
        lock (_lock)
        {
            if (!_hooks.TryGetValue(animationId, out var hooks))
                _hooks[animationId] = hooks = Load(animationId, SoundHooks.Read) ?? [];
            return hooks;
        }
    }

    /// <summary>The region's landscape ambience, or null if it could not be read.</summary>
    public RegionAmbience? Ambience
    {
        get
        {
            lock (_lock)
            {
                if (!_ambienceLoaded)
                {
                    _ambienceLoaded = true;
                    _ambience = Load(Region.FileId, RegionAmbience.Parse);
                }
                return _ambience;
            }
        }
    }

    /// <summary>
    /// Resolves a sound type against a sound table to the wave to play and its volume, rolling the
    /// table's probabilities with <paramref name="random"/>. Null when nothing should play.
    /// </summary>
    public (Wave Wave, float Volume, float Priority)? Resolve(uint soundTableId, SoundType type, Random random)
    {
        if (GetSoundTable(soundTableId)?.Pick(type, random.NextDouble()) is not { } entry) return null;
        return GetWave(entry.WaveId) is { } wave ? (wave, entry.Volume, entry.Priority) : null;
    }

    private T? Load<T>(uint id, Func<byte[], T> parse) where T : class
    {
        try
        {
            var data = _read(id);
            if (data is null) { _failures[id] = "not in dat"; return null; }
            return parse(data);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            _failures[id] = $"{e.GetType().Name}: {e.Message}";
            return null;
        }
    }
}
