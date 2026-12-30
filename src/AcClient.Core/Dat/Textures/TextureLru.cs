using System.Diagnostics.CodeAnalysis;

namespace AcClient.Core.Dat.Textures;

/// <summary>Least-recently-used texture data. Caller serializes access. Eviction drops only
/// the cache reference, as visible objects may still own the resource.</summary>
public sealed class TextureLru<TKey, TValue>(long budgetBytes) where TKey : notnull
{
    private sealed record Entry(TKey Key, TValue Value, long Bytes);
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _entries = new();
    private readonly LinkedList<Entry> _recent = new();
    private long _bytes;

    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (!_entries.TryGetValue(key, out var node))
        {
            value = default;
            return false;
        }
        _recent.Remove(node);
        _recent.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    public void Store(TKey key, TValue value, long bytes)
    {
        // Charge a minimum for keys, list nodes and failed lookups without pixels.
        bytes = Math.Max(256, bytes);
        if (_entries.Remove(key, out var old))
        {
            _recent.Remove(old);
            _bytes -= old.Value.Bytes;
        }
        if (bytes > budgetBytes) return;
        while (_bytes > budgetBytes - bytes)
        {
            var oldest = _recent.Last!.Value;
            _recent.RemoveLast();
            _entries.Remove(oldest.Key);
            _bytes -= oldest.Bytes;
        }
        _entries.Add(key, _recent.AddFirst(new Entry(key, value, bytes)));
        _bytes += bytes;
    }

    public void Clear()
    {
        _entries.Clear();
        _recent.Clear();
        _bytes = 0;
    }
}
