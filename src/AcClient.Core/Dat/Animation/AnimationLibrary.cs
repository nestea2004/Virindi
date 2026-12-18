namespace AcClient.Core.Dat.Animation;

/// <summary>
/// Loads and caches Animations (0x03…) and MotionTables (0x09…). Never throws on bad files:
/// failed loads return null and record a reason in <see cref="Failures"/>. Thread-safe.
/// </summary>
public sealed class AnimationLibrary
{
    private readonly Func<uint, byte[]?> _read;
    private readonly Dictionary<uint, PartAnimation?> _animations = new();
    private readonly Dictionary<uint, MotionTable?> _tables = new();
    private readonly Dictionary<uint, string> _failures = new();
    private readonly object _lock = new();

    public AnimationLibrary(DatDatabase portal) : this(portal.Read) { }

    /// <summary>Uses any file source that returns bytes by id, or null.</summary>
    public AnimationLibrary(Func<uint, byte[]?> read) => _read = read;

    public IReadOnlyDictionary<uint, string> Failures { get { lock (_lock) return new Dictionary<uint, string>(_failures); } }

    public PartAnimation? GetAnimation(uint id)
    {
        if (id >> 24 != 0x03) return null;
        lock (_lock)
        {
            if (!_animations.TryGetValue(id, out var anim)) _animations[id] = anim = Load(id, PartAnimation.Parse);
            return anim;
        }
    }

    public MotionTable? GetMotionTable(uint id)
    {
        if (id >> 24 != 0x09) return null;
        lock (_lock)
        {
            if (!_tables.TryGetValue(id, out var table)) _tables[id] = table = Load(id, MotionTable.Parse);
            return table;
        }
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
