using System.Text;
using System.Text.RegularExpressions;

namespace AcClient.Core.World.Quests;

/// <summary>A quest from the catalog: its flags (any one held means it has been picked up) and how to start it.</summary>
public sealed class CatalogQuest
{
    public string Name { get; init; } = "";
    public List<string> Flags { get; } = [];
    /// <summary>One line on what it is ("Hand lifestone chips to Baby Thrungus.").</summary>
    public string Info { get; set; } = "";
    /// <summary>The walkthrough, steps split on " - " ("Graveyard 65.4S 44.0W", "Speak with Mhoire Soldier", ...).</summary>
    public List<string> Steps { get; } = [];
    /// <summary>Where it starts ("Graveyard"), or null when the hint doesn't say.</summary>
    public string? Place { get; set; }
    /// <summary>The map coordinates of the starting place ("65.4S 44.0W"), or null.</summary>
    public string? Coordinates { get; set; }
    public bool Repeatable { get; set; }
}

/// <summary>
/// The quest list (after Oracle of Dereth by Advis Eveldan, MIT: its curated quests.csv, one row a
/// flag, columns QuestFlag, Server, ..., Quest, Url, Info, Hint, Repeatable), grouped into quests.
/// It says which quests a character hasn't picked up yet: those whose flags it holds none of.
/// </summary>
public sealed class QuestCatalog
{
    private static readonly Regex Coords = new(@"\s*\b(\d{1,2}(?:\.\d)?[NS])[ ,]+(\d{1,3}(?:\.\d)?[EW])\b.*$");
    private static readonly Regex InPlace = new(@"\bIn ([A-Z][^.;]{2,40})\.\s*$");
    private static readonly Regex StartsWithDeed = new(@"^(Speak|Talk|Kill|Go|Hand|Give|Obtain|Use|Loot|Find|Return|Get|Bring|Collect|Travel|Enter|Take|Turn|Defeat|Visit|Open|Search|Head|Walk|Run|Recall|Portal|Purchase|Buy|Ask)\b", RegexOptions.IgnoreCase);

    public List<CatalogQuest> Quests { get; } = [];
    private readonly Dictionary<string, CatalogQuest> _byFlag = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The quest a flag belongs to (realm prefix and all), if the list knows it.</summary>
    public CatalogQuest? ForFlag(string flag) => _byFlag.GetValueOrDefault(Titles.BareName(flag));

    /// <summary>Quests none of whose flags are held (in any realm).</summary>
    public IEnumerable<CatalogQuest> NotPickedUp(IEnumerable<string> heldFlags)
    {
        var held = new HashSet<string>(heldFlags.Select(Titles.BareName), StringComparer.OrdinalIgnoreCase);
        return Quests.Where(q => !q.Flags.Any(held.Contains));
    }

    public static QuestCatalog Parse(string csv)
    {
        var catalog = new QuestCatalog();
        var rows = ReadCsv(csv).ToList();
        if (rows.Count == 0) return catalog;
        var header = rows[0];
        int Col(string name) => header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        int flagCol = Col("QuestFlag"), nameCol = Col("Quest"), infoCol = Col("Info"), hintCol = Col("Hint"), repCol = Col("Repeatable"), serverCol = Col("Server");
        if (flagCol < 0 || nameCol < 0) return catalog;
        var byName = new Dictionary<string, CatalogQuest>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Skip(1))
        {
            string At(int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
            string flag = At(flagCol), name = At(nameCol);
            if (flag.Length == 0 || name.Length == 0 || At(serverCol).Length > 0) continue;
            if (!byName.TryGetValue(name, out var quest))
            {
                quest = new CatalogQuest { Name = name };
                byName[name] = quest;
                catalog.Quests.Add(quest);
            }
            quest.Flags.Add(flag.ToLowerInvariant());
            catalog._byFlag.TryAdd(flag, quest);
            quest.Repeatable |= At(repCol).Equals("TRUE", StringComparison.OrdinalIgnoreCase);
            if (quest.Info.Length == 0) quest.Info = At(infoCol);
            if (quest.Steps.Count == 0 && At(hintCol) is { Length: > 0 } hint && hint != quest.Info)
            {
                quest.Steps.AddRange(hint.Split(" - ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                for (int i = 0; i < quest.Steps.Count; i++)
                    if (quest.Steps[i] is { Length: > 0 } step && char.IsLower(step[0])) quest.Steps[i] = char.ToUpperInvariant(step[0]) + step[1..];
                string first = quest.Steps[0];
                if (!StartsWithDeed.IsMatch(first))
                {
                    var c = Coords.Match(first);
                    string place = c.Success ? first[..c.Index].Trim() : first;
                    if (place.Length is > 1 and <= 40) quest.Place = place;
                }
                // The first place with map coordinates: where to head for.
                foreach (var step in quest.Steps)
                    if (Coords.Match(step) is { Success: true } c)
                    {
                        quest.Coordinates = $"{c.Groups[1].Value} {c.Groups[2].Value}";
                        break;
                    }
            }
            if (quest.Place is null && InPlace.Match(At(infoCol)) is { Success: true } m) quest.Place = m.Groups[1].Value;
        }
        return catalog;
    }

    /// <summary>RFC 4180 rows: quoted fields may hold commas, quotes ("") and line breaks.</summary>
    private static IEnumerable<List<string>> ReadCsv(string text)
    {
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear();
                if (row.Count > 1 || row[0].Length > 0) yield return row;
                row = [];
            }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); yield return row; }
    }
}
