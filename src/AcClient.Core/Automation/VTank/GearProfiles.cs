using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.VTank;

public sealed record GearItem(uint Guid, string Name, EquipMask Slot);

public sealed class EquipmentSettings
{
    public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "Decal Plugins", "UtilityBelt", "equip");
    public List<GearSet> Sets { get; set; } = [];
}

public sealed record GearSet(string Name, List<GearItem> Items);

/// <summary>Native captures use exact items. External UtilityBelt gear sets are read-only VTClassic keep rules.</summary>
internal static class GearProfiles
{
    private static bool SafePart(string name) => name.Length is > 0 and <= 128 && name is not ("." or "..")
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name == name.Trim() && !name.EndsWith('.');

    public static string Validate(string name)
    {
        if (!SafePart(name)) throw new FormatException("Choose a profile name without a path.");
        return name;
    }

    // UtilityBelt has used both equip/server/character and server/character/equip.
    private static IEnumerable<string> Folders(IBotHost host, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) yield break;
        string server = host.ExprWorldName, who = host.Player?.Name ?? "";
        root = Path.TrimEndingDirectorySeparator(root);
        if (SafePart(server))
        {
            string? parent = Path.GetFileName(root).Equals("equip", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(root) : null;
            if (SafePart(who))
            {
                if (!string.IsNullOrEmpty(parent)) yield return Path.Combine(parent, server, who, "equip");
                yield return Path.Combine(root, server, who);
            }
            if (!string.IsNullOrEmpty(parent)) yield return Path.Combine(parent, server, "equip");
            yield return Path.Combine(root, server);
        }
        yield return root;
    }

    public static IEnumerable<string> Files(IBotHost host, string root) =>
        Folders(host, root).Where(Directory.Exists).SelectMany(dir => Directory.EnumerateFiles(dir, "*.utl"))
            .DistinctBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    public static VTankLootProfile Read(IBotHost host, string folder, string name)
    {
        string file = name.EndsWith(".utl", StringComparison.OrdinalIgnoreCase) ? name : name + ".utl";
        var path = Files(host, folder).FirstOrDefault(p => Path.GetFileName(p).Equals(file, StringComparison.OrdinalIgnoreCase));
        if (path == null) throw new FormatException($"No equipment profile named {name}. Check the folder on Profiles.");
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new FormatException("Equipment profile exceeds 4 MiB.");
        var profile = VTankLootProfile.Load(path);
        if (profile.Version != 1 || profile.Truncated || profile.Warnings.Count > 0 ||
            profile.Rules.Any(r => !r.Disabled && (r.Unsupported.Any() || r.Expression.Length > 0)))
            throw new FormatException($"Check {file} for incomplete or unsupported rules.");
        return profile;
    }

    public static List<GearItem> Match(IBotHost host, VTankLootProfile profile, out WorldObject? identify)
    {
        identify = null;
        var evaluator = new VTankLootEvaluator(profile) { Character = host.VTankLootCharacter };
        List<GearItem> result = [];
        Dictionary<VTankLootRule, int> counts = [];
        var worn = host.LootEquipped.ToDictionary(e => e.Item.Guid, e => e.Location);
        EquipMask taken = EquipMask.None;
        foreach (var item in host.LootCarried().Where(i => i.Details.CanWield)
            .OrderByDescending(i => worn.ContainsKey(i.Guid)).ThenBy(i => i.Guid))
        {
            var decision = evaluator.Decide(new LootItem(item, host.LootAppraisal(item.Guid), host.LootSpellName));
            if (decision.NeedsAppraisal)
            {
                identify = item;
                return [];
            }
            if (decision.Rule is not { } rule ||
                decision.Action is not (VTankLootAction.Keep or VTankLootAction.KeepUpTo)) continue;
            if (decision.Action == VTankLootAction.KeepUpTo && counts.GetValueOrDefault(rule) >= rule.KeepCount) continue;
            counts[rule] = counts.GetValueOrDefault(rule) + 1;
            EquipMask slot = worn.TryGetValue(item.Guid, out var current) ? current
                : (item.Details.ValidLocations & WieldConflicts.Hands) != 0 ? CombatModule.SlotFor(item)
                : GameClientBotHost.WieldLocation(item.Details.ValidLocations, taken);
            result.Add(new(item.Guid, item.Name, slot));
            taken |= slot;
        }
        return result;
    }

    // No unequips until every requested item and slot is accounted for.
    public static void Check(IBotHost host, List<GearItem> items)
    {
        if (items.Count == 0) throw new FormatException("No matching equipment.");
        List<(EquipMask, WorldObject)> planned = [];
        foreach (var pick in items)
        {
            if (!host.LootIsCarried(pick.Guid) || host.Find(pick.Guid) is not { } item || item.Name != pick.Name)
                throw new FormatException($"Missing {pick.Name}. Check the character and inventory.");
            if (pick.Slot == EquipMask.None || (item.Details.ValidLocations & pick.Slot) != pick.Slot)
                throw new FormatException($"Cannot equip {pick.Name} in {pick.Slot}.");
            if (planned.Any(other => other.Item2.Guid == pick.Guid) ||
                WieldConflicts.For(pick.Guid, pick.Slot, planned).Count > 0)
                throw new FormatException($"Conflicting matches for {pick.Name}. Narrow the gear rules.");
            planned.Add((pick.Slot, item));
        }
    }
}
