namespace AcClient.Core.World.Inventory;

/// <summary>
/// The bag's Stack button: part stacks of the same thing are joined, whichever packs they are in.
/// One merge is asked for at a time, and the next only once the counts have changed, since each
/// merge decides what the next can be. A merge the server refuses is left alone.
/// </summary>
public sealed class StackJoin(Func<IEnumerable<WorldObject>> items, Action<uint, uint, int> merge)
{
    /// <summary>Seconds to wait for the server before giving a stack up.</summary>
    public const double Patience = 2;

    private readonly HashSet<uint> _refused = new();
    private (uint From, int FromCount, uint To, int ToCount)? _asked;
    private double _waited;

    /// <summary>A stack went wholly into another: (the one gone, the one it is in now).</summary>
    public event Action<uint, uint>? Joined;

    /// <summary>Whether stacks are being joined.</summary>
    public bool Running { get; private set; }

    /// <summary>The next merge: the smallest part stack onto the fullest one of its kind; null when all are joined.</summary>
    public static (uint From, uint To, int Amount)? Next(IEnumerable<WorldObject> items, IReadOnlySet<uint>? leave = null)
    {
        foreach (var kind in items.Where(o => o.Details.MaxStackSize is > 1 && Count(o) < o.Details.MaxStackSize && leave?.Contains(o.Guid) != true)
            .GroupBy(o => (o.WeenieClassId, o.Name)))
        {
            var parts = kind.OrderByDescending(Count).ThenBy(o => o.Guid).ToList();
            if (parts.Count < 2) continue;
            WorldObject to = parts[0], from = parts[^1];
            return (from.Guid, to.Guid, Math.Min(Count(from), to.Details.MaxStackSize!.Value - Count(to)));
        }
        return null;
    }

    public void Start()
    {
        _refused.Clear();
        _asked = null;
        Running = true;
    }

    public void Stop() => Running = false;

    /// <summary>Call every frame while <see cref="Running"/>.</summary>
    public void Step(double seconds)
    {
        if (!Running) return;
        var now = items().ToList();
        if (_asked is { } a)
        {
            // Both stacks must show the change, or the next merge would be worked out from an old count.
            int from = now.Find(o => o.Guid == a.From) is { } f ? Count(f) : 0, to = now.Find(o => o.Guid == a.To) is { } t ? Count(t) : 0;
            if (from == a.FromCount || to == a.ToCount)
            {
                _waited += seconds;
                if (_waited < Patience) return;
                _refused.Add(a.From);
            }
            else if (from == 0) Joined?.Invoke(a.From, a.To);
            _asked = null;
        }
        if (Next(now, _refused) is not { } next) { Running = false; return; }
        _asked = (next.From, Count(now.First(o => o.Guid == next.From)), next.To, Count(now.First(o => o.Guid == next.To)));
        _waited = 0;
        merge(next.From, next.To, next.Amount);
    }

    private static int Count(WorldObject o) => Math.Max(1, o.Details.StackSize ?? 1);
}
