using System.Globalization;

namespace AcClient.Core.World.Appraisal;

/// <summary>
/// What an appraisal says about a person or creature, for the inspect card and the chat line.
/// Players: level, heritage, title, allegiance (its name, the monarch and patron as ACE titles
/// them, rank, followers) and fellowship. NPCs and monsters: level, creature type, description.
/// Health always; attributes only when the appraisal succeeded.
/// </summary>
public static class CreatureSheet
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Property ids ACE sends when appraising a creature (PropertyInt / PropertyString).</summary>
    public static class Ids
    {
        public const uint Level = 25, AllegianceRank = 30, AllegianceFollowers = 35, NumDeaths = 43, Gender = 113, Age = 125,
            PlayerKillerStatus = 134, ChessRank = 181, HeritageGroup = 188, CharacterTitleId = 261, NumCharacterTitles = 262;
        public const uint Template = 5, Fellowship = 10, ShortDesc = 15, LongDesc = 16, MonarchsTitle = 21, PatronsTitle = 35,
            DateOfBirth = 43, AllegianceName = 47;
    }

    public static readonly string[] AttributeNames = { "Strength", "Endurance", "Quickness", "Coordination", "Focus", "Self" };

    public static int? Level(ItemAppraisal a) => a.Int(Ids.Level);

    /// <summary>"Level 87 Sho" / "Level 30 Drudge" / "Drudge".</summary>
    public static string Subtitle(ItemAppraisal a, bool player)
    {
        string kind = player
            ? Character.CharacterStats.HeritageName(a.Int(Ids.HeritageGroup) ?? 0)
            : a.Int(Prop.Int.CreatureType) is int type and > 0 ? AppraisalSheet.CreatureTypeName(type) : "";
        if (player && a.Int(Ids.Gender) is int g && g is 1 or 2) kind = $"{(g == 1 ? "Male" : "Female")} {kind}";
        return Level(a) is int level and > 0 ? $"Level {level} {kind}".Trim() : kind;
    }

    /// <summary>The player's allegiance: (label, value) rows, or one row saying they have none.</summary>
    /// <param name="name">Who was appraised: a monarch's Monarch row is their own name.</param>
    public static List<(string Label, string Value)> Allegiance(ItemAppraisal a, string name = "")
    {
        var rows = new List<(string, string)>();
        string? allegianceName = a.String(Ids.AllegianceName);
        string? monarch = a.String(Ids.MonarchsTitle), patron = a.String(Ids.PatronsTitle);
        int? followers = a.Int(Ids.AllegianceFollowers);
        if (allegianceName is null && monarch is null && patron is null && followers is null && a.Int(Ids.AllegianceRank) is null or 0)
        {
            rows.Add(("Allegiance", "None"));
            return rows;
        }
        // ACE sends the monarch's own name as the allegiance name when none is set: no Name row then.
        if (allegianceName is { Length: > 0 } && !string.Equals(allegianceName, name, StringComparison.OrdinalIgnoreCase)) rows.Add(("Allegiance", allegianceName));
        if (monarch is { Length: > 0 }) rows.Add(("Monarch", monarch));
        else if (followers is not null) rows.Add(("Monarch", name == "" ? "Themselves" : name));
        if (patron is { Length: > 0 } && patron != monarch) rows.Add(("Patron", patron));
        else if (patron is { Length: > 0 }) rows.Add(("Patron", "Sworn to the monarch"));
        if (a.Int(Ids.AllegianceRank) is int rank and > 0) rows.Add(("Rank", rank.ToString(Inv)));
        if (followers is int f) rows.Add(("Followers", f.ToString("N0", Inv)));
        return rows;
    }

    public static string Fellowship(ItemAppraisal a) => a.String(Ids.Fellowship) is { Length: > 0 } f ? f : "Not in a fellowship";

    /// <summary>Other facts a player has chosen to share: title, PK status, age, birth, deaths, chess rank.</summary>
    public static List<(string Label, string Value)> Details(ItemAppraisal a, Func<uint, string>? titleName = null)
    {
        var rows = new List<(string, string)>();
        if (a.Int(Ids.CharacterTitleId) is int title and > 0) rows.Add(("Title", titleName?.Invoke((uint)title) ?? $"Title {title}"));
        if (a.Int(Ids.NumCharacterTitles) is int titles and > 0) rows.Add(("Titles", titles.ToString(Inv)));
        if (Character.Society.From(a.Int) is { } society) rows.Add(("Society", society.Title));
        if (PkStatus(a.Int(Ids.PlayerKillerStatus)) is { } pk) rows.Add(("Status", pk));
        if (a.Int(Ids.Age) is int age and > 0) rows.Add(("Played", Played(age)));
        if (a.String(Ids.DateOfBirth) is { Length: > 0 } born) rows.Add(("Born", born));
        if (a.Int(Prop.Int.NumDeaths) is int deaths) rows.Add(("Deaths", deaths.ToString("N0", Inv)));
        if (a.Int(Ids.ChessRank) is int chess and > 0) rows.Add(("Chess rank", chess.ToString(Inv)));
        return rows;
    }

    // ACE works these out when it appraises a person or creature: gear, augmentations and
    // enchantments together. Ones that come to nothing are left out of the appraisal.
    private static readonly (uint Id, string Name)[] RatingNames =
    [
        (Prop.Int.DamageRating, "Damage"), (Prop.Int.DamageResistRating, "Damage resistance"),
        (Prop.Int.CritRating, "Critical chance"), (Prop.Int.CritDamageRating, "Critical damage"),
        (Prop.Int.CritResistRating, "Critical resistance"), (Prop.Int.CritDamageResistRating, "Critical damage resistance"),
        (Prop.Int.HealingBoostRating, "Healing boost"), (331, "Nether resistance"), (350, "Damage over time resistance"),
        (351, "Life magic resistance"), (381, "PK damage"), (382, "PK damage resistance"),
    ];

    /// <summary>The person or creature's overall ratings, the ones that aren't 0.</summary>
    public static List<(string Label, int Value)> Ratings(ItemAppraisal a) =>
        RatingNames.Where(r => a.Int(r.Id) is int v && v != 0).Select(r => (r.Name, a.Int(r.Id)!.Value)).ToList();

    /// <summary>The NPC or monster's description (long, else short), if it has one.</summary>
    public static string? Description(ItemAppraisal a) =>
        a.String(Ids.LongDesc) is { Length: > 0 } l ? l : a.String(Ids.ShortDesc) is { Length: > 0 } s ? s : null;

    /// <summary>
    /// The chat line. Player: "+Aerin, Level 87 Sho, Allegiance: The Silver Thorn, Patron: Knight Kessa,
    /// Fellowship: Crypt Runners". NPC: "Ulgrim, Level 15 Human, Health 150/150".
    /// </summary>
    public static string Summary(ItemAppraisal a, string name, bool player)
    {
        var parts = new List<string> { name };
        string subtitle = Subtitle(a, player);
        if (subtitle != "") parts.Add(subtitle);
        if (player)
        {
            var allegiance = Allegiance(a, name);
            if (allegiance.Count == 1 && allegiance[0].Value == "None") parts.Add("No allegiance");
            else
            {
                foreach (var (label, value) in allegiance)
                    if (label is "Allegiance" or "Monarch" or "Patron") parts.Add($"{label}: {value}");
            }
            parts.Add(a.String(Ids.Fellowship) is { Length: > 0 } f ? $"Fellowship: {f}" : "No fellowship");
        }
        else if (a.Creature is { MaxHealth: > 0 } c) parts.Add($"Health {c.Health}/{c.MaxHealth}");
        return string.Join(", ", parts);
    }

    /// <summary>ACE's PlayerKillerStatus as players know it; null for the ordinary or unknown ones.</summary>
    public static string? PkStatus(int? status) => status switch
    {
        0x02 => "Non-player killer",
        0x04 => "Player killer",
        0x40 => "PK Lite",
        0x20 => "Free (no restrictions)",
        _ => null,
    };

    private static string Played(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m";
    }
}
