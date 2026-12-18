using System.Buffers.Binary;

namespace AcClient.Core.Dat;

/// <summary>One entry in a dat file's directory.</summary>
public readonly record struct DatEntry(uint Id, uint Offset, uint Size, uint Flags, uint Iteration);

/// <summary>
/// Read-only access to a retail .dat archive (client_portal.dat, client_cell_1.dat, ...).
/// Files are stored as chains of fixed-size blocks, each starting with the offset of the next;
/// a B-tree directory maps 32-bit file ids to their first block.
/// </summary>
public sealed class DatDatabase : IDisposable
{
    private const int HeaderOffset = 0x140;
    private const int DirectoryBranches = 62;
    private const int DirectoryEntries = 61;
    private const int EntrySize = 24;
    private const int DirectorySize = DirectoryBranches * 4 + 4 + DirectoryEntries * EntrySize;

    private readonly FileStream _stream;
    private readonly object _lock = new();
    private readonly Dictionary<uint, DatEntry> _cache = new();

    public DatDatabase(string path)
    {
        Path = path;
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);

        Span<byte> h = stackalloc byte[64];
        _stream.Position = HeaderOffset;
        _stream.ReadExactly(h);
        FileType = BinaryPrimitives.ReadUInt32LittleEndian(h);
        BlockSize = BinaryPrimitives.ReadUInt32LittleEndian(h[4..]);
        FileSize = BinaryPrimitives.ReadUInt32LittleEndian(h[8..]);
        DataSet = BinaryPrimitives.ReadUInt32LittleEndian(h[12..]);
        RootOffset = BinaryPrimitives.ReadUInt32LittleEndian(h[32..]);

        if (BlockSize is < 64 or > 65536 || RootOffset == 0 || RootOffset >= _stream.Length)
            throw new InvalidDataException($"{path} does not look like an AC dat file (block size {BlockSize}, root 0x{RootOffset:X}).");
    }

    public string Path { get; }
    public uint FileType { get; }
    public uint BlockSize { get; }
    public uint FileSize { get; }
    public uint DataSet { get; }
    public uint RootOffset { get; }

    /// <summary>Reads a file's bytes, or null if the id is not in this dat.</summary>
    public byte[]? Read(uint id)
    {
        if (!TryFind(id, out var entry)) return null;
        lock (_lock) return ReadBlocks(entry.Offset, (int)entry.Size); // the stream position is shared
    }

    public bool Contains(uint id) => TryFind(id, out _);

    public bool TryFind(uint id, out DatEntry entry)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(id, out entry)) return true;

            uint node = RootOffset;
            for (int depth = 0; depth < 32; depth++)
            {
                var dir = ReadBlocks(node, DirectorySize);
                int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(DirectoryBranches * 4));
                bool leaf = BinaryPrimitives.ReadUInt32LittleEndian(dir) == 0;

                // Entries are sorted by id: binary search, then descend the branch to the left of
                // the first entry that is greater.
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    var e = ReadEntry(dir, mid);
                    if (e.Id == id) { _cache[id] = entry = e; return true; }
                    if (e.Id < id) lo = mid + 1; else hi = mid - 1;
                }

                if (leaf) break;
                node = BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(lo * 4));
                if (node == 0) break;
            }
            entry = default;
            return false;
        }
    }

    /// <summary>Walks the whole directory. Slow on the big dats; meant for tools and tests.</summary>
    public IEnumerable<DatEntry> Entries()
    {
        var pending = new Stack<uint>();
        pending.Push(RootOffset);
        while (pending.Count > 0)
        {
            byte[] dir;
            lock (_lock) dir = ReadBlocks(pending.Pop(), DirectorySize);
            int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(DirectoryBranches * 4));
            bool leaf = BinaryPrimitives.ReadUInt32LittleEndian(dir) == 0;
            if (!leaf)
                for (int i = count; i >= 0; i--)
                    pending.Push(BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(i * 4)));
            for (int i = 0; i < count; i++)
                yield return ReadEntry(dir, i);
        }
    }

    private static DatEntry ReadEntry(byte[] dir, int index)
    {
        var s = dir.AsSpan(DirectoryBranches * 4 + 4 + index * EntrySize);
        return new DatEntry(
            Flags: BinaryPrimitives.ReadUInt32LittleEndian(s),
            Id: BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
            Offset: BinaryPrimitives.ReadUInt32LittleEndian(s[8..]),
            Size: BinaryPrimitives.ReadUInt32LittleEndian(s[12..]),
            Iteration: BinaryPrimitives.ReadUInt32LittleEndian(s[20..]));
    }

    /// <summary>Follows a block chain from <paramref name="offset"/>, collecting <paramref name="size"/> bytes.</summary>
    private byte[] ReadBlocks(uint offset, int size)
    {
        var result = new byte[size];
        int payload = (int)BlockSize - 4;
        Span<byte> next = stackalloc byte[4];
        int written = 0;
        while (written < size)
        {
            if (offset == 0 || offset >= _stream.Length)
                throw new InvalidDataException($"Broken block chain in {Path} at 0x{offset:X}.");
            _stream.Position = offset;
            _stream.ReadExactly(next);
            int chunk = Math.Min(payload, size - written);
            _stream.ReadExactly(result, written, chunk);
            written += chunk;
            offset = BinaryPrimitives.ReadUInt32LittleEndian(next) & 0x7FFFFFFF;
        }
        return result;
    }

    public void Dispose() => _stream.Dispose();
}
