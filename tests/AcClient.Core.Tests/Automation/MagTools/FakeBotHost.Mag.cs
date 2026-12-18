using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Automation;

public sealed partial class FakeBotHost
{
    public uint? MagSelected { get; set; }
    public bool MagSelect(uint guid) { Sent.Add($"Select {guid:X}"); MagSelected = guid; return true; }
    public void MagDrop(uint item) => Sent.Add($"Drop {item:X}");
    public void MagFellowCreate(string name) => Sent.Add($"FellowCreate {name}");
    public void MagFellowOpen(bool open) => Sent.Add($"FellowOpen {open}");
    public void MagFellowQuit(bool disband) => Sent.Add(disband ? "FellowDisband" : "FellowQuit");
    public VendorInfo? MagVendor { get; set; }
    public void MagVendorBuy(IReadOnlyList<(uint Amount, uint Item)> items) => Sent.Add("Buy " + string.Join(", ", items.Select(i => $"{i.Amount}x{i.Item:X}")));
    public void MagVendorSell(IReadOnlyList<(uint Amount, uint Item)> items) => Sent.Add("Sell " + string.Join(", ", items.Select(i => $"{i.Amount}x{i.Item:X}")));
    public List<uint> OpenContainers { get; } = new();
    public IReadOnlyList<uint> MagOpenContainers => OpenContainers;
    public bool MagQuit() { Sent.Add("Quit"); return true; }
    public (int X, int Y)? MagCursor { get; set; }
    public bool MagClick(string answer) => false;
    public string MagDumpFolder { get; set; } = Path.Combine(Path.GetTempPath(), "virindi-mt-tests");
}
