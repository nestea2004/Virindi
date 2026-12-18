using System.Globalization;

namespace AcClient.Core.World.Housing;

/// <summary>The housing windows' wording.</summary>
public static class HouseText
{
    public static string TypeName(HouseType t) => t switch
    {
        HouseType.Cottage => "Cottage", HouseType.Villa => "Villa", HouseType.Mansion => "Mansion",
        HouseType.Apartment => "Apartment", _ => "House",
    };

    /// <summary>A server time (Unix seconds) as a local date and time; "" for 0.</summary>
    public static string Date(uint unix, TimeZoneInfo? zone = null) =>
        unix == 0 ? "" : TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unix), zone ?? TimeZoneInfo.Local)
            .ToString("M/d/yyyy h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>"50,000 Pyreals", or "4,000 of 10,000 Pyreals paid" when part is paid.</summary>
    public static string Cost(HousePayment p) =>
        p.Paid > 0 && p.Remaining > 0 ? $"{p.Paid:N0} of {p.Count:N0} {p.NameFor(p.Count)} paid"
        : p.Remaining == 0 && p.Paid > 0 ? $"{p.Count:N0} {p.NameFor(p.Count)} (paid)"
        : $"{p.Count:N0} {p.NameFor(p.Count)}";

    /// <summary>Who may buy it: level and allegiance rank limits, and monarchs only.</summary>
    public static string Requirements(HouseProfile p)
    {
        var parts = new List<string>();
        if (p.MinLevel > 0 && p.MaxLevel > 0) parts.Add($"Level {p.MinLevel} to {p.MaxLevel}");
        else if (p.MinLevel > 0) parts.Add($"Level {p.MinLevel} or higher");
        else if (p.MaxLevel > 0) parts.Add($"Level {p.MaxLevel} or lower");
        if (p.MinAllegianceRank > 0) parts.Add($"Allegiance rank {p.MinAllegianceRank} or higher");
        if (p.MaxAllegianceRank > 0) parts.Add($"Allegiance rank {p.MaxAllegianceRank} or lower");
        if (p.RequiresMonarch) parts.Add("Monarchs only");
        return parts.Count == 0 ? "Anyone may buy it." : string.Join(" · ", parts);
    }

    /// <summary>The sign's heading: "Cottage, for sale", "Villa owned by Name", "Mansion (not for sale)".</summary>
    public static string Heading(HouseProfile p, uint me) =>
        p.OwnerId == me && me != 0 ? $"Your {TypeName(p.Type).ToLowerInvariant()}"
        : p.OwnerId != 0 ? $"{TypeName(p.Type)} owned by {(p.OwnerName == "" ? "someone" : p.OwnerName)}"
        : p.ForSale ? $"{TypeName(p.Type)}, for sale"
        : $"{TypeName(p.Type)} (not for sale)";

    /// <summary>The upkeep line for your house.</summary>
    public static string Upkeep(HouseData d) =>
        d.MaintenanceFree ? "This house needs no upkeep."
        : d.UpkeepPaid ? "Upkeep is paid for this period."
        : "Upkeep owed: " + string.Join(", ", d.Rent.Where(p => p.Remaining > 0).Select(p => $"{p.Remaining:N0} {p.NameFor(p.Remaining)}"));
}
