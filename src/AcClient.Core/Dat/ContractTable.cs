using System.Numerics;
using System.Text.RegularExpressions;
using AcClient.Core.Net;
using AcClient.Core.World;

namespace AcClient.Core.Dat;

/// <summary>A contract as the game files describe it: what to do, for whom and where.</summary>
/// <param name="ProgressText">How its count reads, "%d" standing for the number so far ("%d/20 Guardians"); "" when it has none.</param>
public sealed partial record ContractInfo(uint Id, string Name, string Description, string ProgressText, string StartNpc, string EndNpc,
    Position? Start, Position? End, Position? Area)
{
    /// <summary>How many it takes, when its progress text says ("%d/20 Guardians": 20).</summary>
    public int? Needed => NeededPattern().Match(ProgressText) is { Success: true } m && int.TryParse(m.Groups[1].Value, out int n) ? n : null;

    /// <summary>"7/20 Guardians", or null when the contract has no count.</summary>
    public string? Progress(int done) => ProgressText.Contains("%d") ? ProgressText.Replace("%d", done.ToString()) : null;

    [GeneratedRegex(@"%d\s*/\s*(\d+)")]
    private static partial Regex NeededPattern();
}

/// <summary>Every contract the client knows: client_portal.dat's file 0x0E00001D.</summary>
public static class ContractTable
{
    public const uint FileId = 0x0E00001D;

    /// <summary>The contracts by id; empty when the dat has no such file or it doesn't read.</summary>
    public static IReadOnlyDictionary<uint, ContractInfo> Load(DatDatabase portal)
    {
        try { return portal.Read(FileId) is { } data ? Parse(data) : new Dictionary<uint, ContractInfo>(); }
        catch (EndOfStreamException) { return new Dictionary<uint, ContractInfo>(); }
    }

    public static IReadOnlyDictionary<uint, ContractInfo> Parse(byte[] data)
    {
        var r = new PacketReader(data);
        r.ReadUInt32(); // the file's id
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var all = new Dictionary<uint, ContractInfo>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = r.ReadUInt32();
            r.ReadUInt32(); // version
            r.ReadUInt32(); // the id again
            string name = r.ReadString16L(), description = r.ReadString16L(), progress = r.ReadString16L();
            string start = r.ReadString16L(), end = r.ReadString16L();
            for (int flag = 0; flag < 6; flag++) r.ReadString16L(); // the server's quest flags for each stage
            all[id] = new ContractInfo(id, name.Trim(), description.Trim(), progress.Trim(), start.Trim(), end.Trim(), Place(ref r), Place(ref r), Place(ref r));
        }
        return all;
    }

    private static Position? Place(ref PacketReader r)
    {
        uint cell = r.ReadUInt32();
        var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        float w = r.ReadSingle();
        var turn = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), w);
        return cell == 0 ? null : new Position(cell, at, turn);
    }
}
