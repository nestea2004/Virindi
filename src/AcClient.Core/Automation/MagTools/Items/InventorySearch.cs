using System.Text.RegularExpressions;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.MagTools.Items;

/// <summary>
/// Mag-Tools' inventory search (after Mag-Tools by Mag-nus): a regular expression (case
/// ignored) matched against each carried item's description, the lines its tooltip shows, so
/// "Epic" or "Slashing Bane" or "Workmanship 10" finds items by what they are, not only by name.
/// </summary>
public static class InventorySearch
{
    /// <summary>An item's searchable text: name, then the tooltip's lines.</summary>
    public static string Describe(IBotHost host, WorldObject o)
    {
        var tip = ItemTooltips.Build(o, host.LootAppraisal(o.Guid), id => host.LootSpellName(id), null);
        return tip.Name + "\n" + string.Join("\n", tip.Lines.Select(l => l.Right == "" ? l.Left : l.Left + " " + l.Right));
    }

    /// <summary>Carried items whose description matches; everything for an empty pattern; nothing for a broken one.</summary>
    public static IReadOnlyList<WorldObject> Find(IBotHost host, string pattern)
    {
        var items = host.LootCarried().OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (string.IsNullOrWhiteSpace(pattern)) return items;
        Regex rx;
        try { rx = new Regex(pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)); }
        catch (ArgumentException) { return Array.Empty<WorldObject>(); }
        return items.Where(o =>
        {
            try { return rx.IsMatch(Describe(host, o)); }
            catch (RegexMatchTimeoutException) { return false; }
        }).ToList();
    }
}
