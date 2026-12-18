using System.Text.RegularExpressions;

namespace AcClient.Core.World.Inventory;

/// <summary>How many of one vendor item the quantity slider goes up to.</summary>
public static partial class VendorQuantity
{
    /// <summary>The slider's top when nothing says how many there are.</summary>
    public const int Unlimited = 100;

    /// <summary>
    /// The most of an item that can be taken: the vendor's stock when it has one; else a count the
    /// name gives, as vaults and storage NPCs put it ("Wrapped Bundle of Arrowshafts (73 in
    /// vault)"); else a full stack; else <see cref="Unlimited"/>. Always at least one.
    /// </summary>
    public static int Max(int stock, string name, int? maxStack)
    {
        if (stock >= 0) return Math.Max(1, stock);
        var counted = Counted().Match(name ?? "");
        if (counted.Success && int.TryParse(counted.Groups[1].Value.Replace(",", ""), out int n) && n > 0) return n;
        return maxStack is > 1 ? maxStack.Value : Unlimited;
    }

    [GeneratedRegex(@"\((\d[\d,]*)\s+(?:in|left|available|stored)\b[^)]*\)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Counted();
}
