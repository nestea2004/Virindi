using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.MagTools.ItemInfo;

/// <summary>The item info settings.</summary>
public sealed class ItemInfoSettings
{
    /// <summary>Print the item line in chat when you identify an item.</summary>
    public bool Enabled { get; set; } = true;
    public bool ShowValueAndBurden { get; set; } = true;
    public bool ShowAllSpells { get; set; }
    /// <summary>
    /// Also print items in an opened corpse or chest once they are identified (by you or the
    /// looter) when the VTank loot profile keeps them (Mag-Tools' "detect items in containers").
    /// </summary>
    public bool ShowKeptCorpseItems { get; set; } = true;
}

/// <summary>
/// Prints an item's one-line summary in chat when it is identified (after Mag-Tools' item info
/// on identify, by Mag-nus). Items you asked to identify always print; with a VTank loot
/// profile in use, the line starts with "+(rule)" when a rule keeps it and "-" when none does,
/// and kept items found in opened corpses print too.
/// </summary>
public sealed class ItemInfoModule : MagToolsFeature<ItemInfoSettings>
{
    /// <summary>How long after asking an identify still counts as yours.</summary>
    public static readonly TimeSpan AskedFor = TimeSpan.FromSeconds(15);

    public override string Name => "ItemInfo";
    public override bool Enabled => Settings.Enabled || Settings.ShowKeptCorpseItems;

    /// <summary>
    /// Overrides how a matching VTank loot rule is found: the rule's name, or null for none. Unset:
    /// the looter's VTank profile (when one is in use) decides.
    /// </summary>
    public Func<WorldObject, string?>? LootRuleName { get; set; }

    /// <summary>The lines printed, newest last (for the page and tests).</summary>
    public IReadOnlyList<string> Printed => _printed;

    private readonly Dictionary<uint, DateTime> _asked = new();
    private readonly HashSet<uint> _shownFromContainers = new();
    private readonly List<string> _printed = new();
    private BotContext? _ctx;
    private VTankLootProfile? _profile;
    private VTankLootEvaluator? _evaluator;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.LootAppraised += Appraised;
    }

    /// <summary>The player asked to identify <paramref name="guid"/> (the inspect window, the examine key).</summary>
    public void UserAsked(uint guid)
    {
        if (_ctx is { } ctx) _asked[guid] = ctx.Now;
    }

    private void Appraised(ItemAppraisal a)
    {
        if (_ctx is not { } ctx || !a.Success) return;
        var host = ctx.Host;
        if (host.Find(a.Guid) is not { } item || item.IsCreature || item.IsPlayer) return;
        bool asked = _asked.Remove(a.Guid, out var when) && ctx.Now - when <= AskedFor;
        if (asked && Settings.Enabled)
        {
            Print(host, item, a);
            return;
        }
        // An item lying in an open corpse or chest: only when the profile keeps it, once.
        if (Settings.ShowKeptCorpseItems && item.ContainerId != 0 && host.LootIsOpen(item.ContainerId)
            && host.Find(item.ContainerId) is { } container && !Belongings.IsMine(host, container) && container.Guid != host.PlayerGuid
            && Judge(ctx, item, a) is { Keep: true } && _shownFromContainers.Add(item.Guid))
            Print(host, item, a);
    }

    private void Print(IBotHost host, WorldObject item, ItemAppraisal a)
    {
        var options = new ItemInfoOptions { ShowValueAndBurden = Settings.ShowValueAndBurden, ShowAllSpells = Settings.ShowAllSpells };
        string line = ItemInfoText.Line(item, a, host.LootSpellName, options, LevelOf(host));
        if (_ctx is { } ctx && Judge(ctx, item, a) is { } verdict) line = ItemInfoText.RulePrefix(verdict.Keep, verdict.Rule) + line;
        _printed.Add(line);
        if (_printed.Count > 50) _printed.RemoveAt(0);
        host.Notify(line);
    }

    private static Func<uint, int?> LevelOf(IBotHost host) => id => host.BuffsSpellTable.TryGetValue(id, out var s) ? s.Level : null;

    /// <summary>Whether a VTank rule keeps the item, and which; null when no profile is in use.</summary>
    public (bool Keep, string? Rule)? Judge(BotContext ctx, WorldObject item, ItemAppraisal? a)
    {
        if (LootRuleName is { } custom) return custom(item) is { } name ? (true, name) : (false, null);
        if (ctx.TryModule<LootModule>()?.Profile is not { } profile) return null;
        if (!ReferenceEquals(profile, _profile)) { _profile = profile; _evaluator = new VTankLootEvaluator(profile); }
        var decision = _evaluator!.Decide(new LootItem(item, a, ctx.Host.LootSpellName), final: true);
        return (decision.Loot, decision.Rule?.Name);
    }
}
