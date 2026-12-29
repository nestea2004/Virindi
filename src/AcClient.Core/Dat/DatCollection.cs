namespace AcClient.Core.Dat;

/// <summary>The client's dat files, opened from an AC install folder.</summary>
public sealed class DatCollection : IDisposable
{
    private readonly Dictionary<uint, Landblock?> _landblocks = new();

    public DatCollection(string installFolder)
    {
        Portal = new DatDatabase(System.IO.Path.Combine(installFolder, "client_portal.dat"));
        Cell = new DatDatabase(System.IO.Path.Combine(installFolder, "client_cell_1.dat"));
        string highRes = System.IO.Path.Combine(installFolder, "client_highres.dat");
        if (File.Exists(highRes)) HighRes = new DatDatabase(highRes);
        string local = System.IO.Path.Combine(installFolder, "client_local_English.dat");
        if (File.Exists(local)) Local = new DatDatabase(local);
        Region = Region.Parse(Portal.Read(Region.FileId) ?? throw new InvalidDataException("client_portal.dat has no Region."));
    }

    public DatDatabase Portal { get; }
    public DatDatabase Cell { get; }

    /// <summary>The optional high-resolution textures; null when the install has none.</summary>
    public DatDatabase? HighRes { get; }
    public Region Region { get; }

    /// <summary>The English text (string tables); null when the install has none.</summary>
    public DatDatabase? Local { get; }

    private Strings.CharacterTitles? _titles;

    /// <summary>Character title names, read once.</summary>
    public Strings.CharacterTitles? Titles => _titles ??= Strings.CharacterTitles.Load(Portal, Local);

    private IReadOnlyDictionary<uint, ContractInfo>? _contracts;

    /// <summary>Every contract the client knows, by id, read once.</summary>
    public IReadOnlyDictionary<uint, ContractInfo> Contracts => _contracts ??= ContractTable.Load(Portal);

    public Landblock? GetLandblock(int x, int y)
    {
        uint id = Landblock.FileId(x, y);
        lock (_landblocks)
        {
            if (_landblocks.TryGetValue(id, out var cached)) return cached;
            var data = Cell.Read(id);
            var block = data is null ? null : Landblock.Parse(data);
            _landblocks[id] = block;
            return block;
        }
    }

    /// <summary>The static objects and buildings of a landblock, or null when it has none.</summary>
    public LandblockInfo? GetLandblockInfo(int x, int y)
    {
        if (GetLandblock(x, y) is not { HasObjects: true }) return null;
        var data = Cell.Read(LandblockInfo.FileId(x, y));
        return data is null ? null : LandblockInfo.Parse(data);
    }

    /// <summary>The usual place an AC install keeps its dats, if found.</summary>
    public static string? FindInstall(params string[] candidates) =>
        candidates.FirstOrDefault(c => File.Exists(System.IO.Path.Combine(c, "client_portal.dat")));

    public void Dispose()
    {
        Portal.Dispose();
        Cell.Dispose();
        HighRes?.Dispose();
        Local?.Dispose();
    }
}
