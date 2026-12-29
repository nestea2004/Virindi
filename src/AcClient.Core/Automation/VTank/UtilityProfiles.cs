using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.VTank;

/// <summary>Finds UtilityBelt's item profiles (its folders are only read) and judges items by them.</summary>
internal static class UtilityProfiles
{
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Decal Plugins", "UtilityBelt");

    private static bool SafePart(string name) => name.Length is > 0 and <= 128 && name is not ("." or "..")
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name == name.Trim() && !name.EndsWith('.');

    /// <summary>The character's folder for <paramref name="kind"/> first, then the server's, then the shared one.</summary>
    private static IEnumerable<string> Folders(IBotHost host, string root, string kind)
    {
        if (string.IsNullOrWhiteSpace(root)) yield break;
        string server = host.ExprWorldName, who = host.Player?.Name ?? "";
        if (SafePart(server))
        {
            if (SafePart(who))
            {
                yield return Path.Combine(root, server, who, kind);
                yield return Path.Combine(root, kind, server, who);
            }
            yield return Path.Combine(root, server, kind);
            yield return Path.Combine(root, kind, server);
        }
        yield return Path.Combine(root, kind);
    }

    /// <summary>The file for the first of <paramref name="names"/> found in any of the folders, or null. A name with a path in it is refused.</summary>
    public static string? Find(IBotHost host, string root, string kind, IEnumerable<string> names, string? lastFolder = null)
    {
        var folders = Folders(host, root, kind).ToList();
        if (!string.IsNullOrWhiteSpace(lastFolder)) folders.Add(lastFolder);
        foreach (string name in names)
        {
            if (!SafePart(name)) throw new FormatException("Choose a profile name without a path.");
            string file = name.EndsWith(".utl", StringComparison.OrdinalIgnoreCase) ? name : name + ".utl";
            foreach (string folder in folders)
                if (Path.Combine(folder, file) is var path && File.Exists(path)) return path;
        }
        return null;
    }

    public static string FileName(string name) =>
        new string(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim().TrimEnd('.');

    public static VTankLootEvaluator Load(IBotHost host, string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new FormatException("The profile exceeds 4 MiB.");
        return For(host, VTankLootProfile.Load(path));
    }

    public static VTankLootEvaluator For(IBotHost host, VTankLootProfile profile)
    {
        // A file that wasn't read whole may be missing the rule that keeps something.
        if (profile.Version != 1 || profile.Truncated) throw new FormatException("The profile is incomplete or of an unknown version.");
        return ItemProfiles.Prepare(host, new VTankLootEvaluator(profile));
    }

    /// <summary>
    /// The first rule that matches, KeepUpTo's count left aside. <c>Known</c> is false when it can't be told yet
    /// (an appraisal is missing) or at all (a rule before it uses something LifeTank can't read): the item then stays.
    /// </summary>
    public static (VTankLootRule? Rule, bool Known) FirstRule(VTankLootEvaluator vt, LootItem item)
    {
        foreach (var rule in vt.Profile.Rules.Where(r => !r.Disabled))
        {
            bool unread = rule.Expression.Trim().Length > 0, waiting = false, no = false;
            foreach (var q in rule.Requirements.Where(q => q.Type != VTankLootRuleType.DisabledRule))
            {
                if (!q.Supported) { unread = true; continue; }
                var match = vt.Match(q, item);
                if (match == VTankMatch.No) { no = true; break; }
                waiting |= match == VTankMatch.NeedsAppraisal;
            }
            if (no) continue;
            return unread || waiting ? (null, false) : (rule, true);
        }
        return (null, true);
    }

    private const uint RetainedProperty = 91;

    /// <summary>
    /// Why an item must not be salvaged, sold or given by a profile, or null when it may be: worn, not
    /// identified, a rare, tinkered, imbued, inscribed or retained; and, unless it is only
    /// being given to an NPC (<paramref name="toNpc"/>, who may well want it), attuned or bonded.
    /// </summary>
    public static string? WhyKeep(IBotHost host, LootItem item, bool toNpc = false)
    {
        if (!host.LootIsCarried(item.Guid)) return "not carried";
        if (ItemProfiles.IsWorn(host, item.Object)) return "worn";
        if ((item.Type & ItemType.Container) != 0) return "a container";
        if (item.Appraisal is not { Success: true } a) return "not identified";
        if (item.IsRare) return "rare";
        if (item.Tinkers > 0) return "tinkered";
        if ((a.Int(Prop.Int.ImbuedEffect) ?? 0) != 0) return "imbued";
        if (item.Inscription.Length > 0) return "inscribed";
        if (a.Bools.GetValueOrDefault(RetainedProperty)) return "retained";
        if (!toNpc && (a.Int(Prop.Int.Attuned) ?? 0) > 0) return "attuned";
        if (!toNpc && (a.Int(Prop.Int.Bonded) ?? 0) > 0) return "bonded";
        return null;
    }
}
