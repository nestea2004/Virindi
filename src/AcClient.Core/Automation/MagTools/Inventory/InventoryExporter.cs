using System.Globalization;
using System.Text;
using AcClient.Core.Automation.MagTools.ItemInfo;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Inventory;

/// <summary>One carried item as the export lists it.</summary>
public sealed record InventoryRow(
    string Name, uint Guid, int Count, int Value, int Burden, string Class, string Where, string Info);

/// <summary>A character's inventory as logged: who, when, and every item.</summary>
public sealed class InventoryLog
{
    public string Character { get; set; } = "";
    public string Server { get; set; } = "";
    public DateTime Written { get; set; }
    public List<InventoryRow> Items { get; set; } = new();
}

/// <summary>
/// Writes the character's inventory out (after Mag-Tools' inventory exporter and logger by
/// Mag-nus): a CSV on request, and a JSON log per character kept up to date, so every
/// character's items can be looked up later. Appraised items carry their one-line summary.
/// </summary>
public static class InventoryExporter
{
    public const string Area = "inventory";

    /// <summary>Every carried and worn item, packs first.</summary>
    public static List<InventoryRow> Rows(IBotHost host)
    {
        var me = host.PlayerGuid;
        var worn = host.LootEquipped.ToDictionary(e => e.Item.Guid, e => e.Location);
        var rows = new List<InventoryRow>();
        foreach (var o in host.LootCarried())
        {
            string where = worn.TryGetValue(o.Guid, out var slot) ? "Worn: " + slot
                : o.ContainerId == me ? "Main pack"
                : host.Find(o.ContainerId) is { } pack ? pack.Name : "Pack";
            string info = host.LootAppraisal(o.Guid) is { } a ? ItemInfoText.Line(o, a, host.LootSpellName) : "";
            rows.Add(new InventoryRow(o.Name, o.Guid, Math.Max(1, o.Details.StackSize ?? 1), o.Details.Value ?? 0, o.Details.Burden ?? 0,
                VTankLootKeys.ObjectClass(o, o.Type).ToString(), where, info));
        }
        return rows.OrderBy(r => r.Where.StartsWith("Worn") ? 0 : r.Where == "Main pack" ? 1 : 2).ThenBy(r => r.Where).ThenBy(r => r.Name).ToList();
    }

    /// <summary>The rows as CSV (a header, then one line per item; fields quoted where needed).</summary>
    public static string Csv(IEnumerable<InventoryRow> rows)
    {
        var sb = new StringBuilder("Name,Id,Count,Value,Burden,Class,Where,Info\r\n");
        foreach (var r in rows)
            sb.Append(string.Join(",", Field(r.Name), "0x" + r.Guid.ToString("X8"), r.Count.ToString(CultureInfo.InvariantCulture),
                r.Value.ToString(CultureInfo.InvariantCulture), r.Burden.ToString(CultureInfo.InvariantCulture), r.Class, Field(r.Where), Field(r.Info))).Append("\r\n");
        return sb.ToString();
    }

    private static string Field(string s) => s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";

    /// <summary>Writes a CSV export (the page's Export button); returns its path, or null when it can't be written.</summary>
    public static string? Export(IBotHost host, DateTime now)
    {
        string who = MagToolsStore.SafeName(host.Player?.Name ?? "");
        string? path = MagToolsStore.PathOf(host, "exports", $"{who} inventory {now:yyyy-MM-dd HH-mm-ss}.csv");
        if (path is null) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Csv(Rows(host)));
            return path;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Keeps the character's JSON log (inventory/&lt;server&gt;/&lt;character&gt;.json) current.</summary>
    public static bool Log(IBotHost host)
    {
        if (host.Player?.Name is not { Length: > 0 } name) return false;
        var log = new InventoryLog { Character = name, Server = host.MagToolsServer, Written = DateTime.UtcNow, Items = Rows(host) };
        if (log.Items.Count == 0) return false;
        string server = MagToolsStore.SafeName(host.MagToolsServer);
        return MagToolsStore.Save(MagToolsStore.PathOf(host, Path.Combine(Area, server), MagToolsStore.SafeName(name) + ".json"), log);
    }

    /// <summary>Every logged character's inventory on this server (for searching what another character has).</summary>
    public static List<InventoryLog> Logged(IBotHost host)
    {
        string server = MagToolsStore.SafeName(host.MagToolsServer);
        if (MagToolsStore.PathOf(host, Path.Combine(Area, server), "x") is not { } any) return new();
        string folder = Path.GetDirectoryName(any)!;
        if (!Directory.Exists(folder)) return new();
        return Directory.EnumerateFiles(folder, "*.json").Select(MagToolsStore.Load<InventoryLog>).Where(l => l is not null).Select(l => l!).ToList();
    }
}
