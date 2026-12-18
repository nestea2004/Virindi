namespace AcClient.Core.Dat.Effects;

/// <summary>
/// Parsed emitters (0x32), physics scripts (0x33) and script tables (0x34) from the portal dat,
/// read once per id. Unreadable files are remembered as null. Thread-safe.
/// </summary>
public sealed class EffectLibrary
{
    private readonly Func<uint, byte[]?> _read;
    private readonly object _lock = new();
    private readonly Dictionary<uint, object?> _cache = new();

    public EffectLibrary(DatDatabase portal) : this(portal.Read) { }

    /// <summary>Reads files through <paramref name="read"/> (tests can feed bytes directly).</summary>
    public EffectLibrary(Func<uint, byte[]?> read) => _read = read;

    public ParticleEmitterInfo? GetEmitter(uint id) => Get(id, 0x32, ParticleEmitterInfo.Parse);
    public PhysicsScript? GetScript(uint id) => Get(id, 0x33, PhysicsScript.Parse);
    public PhysicsScriptTable? GetScriptTable(uint id) => Get(id, 0x34, PhysicsScriptTable.Parse);

    /// <summary>The particle hooks on an Animation's (0x03…) frames; empty when it has none or can't be read.</summary>
    public IReadOnlyList<FrameEffectHook> GetAnimationHooks(uint animationId) =>
        Get(animationId, 0x03, d => AnimationEffectHooks.Read(d)) ?? [];

    /// <summary>The script a table plays for a script type at an intensity, or 0.</summary>
    public uint ResolveScript(uint tableId, uint scriptType, float intensity) =>
        GetScriptTable(tableId)?.GetScript(scriptType, intensity) ?? 0;

    private T? Get<T>(uint id, uint fileType, Func<byte[], T> parse) where T : class
    {
        if (id >> 24 != fileType) return null;
        lock (_lock)
        {
            if (_cache.TryGetValue(id, out var cached)) return cached as T;
            T? value = null;
            try
            {
                if (_read(id) is { } data) value = parse(data);
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentOutOfRangeException) { }
            _cache[id] = value;
            return value;
        }
    }
}
