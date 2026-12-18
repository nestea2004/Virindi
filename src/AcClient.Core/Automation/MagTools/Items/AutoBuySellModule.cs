using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.MagTools.Items;

public sealed class AutoBuySellSettings
{
    public bool Enabled { get; set; }
    /// <summary>Only list what would be bought and sold.</summary>
    public bool TestMode { get; set; }
    /// <summary>Where "&lt;vendor name&gt;.utl" profiles are looked for.</summary>
    public string Folder { get; set; } = ItemProfiles.DefaultFolder;
}

/// <summary>
/// Buys and sells by a VTank profile named after the vendor (after Mag-Tools by Mag-nus):
/// opening "Thorsten the Jeweler" reads "Thorsten the Jeweler.utl". Carried, unworn items the
/// profile marks Sell are sold; vendor items it marks Keep Up To N are bought until N are
/// carried (at most 5000 at once), and trade notes it marks Keep are bought (at most 5000), as
/// Mag-Tools did to change pyreals into notes. Sells go first, then buys, each as one deal.
/// </summary>
public sealed class AutoBuySellModule : MagToolsFeature<AutoBuySellSettings>
{
    public override string Name => "MagTools.AutoBuySell";

    public const int MaxBuy = 5000;
    /// <summary>Time for the shop to settle before selling, and for a sale to land before buying.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromSeconds(1);

    private readonly ProfileFile _profile = new();
    private VendorInfo? _vendor;
    private DateTime _next;
    private int _stage; // 0 idle, 1 sell, 2 buy

    public string Status { get; private set; } = "";

    public override void Attach(BotContext ctx) => ctx.Host.ItemsVendorOpened += v => OnVendor(ctx, v);

    private void OnVendor(BotContext ctx, VendorInfo vendor)
    {
        if (!Settings.Enabled) return;
        string name = ctx.Host.Find(vendor.Guid)?.Name ?? "";
        if (name == "") return;
        if (_profile.For(ItemProfiles.FileFor(Settings.Folder, name)) is null)
        {
            Status = _profile.Error ?? "";
            if (Settings.TestMode) ctx.Host.Notify($"[Mag-Tools] AutoBuySell: no profile for {name} ({ItemProfiles.FileFor(Settings.Folder, name)})");
            return;
        }
        _vendor = vendor;
        _stage = 1;
        _next = default; // set on the next tick, by the engine's clock
    }

    public override void Background(BotContext ctx)
    {
        if (_stage == 0 || _vendor is not { } vendor) return;
        if (_next == default) { _next = ctx.Now + Step; return; }
        if (ctx.Now < _next) return;
        if (ctx.Host.ItemsVendor?.Guid != vendor.Guid) { _stage = 0; return; }
        var vt = _profile.Profile is null ? null : _profile.For(_profile.Path);
        if (vt is null) { _stage = 0; return; }
        ItemProfiles.Prepare(ctx.Host, vt);

        var sells = SellList(ctx.Host, vt, vendor);
        var buys = BuyList(ctx.Host, vt, vendor);
        if (Settings.TestMode)
        {
            ctx.Host.Notify("[Mag-Tools] Would sell: " + (sells.Count == 0 ? "nothing" : string.Join(", ", sells.Select(s => ctx.Host.Find(s.Item)?.Name))));
            ctx.Host.Notify("[Mag-Tools] Would buy: " + (buys.Count == 0 ? "nothing" : string.Join(", ", buys.Select(b => $"{b.Amount} {vendor.Items.FirstOrDefault(i => i.Item.Guid == b.Item)?.Item.Name}"))));
            _stage = 0;
            return;
        }
        if (_stage == 1)
        {
            _stage = 2;
            _next = ctx.Now + Step;
            if (sells.Count > 0)
            {
                ctx.Host.ItemsVendorSell(vendor.Guid, sells);
                Status = $"Sold {sells.Count} item(s)";
                ctx.Log(this, Status, BotLogLevel.Action);
                return;
            }
        }
        _stage = 0;
        if (buys.Count > 0)
        {
            ctx.Host.ItemsVendorBuy(vendor.Guid, buys);
            Status = $"Bought {string.Join(", ", buys.Select(b => $"{b.Amount} {vendor.Items.FirstOrDefault(i => i.Item.Guid == b.Item)?.Item.Name}"))}";
            ctx.Log(this, Status, BotLogLevel.Action);
        }
        else if (sells.Count == 0) Status = "Nothing to buy or sell";
    }

    /// <summary>Unworn carried items the profile sells (the vendor must deal in them), whole stacks.</summary>
    public static List<(uint Amount, uint Item)> SellList(IBotHost host, VTankLootEvaluator vt, VendorInfo vendor) =>
        ItemProfiles.LooseItems(host)
            .Where(o => vendor.Buys(o) && vt.Decide(ItemProfiles.Item(host, o), final: true) is { Action: VTankLootAction.Sell, NeedsAppraisal: false })
            .Select(o => ((uint)ItemProfiles.Count(o), o.Guid))
            .ToList();

    /// <summary>What to buy: Keep Up To items short of their count, then trade notes marked Keep.</summary>
    public static List<(uint Amount, uint Item)> BuyList(IBotHost host, VTankLootEvaluator vt, VendorInfo vendor)
    {
        var list = new List<(uint, uint)>();
        foreach (var offer in vendor.Items)
        {
            var item = new LootItem(offer.Item, null, host.LootSpellName);
            // Evaluate without KeepUpTo's own cut-off: the shortfall is worked out here by name, as Mag-Tools did.
            var rule = vt.Profile.Rules.FirstOrDefault(r => !r.Disabled && vt.Match(r, item, final: true) == VTankMatch.Yes);
            if (rule is null) continue;
            if (rule.Action == VTankLootAction.KeepUpTo)
            {
                int have = host.LootCarried().Where(o => o.Name == offer.Item.Name).Sum(ItemProfiles.Count);
                if (have >= rule.KeepCount) continue;
                list.Add(((uint)Math.Min(MaxBuy, rule.KeepCount - have), offer.Item.Guid));
            }
            else if (rule.Action == VTankLootAction.Keep && (offer.Item.Type & ItemType.PromissoryNote) != 0)
                list.Add((MaxBuy, offer.Item.Guid));
        }
        return list;
    }
}
