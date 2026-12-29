using AcClient.Core.World;

namespace AcClient.Core.Automation.Loot;

/// <summary>The Salvage page's settings (LifeTank's chkEnableSalvage, txtSalvageFrequency, chSalvageSortWork...).</summary>
public sealed class SalvageSettings
{
    public bool EnableSalvage { get; set; }
    public bool CombineSalvage { get; set; } = true;
    /// <summary>Salvage every <see cref="SalvagerFrequency"/> items looted (besides when the packs fill up).</summary>
    public bool SalvageFrequency { get; set; } = true;
    public int SalvagerFrequency { get; set; } = 10;
    /// <summary>Salvage every material that has a batch in one run, not just the first.</summary>
    public bool EnableMultipleSalvage { get; set; } = true;
    /// <summary>Filters that combine: bags and items of workmanship 1 up to this go in one bag; above it, one bag per workmanship.</summary>
    public int SalvageSortWork { get; set; } = 10;
    /// <summary>The tool's name.</summary>
    public string UstName { get; set; } = "Ust";
}

/// <summary>
/// The auto-salvager (LifeTank's clsSalvager): salvages, with the Ust, the items the loot module
/// kept only for their material, merging partial bags of the same material up to a full bag.
/// Only items looted by the macro are salvaged, never the rest of the pack.
/// </summary>
public sealed class SalvageModule : BotModule<SalvageSettings>, Options.IMacroCommandHandler
{
    public override string Name => "Salvage";
    public override MacroState State => MacroState.Salvage;
    public override int Priority => 45;
    public override bool Enabled => Settings.EnableSalvage || ForceSalvage;
    public override bool CanBeInterrupted => _step != Step.WaitForCompletion;

    public const int MaxUnitsPerBag = 100;
    private const int BagsMergeTolerance = 6, BagsCompletionTolerance = 6, MaxAttempts = 2;
    private const double CheckInterval = 10, SecureTime = 6;

    private enum Step { Load, WaitForCompletion, Done }

    private readonly Dictionary<uint, LootItem> _toSalvage = new();
    private readonly Dictionary<uint, int> _attempts = new();
    private List<uint> _batch = new();
    private Step _step;
    private DateTime _secureUntil, _nextCheck;
    private bool _complete;
    private BotContext _ctx = null!;

    /// <summary>Salvage at the next chance even if the counters don't call for it (LifeTank's m_bForceSalvage).</summary>
    public bool ForceSalvage { get; set; }

    /// <summary>The looted items waiting to be salvaged.</summary>
    public IReadOnlyCollection<LootItem> Pending => _toSalvage.Values;

    public string StepText => _step switch { Step.Load => "Loading salvages", Step.WaitForCompletion => "Waiting for completion", _ => "Done" };

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        if (ctx.TryModule<LootModule>() is { } loot) loot.ItemLooted += OnItemLooted;
        ctx.Host.ObjectRemoved += guid => { if (_step != Step.WaitForCompletion) { _toSalvage.Remove(guid); _attempts.Remove(guid); } };
    }

    private void OnItemLooted(LootItem item)
    {
        var loot = _ctx.Module<LootModule>();
        bool salvage = loot.Profile is not null ? loot.ProfileSalvages(item.Guid) : LootRules.ShouldSalvage(item, loot.Settings);
        if (salvage) AddToSalvage(item);
    }

    /// <summary>LifeTank's AddLootToSalvageList.</summary>
    public bool AddToSalvage(LootItem item) => _toSalvage.TryAdd(item.Guid, item);

    public void RemoveFromSalvage(uint guid) => _toSalvage.Remove(guid);

    // ------------------------------------------------------------------ a run asked for by name ("/ub autosalvage force")

    private HashSet<uint>? _only;
    private List<uint> _added = new();

    /// <summary>
    /// Starts salvaging exactly these items: no bag and no other looted item goes in with them.
    /// The caller then calls <see cref="Tick"/> until it is done, and <see cref="EndOnly"/>; this works with the macro stopped too.
    /// </summary>
    public void BeginOnly(BotContext ctx, IReadOnlyList<LootItem> items)
    {
        _added = items.Where(AddToSalvage).Select(i => i.Guid).ToList();
        _only = items.Select(i => i.Guid).ToHashSet();
        foreach (uint g in _only) _attempts.Remove(g);
        Begin(ctx);
    }

    public void EndOnly()
    {
        if (_only is null) return;
        foreach (uint g in _added) { _toSalvage.Remove(g); _attempts.Remove(g); }
        _added = new();
        _only = null;
        _step = Step.Done;
    }

    private bool InRun(LootItem item) => _only?.Contains(item.Guid) != false;

    public IEnumerable<string> CommandHelp => new[]
    {
        "salvage : salvages the looted items waiting for it now",
        "ust : lists the items waiting to be salvaged",
    };

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        switch (verb.ToLowerInvariant())
        {
            case "salvage":
                ForceSalvage = true;
                _nextCheck = default;
                reply(FindUst(ctx) is null ? "No Ust carried: nothing will be salvaged." : $"Salvaging {_toSalvage.Count} looted item(s) at the next chance.");
                return true;
            case "ust":
                reply(_toSalvage.Count == 0 ? "Nothing waits to be salvaged."
                    : "To salvage: " + string.Join(", ", _toSalvage.Values.Select(i => $"{i.Name} (w{i.Workmanship})")));
                return true;
        }
        return false;
    }

    public WorldObject? FindUst(BotContext ctx) =>
        ctx.Host.LootCarried().FirstOrDefault(o => string.Equals(o.Name, Settings.UstName, StringComparison.OrdinalIgnoreCase));

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Now < _nextCheck && !ForceSalvage) return false;
        _nextCheck = ctx.Now + TimeSpan.FromSeconds(CheckInterval);
        var loot = ctx.TryModule<LootModule>();
        bool full = loot is not null && ctx.Host.LootFreeSlots < Math.Max(1, loot.Settings.MinFreeSlots);
        bool due = Settings.SalvageFrequency && loot is not null && loot.ItemsSinceSalvage >= Settings.SalvagerFrequency;
        if (!ForceSalvage && !full && !due) return false;
        if (!ForceSalvage && loot is { Settings.BoostLootPriority: false } && ctx.Engine.Current is { State: MacroState.Combat }) return false;
        if (FindUst(ctx) is null)
        {
            if (ForceSalvage) { ctx.Log(this, "Trying to salvage, but no Ust available!", BotLogLevel.Warning); ForceSalvage = false; }
            return false;
        }
        if (MakeAllBatches(ctx).Count == 0)
        {
            if (ForceSalvage) { ctx.Log(this, "Nothing to salvage."); ForceSalvage = false; }
            return false;
        }
        return true;
    }

    public override void Begin(BotContext ctx)
    {
        _complete = false;
        _step = Step.Load;
        _secureUntil = ctx.Now + TimeSpan.FromSeconds(SecureTime);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (ctx.Now > _secureUntil)
        {
            ctx.Log(this, $"{StepText}: took too long, stopping.", BotLogLevel.Warning);
            return BotStatus.Done;
        }
        switch (_step)
        {
            case Step.Load:
            {
                if (ctx.Busy) return BotStatus.Running;
                var ust = FindUst(ctx);
                _batch = ust is null ? new() : MakeAllBatches(ctx).Where(g => _attempts.GetValueOrDefault(g) < MaxAttempts + 1).ToList();
                if (ust is null || _batch.Count == 0)
                {
                    _complete = true;
                    _step = Step.Done;
                    ctx.Log(this, "Auto-Salvaging Complete!", BotLogLevel.Action);
                    return BotStatus.Done;
                }
                foreach (uint g in _batch) _attempts[g] = _attempts.GetValueOrDefault(g) + 1;
                ctx.Log(this, "Salvaging " + string.Join(", ", _batch.Select(g => ctx.Host.Find(g)?.Name ?? $"0x{g:X8}")), BotLogLevel.Action);
                ctx.Host.LootSalvage(ust.Guid, _batch);
                ctx.Wait(TimeSpan.FromSeconds(1));
                _step = Step.WaitForCompletion;
                _secureUntil = ctx.Now + TimeSpan.FromSeconds(SecureTime);
                return BotStatus.Running;
            }
            case Step.WaitForCompletion:
            {
                _batch.RemoveAll(g => !ctx.Host.LootIsCarried(g));
                if (_batch.Count > 0) return BotStatus.Running;
                // All batch items were salvaged: next batch.
                foreach (var gone in _toSalvage.Keys.Where(g => !ctx.Host.LootIsCarried(g)).ToList()) _toSalvage.Remove(gone);
                ctx.Release();
                _step = Step.Load;
                _secureUntil = ctx.Now + TimeSpan.FromSeconds(SecureTime);
                return BotStatus.Running;
            }
            default:
                return BotStatus.Done;
        }
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        ForceSalvage = false;
        if (_complete && ctx.TryModule<LootModule>() is { } loot) loot.ItemsSinceSalvage = 0;
        _step = Step.Done;
    }

    // ------------------------------------------------------------------ batches

    /// <summary>
    /// LifeTank's MakeAllBatches: for each salvage filter, the bags and items to put in the Ust
    /// together. Combining filters take workmanship 1 to <see cref="SalvageSettings.SalvageSortWork"/>
    /// in one bag, then one workmanship at a time above it; other filters go one workmanship at a
    /// time (LifeTank mixed every workmanship for those, which made "combine" the stricter setting).
    /// </summary>
    public List<uint> MakeAllBatches(BotContext ctx)
    {
        var all = new List<uint>();
        var loot = ctx.TryModule<LootModule>();
        if (loot is null) return all;
        if (loot.Profile is { } profile) return MakeProfileBatches(ctx, loot.Settings, profile);
        foreach (var filter in loot.Settings.FiltersOf(LootFilterKind.Salvage).Where(f => f.Enabled))
        {
            int maxWork = filter.SalvageCombine ? Math.Clamp(Settings.SalvageSortWork, 1, 10) : 1;
            int minWork = 1;
            while (maxWork <= 10)
            {
                var batch = MakeSingleBatch(ctx, loot.Settings, filter.SalvageMaterial, minWork, maxWork);
                if (batch.Count > 0)
                {
                    foreach (uint g in batch) if (!all.Contains(g)) all.Add(g);
                    if (!Settings.EnableMultipleSalvage) return all;
                    break;
                }
                maxWork++;
                minWork = maxWork;
            }
        }
        return all;
    }

    /// <summary>
    /// With a VTank profile: for each material waiting to be salvaged, the first of the profile's
    /// workmanship ranges (its SalvageCombine block, e.g. "1-6, 7-8, 9, 10") that makes a batch.
    /// Partial bags of that material in the same range are topped up first.
    /// </summary>
    private List<uint> MakeProfileBatches(BotContext ctx, LootSettings lootSettings, VTank.Loot.VTankLootProfile profile)
    {
        var all = new List<uint>();
        var combine = profile.SalvageCombine ?? new VTank.Loot.VTankSalvageCombine();
        foreach (int material in _toSalvage.Values.Where(InRun).Select(i => i.Material).Where(m => m > 0).Distinct().OrderBy(m => m))
        {
            foreach (var (min, max) in combine.RangesFor(material))
            {
                var batch = MakeSingleBatch(ctx, lootSettings, material, min, max, bagWanted: _ => true);
                if (batch.Count == 0) continue;
                foreach (uint g in batch) if (!all.Contains(g)) all.Add(g);
                if (!Settings.EnableMultipleSalvage) return all;
                break;
            }
        }
        return all;
    }

    /// <summary>LifeTank's MakeSingleBatch: partial bags of one material (fullest first), topped up with looted items (best workmanship first).</summary>
    public List<uint> MakeSingleBatch(BotContext ctx, LootSettings lootSettings, int material, int minWork, int maxWork, Func<LootItem, bool>? bagWanted = null)
    {
        var carried = ctx.Host.LootCarried();
        var batch = new List<LootItem>();
        int total = 0, bags = 0;

        var partials = carried
            .Select(o => new LootItem(o, ctx.Host.LootAppraisal(o.Guid)))
            .Where(b => _only is null && Settings.CombineSalvage && b.IsSalvageBag && b.Material == material && b.Units < MaxUnitsPerBag
                        && b.Workmanship >= minWork && b.Workmanship <= maxWork
                        && _attempts.GetValueOrDefault(b.Guid) <= MaxAttempts
                        && b.Object.Details.CurrentWieldedLocation == World.Inventory.EquipMask.None
                        && (bagWanted?.Invoke(b) ?? lootSettings.FiltersOf(LootFilterKind.Salvage).Any(f => f.Enabled && f.SalvageMaterial == material && b.Workmanship >= f.MinWork)))
            .OrderByDescending(b => b.Units)
            .ToList();
        foreach (var bag in partials)
        {
            if (bags == 0) { batch.Add(bag); total = bag.Units; bags = 1; continue; }
            if (total >= MaxUnitsPerBag) break;
            if (total + bag.Units <= MaxUnitsPerBag + BagsMergeTolerance) { batch.Add(bag); total += bag.Units; bags++; }
        }

        if (total < MaxUnitsPerBag)
        {
            var items = _toSalvage.Values
                .Where(i => InRun(i) && i.Material == material && i.Workmanship >= minWork && i.Workmanship <= maxWork && ctx.Host.LootIsCarried(i.Guid))
                .OrderByDescending(i => i.Workmanship)
                .ToList();
            for (int n = 0; n < items.Count && total < MaxUnitsPerBag; n++)
            {
                var item = items[n];
                bool fits = total + item.Workmanship <= MaxUnitsPerBag + BagsCompletionTolerance || (total >= 96 && item.Workmanship >= 8);
                // A lone bag that nothing fits with: salvage the items on their own instead.
                if (!fits && batch.Count == 1 && bags == 1 && n == items.Count - 1)
                {
                    batch.Clear(); bags = 0; total = 0;
                    fits = true;
                }
                if (_attempts.GetValueOrDefault(item.Guid) > MaxAttempts) fits = false;
                if (fits) { batch.Add(item); total += item.Workmanship; }
            }
        }

        bool valid = bags > 0 ? batch.Count >= 2 : batch.Count >= 1;
        return valid ? batch.Select(b => b.Guid).ToList() : new List<uint>();
    }
}
