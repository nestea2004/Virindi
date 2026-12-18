namespace AcClient.Core.World.Combat;

/// <summary>
/// The spells the player has learned and the eight spell bars (favourites), as the server
/// last described them. Written on the network thread, read anywhere: every accessor takes
/// a lock and returns a copy.
/// </summary>
public sealed class Spellbook
{
    public const int BarCount = 8;

    private readonly object _lock = new();
    private readonly HashSet<uint> _known = new();
    private readonly List<uint>[] _bars = Enumerable.Range(0, BarCount).Select(_ => new List<uint>()).ToArray();

    /// <summary>Every learned spell id, ascending.</summary>
    public IReadOnlyList<uint> Known
    {
        get { lock (_lock) return _known.Order().ToArray(); }
    }

    public int Count
    {
        get { lock (_lock) return _known.Count; }
    }

    public bool Knows(uint spellId)
    {
        lock (_lock) return _known.Contains(spellId);
    }

    /// <summary>The spells on bar <paramref name="bar"/> (0..7), in order.</summary>
    public IReadOnlyList<uint> Bar(int bar)
    {
        lock (_lock) return _bars[bar].ToArray();
    }

    /// <summary>Replaces everything (PlayerDescription).</summary>
    public void Reset(IEnumerable<uint> known, IReadOnlyList<IReadOnlyList<uint>> bars)
    {
        lock (_lock)
        {
            _known.Clear();
            _known.UnionWith(known);
            for (int i = 0; i < BarCount; i++)
            {
                _bars[i].Clear();
                if (i < bars.Count) _bars[i].AddRange(bars[i]);
            }
        }
    }

    /// <summary>Adds a spell (MagicUpdateSpell). False if it was already known.</summary>
    public bool Learn(uint spellId)
    {
        lock (_lock) return _known.Add(spellId);
    }

    /// <summary>Removes a spell (MagicRemoveSpell), also from the bars. False if it was not known.</summary>
    public bool Forget(uint spellId)
    {
        lock (_lock)
        {
            foreach (var bar in _bars) bar.Remove(spellId);
            return _known.Remove(spellId);
        }
    }

    /// <summary>
    /// Puts a spell on a bar at <paramref name="position"/> (0-based, clamped to the end), moving
    /// it if it is already there; later entries shift along, as the server does. Returns the
    /// position used.
    /// </summary>
    public int PlaceOnBar(int bar, int position, uint spellId)
    {
        lock (_lock)
        {
            var list = _bars[bar];
            list.Remove(spellId);
            position = Math.Clamp(position, 0, list.Count);
            list.Insert(position, spellId);
            return position;
        }
    }

    /// <summary>Takes a spell off a bar; later entries shift back. False if it was not there.</summary>
    public bool RemoveFromBar(int bar, uint spellId)
    {
        lock (_lock) return _bars[bar].Remove(spellId);
    }
}

/// <summary>
/// The shortcut (quick) bar AC keeps on the character: up to <see cref="Count"/> slots, each an
/// item (or a spell). Loaded from the PlayerDescription and changed with AddShortCut /
/// RemoveShortCut, which the server saves. Written on any thread; every accessor takes a lock.
/// </summary>
public sealed class Shortcuts
{
    public const int Count = 18;

    /// <summary>One slot: the object it uses, or a spell (and its layer) when the object is 0.</summary>
    public readonly record struct Entry(int Index, uint ObjectId, ushort SpellId, ushort Layer);

    private readonly object _lock = new();
    private readonly Entry?[] _slots = new Entry?[Count];

    public int Version { get; private set; }

    public Entry? this[int index]
    {
        get { lock (_lock) return index is >= 0 and < Count ? _slots[index] : null; }
    }

    public IReadOnlyList<Entry> All
    {
        get { lock (_lock) return _slots.Where(s => s is not null).Select(s => s!.Value).ToList(); }
    }

    public void Reset(IEnumerable<Entry> entries)
    {
        lock (_lock)
        {
            Array.Clear(_slots);
            foreach (var e in entries) if (e.Index is >= 0 and < Count) _slots[e.Index] = e;
            Version++;
        }
    }

    public void Set(Entry e)
    {
        lock (_lock)
        {
            if (e.Index is < 0 or >= Count) return;
            _slots[e.Index] = e;
            Version++;
        }
    }

    public bool Clear(int index)
    {
        lock (_lock)
        {
            if (index is < 0 or >= Count || _slots[index] is null) return false;
            _slots[index] = null;
            Version++;
            return true;
        }
    }

    /// <summary>The slot holding <paramref name="objectId"/>, or -1.</summary>
    public int IndexOf(uint objectId)
    {
        lock (_lock) return Array.FindIndex(_slots, s => s is { } e && e.ObjectId == objectId);
    }
}
