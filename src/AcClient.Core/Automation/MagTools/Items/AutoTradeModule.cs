using System.Text.RegularExpressions;
using AcClient.Core.Automation.VTank.Loot;

namespace AcClient.Core.Automation.MagTools.Items;

public sealed class AutoTradeSettings
{
    /// <summary>Accept a trade once the partner accepts, when the partner is on <see cref="Whitelist"/>.</summary>
    public bool AutoAccept { get; set; }
    /// <summary>Names (regular expressions, case ignored) whose trades are accepted.</summary>
    public List<string> Whitelist { get; set; } = new();
    /// <summary>On opening a trade, add what "&lt;partner&gt;.utl" keeps.</summary>
    public bool AutoAdd { get; set; }
    public string Folder { get; set; } = ItemProfiles.DefaultFolder;
}

/// <summary>
/// Trades on their own (after Mag-Tools by Mag-nus). Auto accept: when someone whose name
/// matches the whitelist accepts, we accept too. Auto add: opening a trade with "Mule" reads
/// "Mule.utl" and puts every carried, unworn item it marks Keep in the window, one at a time,
/// appraising first the items the profile can't judge yet.
/// </summary>
public sealed class AutoTradeModule : MagToolsFeature<AutoTradeSettings>
{
    public override string Name => "MagTools.AutoTrade";

    public static readonly TimeSpan AcceptSpacing = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan AddSpacing = TimeSpan.FromSeconds(0.3);
    /// <summary>How long to wait for appraisals before adding what is known.</summary>
    public static readonly TimeSpan AppraiseWait = TimeSpan.FromSeconds(6);

    private readonly ProfileFile _profile = new();
    private readonly HashSet<uint> _added = new();
    private DateTime _lastAccept;
    private DateTime _nextAdd;
    private DateTime _appraiseUntil;
    private bool _appraised;

    /// <summary>The character we are trading with, or 0.</summary>
    public uint Partner { get; private set; }
    public bool Adding { get; private set; }
    public string Status { get; private set; } = "";

    public override void Attach(BotContext ctx) => ctx.Host.ItemsTrade += e => OnTrade(ctx, e);

    private void OnTrade(BotContext ctx, TradeEvent e)
    {
        uint? me = ctx.Host.PlayerGuid;
        switch (e.Kind)
        {
            case TradeEventKind.Registered:
                // Who and Item carry the initiator and the partner: whichever isn't us.
                Partner = e.Who == me ? e.Item : e.Who;
                if (Settings.AutoAdd && Partner != 0) BeginAdding(ctx);
                break;
            case TradeEventKind.Opened when Partner == 0 && e.Who != me:
                Partner = e.Who;
                if (Settings.AutoAdd) BeginAdding(ctx);
                break;
            case TradeEventKind.Accepted when e.Who != 0 && e.Who != me:
                if (Settings.AutoAccept && ctx.Now - _lastAccept >= AcceptSpacing && ctx.Host.Find(e.Who) is { } who && OnWhitelist(who.Name))
                {
                    _lastAccept = ctx.Now;
                    ctx.Host.ItemsTradeAccept(e.Who);
                    ctx.Log(this, $"{who.Name} accepted: accepting", BotLogLevel.Action);
                }
                break;
            case TradeEventKind.Closed:
                Partner = 0;
                Adding = false;
                break;
        }
    }

    public bool OnWhitelist(string name) =>
        Settings.Whitelist.Any(p =>
        {
            try { return p.Trim() != "" && Regex.IsMatch(name, p, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)); }
            catch (ArgumentException) { return false; }
        });

    private void BeginAdding(BotContext ctx)
    {
        string name = ctx.Host.Find(Partner)?.Name ?? "";
        if (name == "" || _profile.For(ItemProfiles.FileFor(Settings.Folder, name)) is null) { Status = _profile.Error ?? ""; return; }
        Adding = true;
        _appraised = false;
        _added.Clear();
        Status = $"Adding items for {name} ({Path.GetFileName(_profile.Path)})";
        ctx.Log(this, Status);
    }

    public override void Background(BotContext ctx)
    {
        if (!Adding || ctx.Now < _nextAdd || ctx.Busy) return;
        if (_profile.For(_profile.Path) is not { } vt) { Adding = false; return; }
        ItemProfiles.Prepare(ctx.Host, vt);
        var items = ItemProfiles.LooseItems(ctx.Host).Where(o => !_added.Contains(o.Guid)).ToList();
        if (!_appraised)
        {
            _appraised = true;
            _appraiseUntil = ctx.Now + AppraiseWait;
            foreach (var o in items.Where(o => vt.Decide(ItemProfiles.Item(ctx.Host, o)).NeedsAppraisal)) ctx.Host.Appraise(o.Guid);
        }
        bool waiting = false;
        foreach (var o in items)
        {
            var d = vt.Decide(ItemProfiles.Item(ctx.Host, o), final: ctx.Now >= _appraiseUntil);
            if (d.NeedsAppraisal) { waiting = true; continue; }
            if (d.Action != VTankLootAction.Keep) continue;
            _added.Add(o.Guid);
            ctx.Host.ItemsTradeAdd(o.Guid);
            _nextAdd = ctx.Now + AddSpacing;
            return;
        }
        if (waiting) return;
        Adding = false;
        Status = $"Added {_added.Count} item(s): inventory scan complete";
        ctx.Host.Notify("[Mag-Tools] Auto add to trade: inventory scan complete.");
    }
}
