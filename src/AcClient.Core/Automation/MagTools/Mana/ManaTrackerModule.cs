using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.MagTools.Mana;

/// <summary>The mana tracker's settings (saved in the character's profile).</summary>
public sealed class ManaTrackerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Warn in chat when a worn item has less than this many minutes of mana left (0 = never).</summary>
    public int WarnMinutes { get; set; } = 5;
    /// <summary>Show the small Mag-Tools panel on screen (mana left, damage per second).</summary>
    public bool ShowHud { get; set; }
}

/// <summary>Where a worn item stands for mana.</summary>
public enum ManaItemState
{
    /// <summary>Not appraised yet.</summary>
    Unknown,
    /// <summary>No spells or no mana: nothing to keep up.</summary>
    NotActivatable,
    /// <summary>Its spells are up and it burns mana.</summary>
    Active,
    /// <summary>Out of mana: its spells are down.</summary>
    Empty,
}

/// <summary>One worn item's mana as last appraised and as estimated now.</summary>
public sealed record ManaItem(uint Guid, string Name, EquipMask Location, ManaItemState State, int Mana, int MaxMana,
    double SecondsPerPoint, TimeSpan? TimeLeft, IReadOnlyList<uint> Spells)
{
    /// <summary>Mana it needs to be full.</summary>
    public int Missing => Math.Max(0, MaxMana - Mana);
}

/// <summary>
/// Mag-Tools' mana tracker (after Mag-Tools by Mag-nus): the worn items that use mana, how much
/// each has, how fast it burns and how long it lasts, estimated between appraisals from the
/// time the last one arrived. Items are appraised as they are put on, again every few minutes,
/// and when one is about to run out; a warning goes to chat when one drops under the set minutes.
/// </summary>
public sealed class ManaTrackerModule : MagToolsFeature<ManaTrackerSettings>
{
    public override string Name => "MagMana";
    public override bool Enabled => Settings.Enabled;

    /// <summary>The server burns item mana on a 5-second heartbeat.</summary>
    public const double BurnTick = 5;
    /// <summary>Appraise a worn item again after this long, so the estimate doesn't drift.</summary>
    public static readonly TimeSpan Reappraise = TimeSpan.FromMinutes(10);
    /// <summary>At most one appraisal asked for this often.</summary>
    public static readonly TimeSpan AppraiseGap = TimeSpan.FromSeconds(1.5);

    private readonly Dictionary<uint, DateTime> _appraisedAt = new();
    private readonly Dictionary<uint, DateTime> _askedAt = new();
    private readonly HashSet<uint> _warned = new();
    private DateTime _nextAsk;
    private DateTime _nextUpdate;
    private BotContext? _ctx;

    /// <summary>The worn items with mana, as of the last update (about once a second).</summary>
    public IReadOnlyList<ManaItem> Items { get; private set; } = [];

    /// <summary>How long until the first worn item runs dry; null when nothing burns mana (or nothing is known).</summary>
    public TimeSpan? TimeLeft
    {
        get
        {
            var burning = Items.Where(i => i.State == ManaItemState.Active && i.TimeLeft is not null).Select(i => i.TimeLeft!.Value).ToList();
            return burning.Count == 0 ? null : burning.Min();
        }
    }

    /// <summary>Mana needed to fill every worn item.</summary>
    public int TotalMissing => Items.Where(i => i.State is ManaItemState.Active or ManaItemState.Empty).Sum(i => i.Missing);

    public event Action? Changed;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.MagToolsAppraised += a => _appraisedAt[a.Guid] = ctx.Now;
    }

    public override void Background(BotContext ctx)
    {
        _ctx = ctx;
        if (ctx.Now < _nextUpdate) return;
        _nextUpdate = ctx.Now + TimeSpan.FromSeconds(1);
        Update(ctx);
    }

    /// <summary>Works the list out again (public for tests).</summary>
    public void Update(BotContext ctx)
    {
        var host = ctx.Host;
        var list = new List<ManaItem>();
        var worn = host.MagToolsEquipped.GroupBy(p => p.Item.Guid).Select(g => (Location: g.Aggregate((EquipMask)0, (m, p) => m | p.Location), g.First().Item)).ToList();
        foreach (var (location, item) in worn)
        {
            var appraisal = host.MagToolsAppraisal(item.Guid);
            DateTime at = _appraisedAt.TryGetValue(item.Guid, out var t) ? t : ctx.Now;
            if (appraisal is not null && !_appraisedAt.ContainsKey(item.Guid)) _appraisedAt[item.Guid] = at;
            var entry = Estimate(item.Guid, item.Name, location, appraisal, ctx.Now - at);
            if (entry.State != ManaItemState.NotActivatable) list.Add(entry);

            // Appraise what isn't known, what is old, and what is about to run out.
            bool due = appraisal is null || ctx.Now - at > Reappraise
                || (entry.TimeLeft is { } left && left < TimeSpan.FromMinutes(2) && ctx.Now - at > TimeSpan.FromSeconds(30));
            if (due && ctx.Now >= _nextAsk && (!_askedAt.TryGetValue(item.Guid, out var asked) || ctx.Now - asked > TimeSpan.FromSeconds(20)))
            {
                _askedAt[item.Guid] = ctx.Now;
                _nextAsk = ctx.Now + AppraiseGap;
                host.Appraise(item.Guid);
            }
        }
        foreach (var gone in _warned.Where(g => worn.All(w => w.Item.Guid != g)).ToList()) _warned.Remove(gone);
        Items = list.OrderBy(i => i.TimeLeft ?? TimeSpan.MaxValue).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Warn(ctx);
        Changed?.Invoke();
    }

    private void Warn(BotContext ctx)
    {
        if (Settings.WarnMinutes <= 0) return;
        var limit = TimeSpan.FromMinutes(Settings.WarnMinutes);
        foreach (var i in Items)
        {
            bool low = i.State == ManaItemState.Empty || (i.State == ManaItemState.Active && i.TimeLeft is { } t && t < limit);
            if (!low) { _warned.Remove(i.Guid); continue; }
            if (!_warned.Add(i.Guid)) continue;
            ctx.Host.Notify(i.State == ManaItemState.Empty
                ? $"[Mag-Tools] {i.Name} is out of mana."
                : $"[Mag-Tools] {i.Name} has {Format(i.TimeLeft)} of mana left.");
        }
    }

    /// <summary>
    /// An item's mana now, from an appraisal <paramref name="since"/> ago: the server takes a
    /// point every whole number of 5-second ticks, so an item losing r mana a second loses one
    /// point every ⌈1 / (5r)⌉ ticks.
    /// </summary>
    public static ManaItem Estimate(uint guid, string name, EquipMask location, ItemAppraisal? a, TimeSpan since)
    {
        if (a is null) return new ManaItem(guid, name, location, ManaItemState.Unknown, 0, 0, 0, null, []);
        var spells = a.Spells.Where(s => (s & ItemAppraisal.ActiveEnchantment) == 0).ToList();
        int max = a.Int(Prop.Int.ItemMaxMana) ?? 0;
        int mana = a.Int(Prop.Int.ItemCurMana) ?? 0;
        if (spells.Count == 0 || max <= 0) return new ManaItem(guid, name, location, ManaItemState.NotActivatable, mana, max, 0, null, spells);
        double rate = -(a.Float(Prop.Float.ManaRate) ?? 0);
        double perPoint = rate > 0 ? Math.Ceiling(1 / (BurnTick * rate)) * BurnTick : 0;
        if (perPoint > 0) mana = Math.Max(0, mana - (int)(Math.Max(0, since.TotalSeconds) / perPoint));
        if (mana <= 0) return new ManaItem(guid, name, location, ManaItemState.Empty, 0, max, perPoint, TimeSpan.Zero, spells);
        TimeSpan? left = perPoint > 0 ? TimeSpan.FromSeconds(mana * perPoint) : null;
        return new ManaItem(guid, name, location, ManaItemState.Active, mana, max, perPoint, left, spells);
    }

    /// <summary>"1:23:45", "12:05", or "—" when it doesn't run down.</summary>
    public static string Format(TimeSpan? t) => t is not { } v ? "—" : v.TotalHours >= 1 ? $"{(int)v.TotalHours}:{v.Minutes:00}:{v.Seconds:00}" : $"{v.Minutes}:{v.Seconds:00}";
}
