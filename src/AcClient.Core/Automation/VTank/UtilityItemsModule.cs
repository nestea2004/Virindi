using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Expressions;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.VTank;

public sealed class UtilityItemsSettings
{
    /// <summary>UtilityBelt's folder, with its "itemgiver" and "autovendor" profiles.</summary>
    public string Folder { get; set; } = UtilityProfiles.DefaultFolder;
}

/// <summary>
/// The item commands metas know from UtilityBelt, written anew after how it behaves:
/// "/ub autosalvage [force]" (salvage what the loot profile marks Salvage), "/ub ig[p] profile to
/// someone" (hand over what a profile keeps) and "/ub autovendor [file]" (sell and buy by a profile at
/// the open vendor). Each runs only when asked for, one at a time, with or without the macro running,
/// and never touches anything <see cref="UtilityProfiles.WhyKeep"/> holds back.
/// </summary>
public sealed class UtilityItemsModule : BotModule<UtilityItemsSettings>
{
    public override string Name => "UtilityItems";
    public override MacroState State => _job?.Kind == Kind.Salvage ? MacroState.Salvage : MacroState.Loot;
    /// <summary>Above navigation even when boosted (walking off would end it), below healing and buffs.</summary>
    public override int Priority => 57;
    public override bool RunsWhenStopped => true;
    public override bool WantsControl(BotContext ctx) => Pending;

    public const double GiveRange = 15;
    public const int MaxFailures = 3;
    public static readonly TimeSpan IdentifyLimit = TimeSpan.FromSeconds(90), IdentifyWait = TimeSpan.FromSeconds(2),
        GiveWait = TimeSpan.FromSeconds(1.5), Stalled = TimeSpan.FromSeconds(10), SellWait = TimeSpan.FromSeconds(5),
        SalvageLimit = TimeSpan.FromMinutes(5);

    private enum Kind { Salvage, Give, Vendor }
    private enum Stage { Identify, Act, Wait }
    private sealed record Gift(uint Item, string Name, int Amount);

    private sealed class Job(Kind kind, string order, uint owner, bool running, DateTime now)
    {
        public Kind Kind => kind;
        public string Order => order;
        public uint Owner => owner;
        public bool Running => running;
        public Stage Stage;
        public DateTime Started = now, LastStep = now, Progress = now, StageStarted = now, Sent;
        public int Tries, Failures, Unidentified, Done;
        public Queue<uint>? ToIdentify;
        public VTankLootEvaluator? Evaluator;
        public string Profile = "", Target = "";
        public uint TargetGuid;
        public bool Force;
        public Queue<Gift> Gifts = new();
        public int Stack;
        public List<uint> Items = new();

        /// <summary>Time spent while something else had control doesn't count against the time limits.</summary>
        public void Shift(TimeSpan gap) { Progress += gap; StageStarted += gap; Sent += gap; }
    }

    private Job? _job;
    private string _lastSaid = "";
    private DateTime _lastSaidAt;

    public bool Pending => _job is not null;
    public string Status { get; private set; } = "";

    public override void Attach(BotContext ctx)
    {
        ctx.Engine.Loaded += () => Drop(ctx);
        ctx.Engine.StateChanged += () =>
        {
            if (_job is { } job && (ctx.Engine.Paused || (job.Running && !ctx.Engine.Running))) Finish(ctx, "Stopped.", failed: true);
        };
    }

    // ------------------------------------------------------------------ commands

    public void Command(BotContext ctx, string verb, string rest)
    {
        rest = rest.Trim();
        var kind = verb switch { "autosalvage" => Kind.Salvage, "autovendor" => Kind.Vendor, _ => Kind.Give };
        if (rest.ToLowerInvariant() is "stop" or "cancel" or "abort" or "quit")
        {
            if (_job?.Kind == kind) Finish(ctx, "Stopped.", failed: true);
            return;
        }
        string order = $"{verb} {rest}";
        if (_job is { } busy)
        {
            // A meta rule may fire again and again while its first order is still under way.
            if (!busy.Order.Equals(order, StringComparison.OrdinalIgnoreCase)) Tell(ctx, $"{Title(busy.Kind)} is still running. Stop it first.", BotLogLevel.Warning);
            return;
        }
        if (ctx.Host.PlayerGuid is not { } me) { Tell(ctx, "Log in first.", BotLogLevel.Warning); return; }
        if (ctx.Engine.Paused) { Tell(ctx, "Resume LifeTank first.", BotLogLevel.Warning); return; }
        var job = new Job(kind, order, me, ctx.Engine.Running, ctx.Now);
        try
        {
            switch (kind)
            {
                case Kind.Salvage: PrepareSalvage(ctx, job, rest); break;
                case Kind.Give: PrepareGive(ctx, job, rest, partial: verb == "igp"); break;
                default: PrepareVendor(ctx, job, rest); break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            Tell(ctx, $"{Title(kind)}: {e.Message}", BotLogLevel.Warning);
            return;
        }
        _job = job;
    }

    private void PrepareSalvage(BotContext ctx, Job job, string rest)
    {
        job.Force = rest.Equals("force", StringComparison.OrdinalIgnoreCase);
        if (rest.Length > 0 && !job.Force) throw new FormatException("use /ub autosalvage, or /ub autosalvage force to do it.");
        if (ctx.TryModule<LootModule>() is not { } loot || ctx.TryModule<SalvageModule>() is not { } salvage) throw new FormatException("the loot modules aren't loaded.");
        CheckNothingOpen(ctx);
        if (job.Force && salvage.FindUst(ctx) is null) throw new FormatException("no Ust in the pack, can't salvage.");
        if (loot.Settings.UseVTankProfile)
            job.Evaluator = UtilityProfiles.For(ctx.Host, loot.Profile ?? throw new FormatException("the loot profile couldn't be read."));
        Tell(ctx, "AutoSalvage started.");
    }

    private static void CheckNothingOpen(BotContext ctx)
    {
        if (ctx.Host.ItemsVendor is not null) throw new FormatException("close the vendor first.");
        if (ctx.Host.ItemsOpenGroundContainers.Count > 0) throw new FormatException("close the open container first.");
    }

    private void PrepareGive(BotContext ctx, Job job, string rest, bool partial)
    {
        int at = rest.LastIndexOf(" to ", StringComparison.OrdinalIgnoreCase);
        string profile = at > 0 ? rest[..at].Trim().Trim('"') : "", target = at > 0 ? rest[(at + 4)..].Trim() : "";
        if (profile.Length == 0 || target.Length == 0) throw new FormatException("use /ub ig[p] <profile> to <someone>.");
        string path = UtilityProfiles.Find(ctx.Host, Settings.Folder, "itemgiver", [profile], ctx.TryModule<MetaModule>()?.Settings.Folder)
            ?? throw new FormatException($"no profile named {profile} in UtilityBelt's itemgiver folder or VirindiTank's folder.");
        job.Evaluator = UtilityProfiles.Load(ctx.Host, path);
        job.Profile = profile;

        if (Here(ctx) is not { } here) throw new FormatException("position unknown.");
        var near = ctx.Host.Objects.Where(o => o.Guid != job.Owner && InReach(here, o)
            && MetaObjectClass.Of(o) is MetaObjectClass.Npc or MetaObjectClass.Player or MetaObjectClass.Vendor).ToList();
        var who = near.Where(o => o.Name.Equals(target, StringComparison.OrdinalIgnoreCase)).MinBy(o => NavGeometry.Distance2D(here, o.Position!.Value))
            ?? (partial ? near.Where(o => o.Name.Contains(target, StringComparison.OrdinalIgnoreCase)).MinBy(o => NavGeometry.Distance2D(here, o.Position!.Value)) : null)
            ?? throw new FormatException($"no one named {target} within {GiveRange:0} m.");
        job.TargetGuid = who.Guid;
        job.Target = who.Name;
        Tell(ctx, $"ItemGiver started: {profile} to {who.Name}.");
    }

    private void PrepareVendor(BotContext ctx, Job job, string rest)
    {
        if (ctx.Host.ItemsVendor is not { } shop) throw new FormatException("no vendor open.");
        string vendor = ctx.Host.Find(shop.Guid)?.Name ?? "", file = rest.Trim('"');
        string own = UtilityProfiles.FileName(vendor);
        string[] names = file.Length > 0 ? [file] : own.Length > 0 ? [own, "default"] : ["default"];
        string path = UtilityProfiles.Find(ctx.Host, Settings.Folder, "autovendor", names)
            ?? throw new FormatException(file.Length > 0 ? $"no profile named {file} in UtilityBelt's autovendor folder."
                : $"no profile for {vendor} (nor default.utl) in UtilityBelt's autovendor folder.");
        job.Evaluator = UtilityProfiles.Load(ctx.Host, path);
        job.Profile = Path.GetFileName(path);
        job.TargetGuid = shop.Guid;
        job.Target = vendor;
        Tell(ctx, $"AutoVendor started: {vendor}, by {job.Profile}.");
    }

    // ------------------------------------------------------------------ running

    public override void Background(BotContext ctx)
    {
        if (_job is not { } job) return;
        if (ctx.Host.PlayerGuid != job.Owner) Drop(ctx);
        else if (!ctx.Engine.Running) Tick(ctx);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_job is not { } job) return BotStatus.Done;
        var gap = ctx.Now - job.LastStep;
        if (gap > TimeSpan.FromSeconds(1)) job.Shift(gap);
        job.LastStep = ctx.Now;
        if (ctx.Host.NavTeleporting) return Finish(ctx, "Stopped: teleporting.", failed: true);
        // The salvager keeps its own time while its action is awaited.
        if (ctx.Busy && !(job.Kind == Kind.Salvage && job.Stage == Stage.Wait)) return BotStatus.Running;
        try
        {
            if (job.Stage == Stage.Identify)
            {
                if (job.Kind == Kind.Salvage) CheckNothingOpen(ctx);
                if (!Identify(ctx, job)) return BotStatus.Running;
                job.Stage = Stage.Act;
                job.StageStarted = job.Progress = ctx.Now;
                if (job.Kind == Kind.Give) PlanGifts(ctx, job);
            }
            return job.Kind switch
            {
                Kind.Salvage => StepSalvage(ctx, job),
                Kind.Give => StepGive(ctx, job),
                _ => StepVendor(ctx, job),
            };
        }
        catch (FormatException e) { return Finish(ctx, "Stopped: " + e.Message, failed: true); }
    }

    /// <summary>
    /// Appraises, one at a time, the items that matter and aren't known yet: those a rule may want, as
    /// what makes an item worth keeping (a tinker, an inscription) only shows in its appraisal.
    /// </summary>
    private bool Identify(BotContext ctx, Job job)
    {
        job.ToIdentify ??= new(Candidates(ctx, job).Where(i => i.Appraisal is not { Success: true }).Select(i => i.Guid));
        while (job.ToIdentify.TryPeek(out uint item))
        {
            if (ctx.Now - job.StageStarted > IdentifyLimit)
            {
                job.Unidentified += job.ToIdentify.Count;
                job.ToIdentify.Clear();
                break;
            }
            bool known = ctx.Host.LootAppraisal(item) is { Success: true };
            if (!known && ctx.Host.LootIsCarried(item))
            {
                if (job.Tries > 0 && ctx.Now - job.Sent < IdentifyWait) return false;
                if (job.Tries < 2)
                {
                    job.Tries++;
                    job.Sent = ctx.Now;
                    ctx.Host.Appraise(item);
                    return false;
                }
                job.Unidentified++;
            }
            job.ToIdentify.Dequeue();
            job.Tries = 0;
        }
        return true;
    }

    /// <summary>The loose items this job could be about, before they are all identified.</summary>
    private static IEnumerable<LootItem> Candidates(BotContext ctx, Job job)
    {
        var items = ItemProfiles.LooseItems(ctx.Host).Select(o => ItemProfiles.Item(ctx.Host, o));
        if (job.Kind == Kind.Salvage) items = items.Where(i => i.Material > 0 && !i.IsSalvageBag);
        else if (job.Kind == Kind.Vendor) items = ctx.Host.ItemsVendor is { } shop ? items.Where(i => shop.Buys(i.Object)) : [];
        if (job.Evaluator is not { } vt) return items;
        return items.Where(i => UtilityProfiles.FirstRule(vt, i) is var (rule, known) && (!known || rule is not null && Wants(job.Kind, rule)));
    }

    private static bool Wants(Kind kind, VTankLootRule rule) => kind switch
    {
        Kind.Salvage => rule.Action == VTankLootAction.Salvage,
        Kind.Vendor => rule.Action == VTankLootAction.Sell,
        _ => rule.Action is VTankLootAction.Keep or VTankLootAction.KeepUpTo,
    };

    // ------------------------------------------------------------------ autosalvage

    private BotStatus StepSalvage(BotContext ctx, Job job)
    {
        var salvage = ctx.Module<SalvageModule>();
        if (job.Stage == Stage.Act)
        {
            CheckNothingOpen(ctx);
            var loot = ctx.Module<LootModule>();
            var items = Candidates(ctx, job).Where(i => i.Workmanship > 0 && UtilityProfiles.WhyKeep(ctx.Host, i) is null
                && (job.Evaluator is not null || LootRules.ShouldSalvage(i, loot.Settings))).ToList();
            if (!job.Force)
            {
                Tell(ctx, items.Count == 0 ? "Nothing to salvage." : $"Would salvage {items.Count}: " + string.Join(", ", items.Select(i => i.Name)));
                return Finish(ctx, "complete." + Unidentified(job));
            }
            if (items.Count == 0) return Finish(ctx, "complete. Nothing to salvage." + Unidentified(job));
            job.Items = items.Select(i => i.Guid).ToList();
            salvage.BeginOnly(ctx, items);
            job.Stage = Stage.Wait;
        }
        if (ctx.Now - job.StageStarted > SalvageLimit) return Finish(ctx, "Stopped: it took too long.", failed: true);
        if (salvage.Tick(ctx) == BotStatus.Running) return BotStatus.Running;
        int left = job.Items.Count(ctx.Host.LootIsCarried);
        return Finish(ctx, $"complete. Salvaged {job.Items.Count - left} item(s)" + (left > 0 ? $", {left} left over." : ".") + Unidentified(job));
    }

    private static string Unidentified(Job job) => job.Unidentified == 0 ? "" : $" {job.Unidentified} couldn't be identified and stay.";

    // ------------------------------------------------------------------ item giver

    private void PlanGifts(BotContext ctx, Job job)
    {
        var vt = job.Evaluator!;
        bool npc = ctx.Host.Find(job.TargetGuid) is { } who && MetaObjectClass.Of(who) != MetaObjectClass.Player;
        var held = new Dictionary<string, int>();
        var left = new Dictionary<VTankLootRule, int>();
        var chosen = new List<(LootItem Item, VTankLootRule Rule)>();
        foreach (var item in ItemProfiles.LooseItems(ctx.Host).Select(o => ItemProfiles.Item(ctx.Host, o)))
            if (UtilityProfiles.FirstRule(vt, item) is (VTankLootRule rule, true) && Wants(Kind.Give, rule)) chosen.Add((item, rule));
        foreach (var group in chosen.Where(c => c.Rule.Action == VTankLootAction.KeepUpTo).GroupBy(c => c.Rule))
        {
            // A count gives that many; a negative one keeps that many and gives the rest.
            int total = group.Sum(c => ItemProfiles.Count(c.Item.Object)), count = group.Key.KeepCount;
            left[group.Key] = count >= 0 ? count : (int)Math.Max(0L, total + (long)count);
        }
        foreach (var (item, rule) in chosen)
        {
            int amount = Math.Min(ItemProfiles.Count(item.Object), left.GetValueOrDefault(rule, int.MaxValue));
            if (amount <= 0) continue;
            if (UtilityProfiles.WhyKeep(ctx.Host, item, npc) is { } why) { held[why] = held.GetValueOrDefault(why) + 1; continue; }
            if (left.ContainsKey(rule)) left[rule] -= amount;
            job.Gifts.Enqueue(new(item.Guid, item.Name, amount));
        }
        if (held.Count > 0) Tell(ctx, "ItemGiver keeps back: " + string.Join(", ", held.Select(h => $"{h.Value} {h.Key}")) + ".");
    }

    private BotStatus StepGive(BotContext ctx, Job job)
    {
        while (job.Gifts.TryPeek(out var gift))
        {
            int now = ctx.Host.LootIsCarried(gift.Item) && ctx.Host.Find(gift.Item) is { } item ? ItemProfiles.Count(item) : 0;
            if (job.Tries > 0)
            {
                if (now < job.Stack)
                {
                    job.Done += Math.Min(gift.Amount, job.Stack - now);
                    job.Failures = 0;
                    job.Progress = ctx.Now;
                }
                else if (ctx.Now - job.Sent < GiveWait) return BotStatus.Running;
                else if (++job.Failures >= MaxFailures || ctx.Now - job.Progress > Stalled)
                    return Finish(ctx, $"stopped: {job.Target} doesn't take {gift.Name}. Gave {job.Done} item(s).", failed: true);
            }
            if (now == 0 || (job.Tries > 0 && now < job.Stack))
            {
                job.Gifts.Dequeue();
                job.Tries = 0;
                continue;
            }
            if (ctx.Host.Find(gift.Item) is not { } still || ItemProfiles.IsWorn(ctx.Host, still)) { job.Gifts.Dequeue(); job.Tries = 0; continue; }
            if (ctx.Host.Find(job.TargetGuid) is not { } who || Here(ctx) is not { } here || !InReach(here, who))
                return Finish(ctx, $"stopped: {job.Target} is out of reach. Gave {job.Done} item(s).", failed: true);
            job.Tries++;
            job.Stack = now;
            job.Sent = ctx.Now;
            ctx.Host.Give(job.TargetGuid, gift.Item, Math.Min(gift.Amount, now));
            return BotStatus.Running;
        }
        return Finish(ctx, $"finished: {job.Profile} to {job.Target}. took {(ctx.Now - job.Started).TotalSeconds:0} s to give {job.Done} item(s)." + Unidentified(job));
    }

    private static Position? Here(BotContext ctx) => ctx.Host.NavPosition ?? ctx.Host.Player?.Position;

    private static bool InReach(Position here, WorldObject o) =>
        o.IsInWorld && o.Position is { } p && NavGeometry.Distance2D(here, p) <= GiveRange;

    // ------------------------------------------------------------------ autovendor

    private BotStatus StepVendor(BotContext ctx, Job job)
    {
        if (ctx.Host.ItemsVendor is not { } shop || shop.Guid != job.TargetGuid) return Finish(ctx, "stopped: the vendor closed.", failed: true);
        var vt = job.Evaluator!;
        if (job.Stage == Stage.Act)
        {
            var sells = AutoBuySellModule.SellList(ctx.Host, vt, shop)
                .Where(s => ctx.Host.Find(s.Item) is { } o && ItemProfiles.Item(ctx.Host, o) is var item
                    && UtilityProfiles.FirstRule(vt, item) is ({ Action: VTankLootAction.Sell }, true) && UtilityProfiles.WhyKeep(ctx.Host, item) is null).ToList();
            job.Stage = Stage.Wait;
            job.Sent = ctx.Now;
            if (sells.Count > 0)
            {
                job.Items = sells.Select(s => s.Item).ToList();
                ctx.Host.ItemsVendorSell(shop.Guid, sells);
                return BotStatus.Running;
            }
        }
        int left = job.Items.Count(ctx.Host.LootIsCarried);
        if (left > 0 && ctx.Now - job.Sent < SellWait) return BotStatus.Running;
        // A moment for the coins and the shop's new list, so what is bought can be paid for.
        if (job.Items.Count > 0 && ctx.Now - job.Sent < TimeSpan.FromSeconds(1)) return BotStatus.Running;
        if (left > 0) Tell(ctx, $"AutoVendor: {left} item(s) weren't sold.", BotLogLevel.Warning);

        var buys = Affordable(ctx, shop, AutoBuySellModule.BuyList(ctx.Host, vt, shop));
        if (buys.Count > 0) ctx.Host.ItemsVendorBuy(shop.Guid, buys);
        return Finish(ctx, $"finished: {job.Target}. Sold {job.Items.Count - left}, bought "
            + (buys.Count == 0 ? "nothing." : string.Join(", ", buys.Select(b => $"{b.Amount} {shop.Items.First(i => i.Item.Guid == b.Item).Item.Name}")) + ".") + Unidentified(job));
    }

    /// <summary>What the money and the stock allow, in order: the server refuses a whole purchase that costs too much.</summary>
    private static List<(uint Amount, uint Item)> Affordable(BotContext ctx, VendorInfo shop, List<(uint Amount, uint Item)> wanted)
    {
        long money = shop.UsesAlternateCurrency ? shop.CurrencyAmount : CarriedItems.Pyreals(ctx.Host.LootCarried());
        var buys = new List<(uint, uint)>();
        foreach (var (amount, guid) in wanted)
        {
            var offer = shop.Items.First(i => i.Item.Guid == guid);
            // Trade notes cost 1.15 of their value whatever the shop's rate.
            double rate = (offer.Item.Type & ItemType.PromissoryNote) != 0 ? Math.Max(1.15, shop.SellRate) : shop.SellRate;
            double each = VendorInfo.UnitValue(offer.Item) * rate;
            long n = offer.Stock < 0 ? amount : Math.Min(amount, offer.Stock);
            if (each > 0) n = Math.Min(n, (long)(money / each));
            if (n <= 0) continue;
            money -= (long)Math.Ceiling(each * n);
            buys.Add(((uint)n, guid));
        }
        return buys;
    }

    // ------------------------------------------------------------------ ending and telling

    private static string Title(Kind kind) => kind switch { Kind.Salvage => "AutoSalvage", Kind.Give => "ItemGiver", _ => "AutoVendor" };

    private BotStatus Finish(BotContext ctx, string text, bool failed = false)
    {
        if (_job is { } job)
        {
            Drop(ctx);
            Tell(ctx, $"{Title(job.Kind)} {text}", failed ? BotLogLevel.Warning : BotLogLevel.Action);
        }
        return failed ? BotStatus.Failed : BotStatus.Done;
    }

    private void Drop(BotContext ctx)
    {
        if (_job is { Kind: Kind.Salvage }) ctx.TryModule<SalvageModule>()?.EndOnly();
        _job = null;
    }

    /// <summary>To the log and the player's chat window; the same line from a meta rule that keeps firing is told once in a while.</summary>
    private void Tell(BotContext ctx, string text, BotLogLevel level = BotLogLevel.Action)
    {
        Status = text;
        if (text == _lastSaid && ctx.Now - _lastSaidAt < TimeSpan.FromSeconds(30)) return;
        _lastSaid = text;
        _lastSaidAt = ctx.Now;
        ctx.Log(this, text, level);
        ctx.Host.Notify("[UB] " + text);
    }
}
