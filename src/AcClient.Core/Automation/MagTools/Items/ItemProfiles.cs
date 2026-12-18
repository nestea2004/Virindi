using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Items;

/// <summary>
/// A VTank loot profile read from a file and read again when the file changes, with an evaluator
/// for it set up as LifeTank's looter does (the character, and KeepUpTo counting the carried
/// items the rule matches). Mag-Tools' item tools each look for a profile by name: a vendor's,
/// a trade partner's, "&lt;character&gt;.AutoPack".
/// </summary>
public sealed class ProfileFile
{
    private string _path = "";
    private DateTime _stamp;
    private VTankLootEvaluator? _evaluator;

    /// <summary>Why the last load failed, or null.</summary>
    public string? Error { get; private set; }
    public string Path => _path;
    public VTankLootProfile? Profile => _evaluator?.Profile;

    /// <summary>The evaluator for <paramref name="path"/>, loading or re-reading it as needed; null when there is no such file or it can't be read.</summary>
    public VTankLootEvaluator? For(string path)
    {
        Error = null;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { _evaluator = null; _path = path; Error = "no profile " + System.IO.Path.GetFileName(path); return null; }
        var stamp = File.GetLastWriteTimeUtc(path);
        if (_evaluator is not null && path.Equals(_path, StringComparison.OrdinalIgnoreCase) && stamp == _stamp) return _evaluator;
        try
        {
            _evaluator = new VTankLootEvaluator(VTankLootProfile.Load(path));
            _path = path;
            _stamp = stamp;
            return _evaluator;
        }
        catch (Exception e)
        {
            _evaluator = null;
            Error = $"{System.IO.Path.GetFileName(path)}: {e.Message}";
            return null;
        }
    }
}

/// <summary>Helpers the item tools share: judging an item by a profile, and the player's belongings.</summary>
public static class ItemProfiles
{
    /// <summary>Mag-Tools' "personal folder": where its per-vendor, per-trader and AutoPack profiles live.</summary>
    public static string DefaultFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Virindi", "Mag-Tools");

    /// <summary>The profile file for a name ("Thorsten the Jeweler" → folder\Thorsten the Jeweler.utl), with characters a file name can't hold left out.</summary>
    public static string FileFor(string folder, string name)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        string safe = new(name.Where(c => !bad.Contains(c)).ToArray());
        return System.IO.Path.Combine(string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder, safe.Trim() + ".utl");
    }

    public static LootItem Item(IBotHost host, WorldObject o) => new(o, host.LootAppraisal(o.Guid), host.LootSpellName);

    /// <summary>Points the evaluator at the game: the character's requirements and KeepUpTo's count of carried matching items.</summary>
    public static VTankLootEvaluator Prepare(IBotHost host, VTankLootEvaluator vt)
    {
        vt.Character = host.VTankLootCharacter;
        vt.CarriedMatching = rule => host.LootCarried()
            .Where(o => vt.Match(rule, Item(host, o)) == VTankMatch.Yes)
            .Sum(o => Math.Max(1, o.Details.StackSize ?? 1));
        return vt;
    }

    /// <summary>Carried items that are not worn and not packs: what can be sold, traded, packed.</summary>
    public static IEnumerable<WorldObject> LooseItems(IBotHost host) =>
        host.LootCarried().Where(o => !IsWorn(host, o) && (o.Type & ItemType.Container) == 0);

    public static bool IsWorn(IBotHost host, WorldObject o) =>
        o.Details.CurrentWieldedLocation != 0 || (host.PlayerGuid is { } me && o.WielderId == me) || host.LootEquipped.Any(e => e.Item.Guid == o.Guid);

    /// <summary>A stack's count (1 for an item that doesn't stack).</summary>
    public static int Count(WorldObject o) => Math.Max(1, o.Details.StackSize ?? 1);
}
