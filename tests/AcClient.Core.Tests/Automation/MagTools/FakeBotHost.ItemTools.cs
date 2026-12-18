using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Automation;

/// <summary>The Mag-Tools item tools' members of the fake game: a vendor, trades, questions, packs.</summary>
public sealed partial class FakeBotHost
{
    public List<WorldObject> SidePacks { get; } = new();
    public Dictionary<uint, int> PackFreeSlots { get; } = new();
    public List<WorldObject> OpenGround { get; } = new();
    public VendorInfo? Vendor { get; set; }

    public void OpenVendor(VendorInfo v) { Vendor = v; ItemsVendorOpened?.Invoke(v); }
    public void RaiseTrade(TradeEvent e) => ItemsTrade?.Invoke(e);
    public void RaiseQuestion(ConfirmationRequest c) => ItemsConfirmation?.Invoke(c);

    public event Action<TradeEvent>? ItemsTrade;
    public event Action<ConfirmationRequest>? ItemsConfirmation;
    public event Action<VendorInfo>? ItemsVendorOpened;
    public VendorInfo? ItemsVendor => Vendor;
    public void ItemsVendorBuy(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items) =>
        Sent.Add($"Buy {string.Join(",", items.Select(i => $"{i.Amount}x{i.Item:X}"))}");
    public void ItemsVendorSell(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items) =>
        Sent.Add($"Sell {string.Join(",", items.Select(i => $"{i.Amount}x{i.Item:X}"))}");
    public void ItemsTradeAdd(uint item) => Sent.Add($"TradeAdd {item:X}");
    public void ItemsTradeAccept(uint partner) => Sent.Add($"TradeAccept {partner:X}");
    public void ItemsConfirm(ConfirmationRequest request, bool yes) => Sent.Add($"Confirm {request.Context} {(yes ? "yes" : "no")}");
    public void ItemsMerge(uint from, uint to, int amount) => Sent.Add($"Merge {from:X} onto {to:X} x{amount}");
    public IReadOnlyList<WorldObject> ItemsSidePacks => SidePacks;
    public int ItemsFreeSlots(uint container) => PackFreeSlots.TryGetValue(container, out int n) ? n : 10;
    public IReadOnlyList<WorldObject> ItemsOpenGroundContainers => OpenGround;
}
