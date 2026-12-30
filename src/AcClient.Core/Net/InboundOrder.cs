namespace AcClient.Core.Net;

/// <summary>
/// Puts the server's packets back in order. A packet that arrives ahead of a missing one is held
/// until the gap closes: the missing packet arrives, the server says it no longer has it, or it
/// has been missing for <see cref="GiveUpAfter"/>. Not thread-safe; the caller locks.
/// </summary>
internal sealed class InboundOrder
{
    /// <summary>The first sequence number that carries data (ACE starts its numbering at 1, unused).</summary>
    public const uint First = 2;
    /// <summary>A first packet up to this far on means earlier ones are late or lost; beyond it, the server numbers differently.</summary>
    private const uint StartWindow = 64;
    /// <summary>A number further ahead than this isn't believed.</summary>
    public const uint MaxAhead = 4096;
    public const int MaxRequested = 64;

    /// <summary>How long a gap may last before asking for what is missing: long enough for packets that only swapped places.</summary>
    public static readonly TimeSpan AskAfter = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan AskAgainAfter = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);

    // Arrived (its fragments) or given up on (none), past the first gap.
    private readonly SortedDictionary<uint, IReadOnlyList<Fragment>> _held = new();
    private readonly List<Fragment> _ready = new();
    private bool _started;
    private DateTime _gapSince, _askAt;

    /// <summary>Everything up to and including this has arrived or been given up on: what we acknowledge.</summary>
    public uint Contiguous { get; private set; }

    /// <summary>Packets waiting for an earlier one.</summary>
    public int Held => _held.Count;

    /// <summary>Takes in a packet. False for one already seen, or numbered impossibly far ahead.</summary>
    public bool Accept(uint sequence, IReadOnlyList<Fragment> fragments, DateTime now)
    {
        if (!_started)
        {
            _started = true;
            Contiguous = sequence < First + StartWindow ? First - 1 : sequence - 1;
        }
        if (sequence <= Contiguous || sequence - Contiguous > MaxAhead || !_held.TryAdd(sequence, fragments)) return false;
        Advance(now, wasWaiting: _held.Count > 1);
        return true;
    }

    /// <summary>The server can't send these again: stop waiting for them. Returns how many were still missing.</summary>
    public int Lost(IEnumerable<uint> sequences, DateTime now)
    {
        // Only what we are waiting for: nothing is missing past the last packet that arrived.
        if (_held.Count == 0) return 0;
        uint last = _held.Keys.Last();
        int lost = 0;
        foreach (uint sequence in sequences)
            if (sequence > Contiguous && sequence < last && _held.TryAdd(sequence, [])) lost++;
        if (lost > 0) Advance(now, wasWaiting: true);
        return lost;
    }

    /// <summary>Stops waiting for a gap that has lasted too long. Returns how many packets were skipped.</summary>
    public uint GiveUp(DateTime now)
    {
        if (_held.Count == 0 || now - _gapSince < GiveUpAfter) return 0;
        uint next = _held.Keys.First(), skipped = next - Contiguous - 1;
        Contiguous = next - 1;
        Advance(now, wasWaiting: true);
        return skipped;
    }

    /// <summary>The missing packets to ask the server for now; empty when there are none or it is too soon.</summary>
    public List<uint> ToRequest(DateTime now)
    {
        var missing = new List<uint>();
        if (_held.Count == 0 || now < _askAt) return missing;
        _askAt = now + AskAgainAfter;
        uint next = Contiguous + 1;
        foreach (uint arrived in _held.Keys)
        {
            for (; next < arrived; next++)
            {
                if (missing.Count == MaxRequested) return missing;
                missing.Add(next);
            }
            next = arrived + 1;
        }
        return missing;
    }

    /// <summary>The fragments whose turn has come, in the server's order.</summary>
    public Fragment[] TakeReady()
    {
        if (_ready.Count == 0) return [];
        var ready = _ready.ToArray();
        _ready.Clear();
        return ready;
    }

    private void Advance(DateTime now, bool wasWaiting)
    {
        bool moved = false;
        while (_held.Remove(Contiguous + 1, out var fragments))
        {
            _ready.AddRange(fragments);
            Contiguous++;
            moved = true;
        }
        if (_held.Count == 0) return;
        if (moved || !wasWaiting) _gapSince = now; // a new gap, or the next one
        if (!wasWaiting) _askAt = now + AskAfter;
    }
}
