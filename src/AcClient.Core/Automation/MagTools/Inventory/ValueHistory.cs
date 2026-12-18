namespace AcClient.Core.Automation.MagTools.Inventory;

/// <summary>
/// A number over time (a count carried, a value in pyreals), kept as the moments it changed, for
/// rates over the last few minutes or the last hour (after Mag-Tools by Mag-nus). Between two
/// changes the value is taken to have stayed put, so a rate is the change since the start of the
/// window, scaled to an hour.
/// </summary>
public sealed class ValueHistory
{
    /// <summary>Shorter than this is too little to judge a rate by.</summary>
    public static readonly TimeSpan MinimumWindow = TimeSpan.FromSeconds(30);

    private readonly List<(DateTime At, long Value)> _points = new();
    private readonly TimeSpan _keep;

    public ValueHistory(TimeSpan? keep = null) => _keep = keep ?? TimeSpan.FromMinutes(70);

    public long Current => _points.Count == 0 ? 0 : _points[^1].Value;
    public DateTime? Since => _points.Count == 0 ? null : _points[0].At;
    public int Count => _points.Count;

    /// <summary>Records the value at <paramref name="now"/> (only kept when it changed).</summary>
    public void Record(DateTime now, long value)
    {
        if (_points.Count > 0 && _points[^1].Value == value) return;
        _points.Add((now, value));
        // Keep one point older than the window, so the value at the window's start is known.
        while (_points.Count > 2 && now - _points[1].At > _keep) _points.RemoveAt(0);
    }

    /// <summary>The value at <paramref name="time"/>: the last recorded at or before it.</summary>
    public long ValueAt(DateTime time)
    {
        long value = _points.Count == 0 ? 0 : _points[0].Value;
        foreach (var (at, v) in _points)
        {
            if (at > time) break;
            value = v;
        }
        return value;
    }

    /// <summary>
    /// The change per hour over the last <paramref name="window"/> (or since the first record, when
    /// that is later); null when too little time has passed.
    /// </summary>
    public double? PerHour(DateTime now, TimeSpan window)
    {
        if (Since is not { } first) return null;
        var from = now - window < first ? first : now - window;
        var span = now - from;
        if (span < MinimumWindow) return null;
        return (Current - ValueAt(from)) / span.TotalHours;
    }

    /// <summary>
    /// How long until the value reaches 0 at the rate it fell over <paramref name="window"/>; null
    /// when it isn't falling (or too little time has passed), zero when it is already 0.
    /// </summary>
    public TimeSpan? TimeLeft(DateTime now, TimeSpan window)
    {
        if (Current <= 0) return Since is null ? null : TimeSpan.Zero;
        if (PerHour(now, window) is not { } rate || rate >= 0) return null;
        return TimeSpan.FromHours(Current / -rate);
    }
}
