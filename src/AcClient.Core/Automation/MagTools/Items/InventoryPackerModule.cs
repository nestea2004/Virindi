using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.Messages;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Items;

public sealed class InventoryPackerSettings
{
    /// <summary>Where "&lt;character&gt;.AutoPack.utl" (or "Default.AutoPack.utl") is looked for.</summary>
    public string Folder { get; set; } = ItemProfiles.DefaultFolder;
}

/// <summary>
/// Tidies the packs (after Mag-Tools by Mag-nus). First it joins part stacks of the same thing
/// lying in the same pack; then, by "&lt;character&gt;.AutoPack.utl" (else "Default.AutoPack.utl"),
/// it moves items into packs: a Keep Up To rule's number names the packs in order of choice, a
/// digit each, 0 the main pack and 1..7 the side packs from the top (Keep Up To 31: pack 3, else
/// pack 1). An item already in one of its packs stays; else it goes to the first with room.
/// Started by <see cref="Start"/> ("/mt autopack", the Tools page) or a line containing
/// "&lt;character name&gt; autopack" that isn't speech. "Stack only" skips the moving.
/// </summary>
public sealed class InventoryPackerModule : MagToolsFeature<InventoryPackerSettings>
{
    public override string Name => "MagTools.InventoryPacker";

    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(0.3);
    /// <summary>An item that hasn't moved after this long is left alone.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan AppraiseWait = TimeSpan.FromSeconds(6);

    private readonly ProfileFile _profile = new();
    private readonly HashSet<uint> _skipped = new();
    private BotContext? _ctx;
    private bool _stackOnly;
    private bool _appraised;
    private DateTime _appraiseUntil;
    private DateTime _next;
    private uint _working;
    private DateTime _workingSince;

    public bool Running { get; private set; }
    public string Status { get; private set; } = "";

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        MagToolsOptions.For(ctx).AddCommand("autopack", "pack items by <character>.AutoPack.utl (or Default.AutoPack.utl)",
            (c, args, reply) => reply(Start(c, stackOnly: args.Count > 0 && args[0].Equals("stack", StringComparison.OrdinalIgnoreCase))
                ? "Autopack started." : "Autopack can't start (no profile, or already packing)."));
        ctx.Host.Chat += line =>
        {
            if (line.Type is ChatMessageType.Speech or ChatMessageType.Emote) return;
            string? me = ctx.Host.Player?.Name;
            if (!string.IsNullOrEmpty(me) && line.Text.Contains(me + " autopack", StringComparison.OrdinalIgnoreCase)) Start(ctx);
        };
    }

    /// <summary>Starts packing; false (with <see cref="Status"/> saying why) when there is no AutoPack profile.</summary>
    public bool Start(BotContext ctx, bool stackOnly = false)
    {
        if (Running) return true;
        _stackOnly = stackOnly;
        if (!stackOnly)
        {
            string me = ctx.Host.Player?.Name ?? "";
            string own = ItemProfiles.FileFor(Settings.Folder, me + ".AutoPack"), shared = ItemProfiles.FileFor(Settings.Folder, "Default.AutoPack");
            if (_profile.For(File.Exists(own) ? own : shared) is null)
            {
                Status = $"No {Path.GetFileName(own)} or {Path.GetFileName(shared)} in {Settings.Folder}";
                ctx.Host.Notify("[Mag-Tools] Auto pack: " + Status);
                return false;
            }
        }
        Running = true;
        _appraised = false;
        _skipped.Clear();
        _working = 0;
        Status = stackOnly ? "Stacking" : "Packing by " + Path.GetFileName(_profile.Path);
        ctx.Log(this, Status);
        return true;
    }

    public void Stop(BotContext ctx, string why)
    {
        if (!Running) return;
        Running = false;
        Status = why;
        ctx.Host.Notify("[Mag-Tools] Auto pack: " + why);
    }

    public override void Background(BotContext ctx)
    {
        if (!Running || ctx.Now < _next || ctx.Busy) return;
        var vt = _stackOnly ? null : _profile.For(_profile.Path);
        if (!_stackOnly && vt is null) { Stop(ctx, "profile went away"); return; }
        if (vt is not null) ItemProfiles.Prepare(ctx.Host, vt);
        if (vt is not null && !_appraised)
        {
            _appraised = true;
            _appraiseUntil = ctx.Now + AppraiseWait;
            foreach (var o in ItemProfiles.LooseItems(ctx.Host).Where(o => vt.Decide(ItemProfiles.Item(ctx.Host, o)).NeedsAppraisal)) ctx.Host.Appraise(o.Guid);
        }
        if (StackStep(ctx)) { _next = ctx.Now + Spacing; return; }
        if (vt is not null)
        {
            var step = PackStep(ctx, vt, final: ctx.Now >= _appraiseUntil);
            if (step != PackResult.Done) { _next = ctx.Now + Spacing; return; }
        }
        Stop(ctx, "completed");
    }

    /// <summary>Joins one part stack onto another of the same name in the same pack; false when there is none.</summary>
    public bool StackStep(BotContext ctx)
    {
        var items = ItemProfiles.LooseItems(ctx.Host).Where(o => !_skipped.Contains(o.Guid) && o.Details.IsStackable).ToList();
        foreach (var item in items)
        {
            int max = item.Details.MaxStackSize ?? 1;
            if (ItemProfiles.Count(item) >= max) continue;
            var other = items.FirstOrDefault(o => o.Guid != item.Guid && o.Name == item.Name && o.ContainerId == item.ContainerId && ItemProfiles.Count(o) < max);
            if (other is null) continue;
            if (!Working(ctx, item)) continue;
            ctx.Host.ItemsMerge(item.Guid, other.Guid, ItemProfiles.Count(item));
            return true;
        }
        return false;
    }

    public enum PackResult { Moved, Waiting, Done }

    /// <summary>Moves one item towards its pack; Waiting while appraisals are outstanding.</summary>
    public PackResult PackStep(BotContext ctx, VTankLootEvaluator vt, bool final)
    {
        var packs = ItemToolsHostInfo.Packs(ctx.Host);
        bool waiting = false;
        foreach (var item in ItemProfiles.LooseItems(ctx.Host))
        {
            if (_skipped.Contains(item.Guid)) continue;
            var rule = FirstMatch(vt, ItemProfiles.Item(ctx.Host, item), final, out bool needs);
            if (needs) { waiting = true; continue; }
            if (rule is not { Action: VTankLootAction.KeepUpTo }) continue;
            var wanted = PackNumbers(rule.KeepCount).Where(n => n < packs.Count).Select(n => packs[n]).ToList();
            if (wanted.Count == 0) continue;
            foreach (uint pack in wanted)
            {
                if (item.ContainerId == pack) break; // already in an acceptable pack, earlier ones being full
                if (ctx.Host.ItemsFreeSlots(pack) <= 0) continue;
                if (!Working(ctx, item)) break;
                ctx.Host.MoveItem(item.Guid, pack);
                ctx.Log(this, $"{item.Name} to pack {packs.ToList().IndexOf(pack)}", BotLogLevel.Action);
                return PackResult.Moved;
            }
        }
        return waiting ? PackResult.Waiting : PackResult.Done;
    }

    /// <summary>The first enabled rule that matches, without Keep Up To's count (here the number names packs).</summary>
    private static VTankLootRule? FirstMatch(VTankLootEvaluator vt, Loot.LootItem item, bool final, out bool needsAppraisal)
    {
        needsAppraisal = false;
        foreach (var rule in vt.Profile.Rules)
        {
            if (rule.Disabled) continue;
            switch (vt.Match(rule, item, final))
            {
                case VTankMatch.Yes: return rule;
                case VTankMatch.NeedsAppraisal: needsAppraisal = true; return null;
            }
        }
        return null;
    }

    /// <summary>"31" → packs 3 then 1.</summary>
    public static IReadOnlyList<int> PackNumbers(int keepCount) =>
        keepCount < 0 ? Array.Empty<int>() : keepCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(c => c - '0').ToList();

    /// <summary>Tracks how long one item has been worked on; false (and the item skipped) after <see cref="GiveUpAfter"/>.</summary>
    private bool Working(BotContext ctx, WorldObject item)
    {
        if (_working != item.Guid) { _working = item.Guid; _workingSince = ctx.Now; return true; }
        if (ctx.Now - _workingSince <= GiveUpAfter) return true;
        _skipped.Add(item.Guid);
        ctx.Log(this, $"{item.Name} won't move: leaving it", BotLogLevel.Warning);
        return false;
    }
}
