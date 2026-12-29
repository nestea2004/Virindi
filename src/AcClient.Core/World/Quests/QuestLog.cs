using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AcClient.Core.Messages;

namespace AcClient.Core.World.Quests;

/// <summary>Where a quest stands now.</summary>
public enum QuestStatus
{
    /// <summary>Can be done (again) now.</summary>
    Ready,
    /// <summary>Done, and on its timer until it can be repeated.</summary>
    Cooldown,
    /// <summary>Done as many times as it allows: never again.</summary>
    Finished,
}

/// <summary>Something said to the player, kept in the journal.</summary>
public sealed record JournalLine(DateTimeOffset At, string Speaker, string Text, string? Place);

/// <summary>
/// One quest the server tracks for the character (an ACE quest stamp), plus what the journal
/// learnt around it: who gave it, where, and what they said.
/// </summary>
public sealed class QuestEntry
{
    /// <summary>The server's quest name, lower case (ACE stamps such as "pathwardenfinished").</summary>
    public string Name { get; set; } = "";
    public int Solves { get; set; }
    public DateTimeOffset? LastSolved { get; set; }
    /// <summary>The quest's own description from the server's quest table ("" when it has none).</summary>
    public string Message { get; set; } = "";
    /// <summary>How many times it can be solved; 0 or less means without limit.</summary>
    public int MaxSolves { get; set; }
    /// <summary>The wait between solves.</summary>
    public TimeSpan Cooldown { get; set; }

    /// <summary>The NPC who was talking when the quest first appeared (best guess), if any.</summary>
    public string? Giver { get; set; }
    /// <summary>Where it was picked up: a town name or map coordinates.</summary>
    public string? Place { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    /// <summary>What the giver said around the time the quest appeared, oldest first.</summary>
    public List<JournalLine> Notes { get; set; } = [];
    /// <summary>Shown on the screen's quest tracker.</summary>
    public bool Tracked { get; set; }

    /// <summary>
    /// A readable title: "Aetheria Quest" for the Aetheria flags, else the quest's own short
    /// description when it says something, else its name made readable ("pathwarden_finished"
    /// becomes "Pathwarden Finished"). The realm prefix ("difficulty-torment-iii:") is left out:
    /// see <see cref="Realm"/>.
    /// </summary>
    [JsonIgnore]
    public string Title => Titles.For(Name, Message);

    /// <summary>The realm a "difficulty-...:" flag belongs to ("Torment III"), null for the normal realm.</summary>
    [JsonIgnore]
    public string? Realm => Titles.RealmOf(Name);

    public QuestStatus StatusAt(DateTimeOffset now) =>
        MaxSolves > 0 && Solves >= MaxSolves ? QuestStatus.Finished
        : NextSolveAt is { } next && next > now ? QuestStatus.Cooldown
        : QuestStatus.Ready;

    /// <summary>
    /// Whether UtilityBelt calls it ready: off its timer, and not a flag that is only ever given
    /// once. A kill task counts as ready off its timer even with every kill made.
    /// </summary>
    public bool IsReadyAsUtilityBelt(DateTimeOffset now) =>
        !(NextSolveAt is { } next && next > now) && (MaxSolves != 1 || Solves > 1 || KillTask.IsMatch(Name));

    private static readonly Regex KillTask = new("killtask|killcount|slayerquest|totalgolem.*dead|kills$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>When it can next be solved, or null when it has never been solved or has no wait.</summary>
    [JsonIgnore]
    public DateTimeOffset? NextSolveAt => LastSolved is { } last && Cooldown > TimeSpan.Zero ? last + Cooldown : null;
}

/// <summary>
/// The quest journal. Its facts come from ACE's <c>/myquests</c> command (one chat line per quest
/// stamp: name, solves, last solve time, description, max solves, cooldown), which
/// <see cref="BeginRefresh"/> asks for and <see cref="Offer"/> reads, hiding those lines from chat.
/// What NPCs say to the player is kept too, and given to a quest that appears while they talk.
/// </summary>
public sealed class QuestLog
{
    /// <summary>The chat command that lists the character's quests.</summary>
    public const string RefreshCommand = "@myquests";

    /// <summary>How long after an NPC spoke a new quest is credited to them.</summary>
    public static readonly TimeSpan GiverWindow = TimeSpan.FromMinutes(10);

    private const int ConversationLimit = 60;
    private static readonly TimeSpan RefreshQuiet = TimeSpan.FromSeconds(3), RefreshTimeout = TimeSpan.FromSeconds(10);

    private static readonly Regex Line = new(
        "^(?<name>.+?) - (?<solves>\\d+) solves \\((?<last>\\d+)\\)\"(?<message>.*)\" (?<max>-?\\d+) (?<delta>-?\\d+)$",
        RegexOptions.Compiled | RegexOptions.Singleline);

    // Some servers list stamps of their own with a note in place of the description and limits:
    // "name - 1 solves (1793045783) [custom / no world definition]".
    private static readonly Regex CustomLine = new("^.+? - \\d+ solves \\(\\d+\\)", RegexOptions.Compiled | RegexOptions.Singleline);

    private readonly Dictionary<string, QuestEntry> _quests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<JournalLine>> _conversations = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _refreshStarted, _lastRefreshLine;
    private bool _everRefreshed;

    public IReadOnlyCollection<QuestEntry> Quests => _quests.Values;
    public IReadOnlyDictionary<string, List<JournalLine>> Conversations => _conversations;

    /// <summary>The server said quest info is turned off (its quest_info_enabled setting).</summary>
    public bool ServerDisabled { get; private set; }

    /// <summary>A server reply (including an empty list) or a cached quest entry exists.
    /// A timeout alone is not evidence that every quest is available.</summary>
    public bool HasQuestData => _receivedEmptyList || (_quests.Count != 0 && !(Refreshing && _firstList));
    private bool _receivedEmptyList;
    private bool _firstList; // the list being received is the first: what isn't in it yet may still come

    /// <summary>A refresh is waiting for the server's lines.</summary>
    public bool Refreshing => _refreshStarted is not null;

    public DateTimeOffset? LastRefreshed { get; private set; }

    /// <summary>Anything shown changed.</summary>
    public event Action? Changed;

    public QuestEntry? Find(string name) => _quests.GetValueOrDefault(name);

    /// <summary>Parses one <c>/myquests</c> line, or null if the text is not one.</summary>
    public static QuestEntry? ParseLine(string text)
    {
        var m = Line.Match(text.Trim());
        if (!m.Success) return null;
        long last = long.Parse(m.Groups["last"].Value, CultureInfo.InvariantCulture);
        long delta = long.Parse(m.Groups["delta"].Value, CultureInfo.InvariantCulture);
        return new QuestEntry
        {
            Name = m.Groups["name"].Value.Trim(),
            Solves = int.Parse(m.Groups["solves"].Value, CultureInfo.InvariantCulture),
            LastSolved = last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last) : null,
            Message = m.Groups["message"].Value,
            MaxSolves = int.Parse(m.Groups["max"].Value, CultureInfo.InvariantCulture),
            Cooldown = TimeSpan.FromSeconds(Math.Max(0, delta)),
        };
    }

    /// <summary>Whether a line is one of a <c>/myquests</c> list, a server's own kind included (those are not quests the journal can tell anything about).</summary>
    public static bool IsStampLine(string text) => CustomLine.IsMatch(text.Trim());

    /// <summary>Starts a refresh: send <see cref="RefreshCommand"/> right after.</summary>
    public void BeginRefresh(DateTimeOffset now)
    {
        _firstList = _quests.Count == 0;
        _refreshStarted = now;
        _lastRefreshLine = null;
    }

    /// <summary>
    /// Reads a chat line. Returns true when it was an answer to our own refresh (so the chat should
    /// not show it); quest lines the player asked for themselves are read but still shown.
    /// </summary>
    public bool Offer(ChatLine line, DateTimeOffset now)
    {
        if (line.Type is not (ChatMessageType.Broadcast or ChatMessageType.System)) return false;
        bool ours = _refreshStarted is not null;
        string text = line.Text.Trim();
        if (text.StartsWith("The command \"myquests\" is not currently enabled", StringComparison.Ordinal))
        {
            ServerDisabled = true;
            EndRefresh(now);
            Changed?.Invoke();
            return ours;
        }
        if (text == "Quest list is empty.")
        {
            _receivedEmptyList = true;
            ServerDisabled = false;
            EndRefresh(now);
            Changed?.Invoke();
            return ours;
        }
        if (ParseLine(text) is not { } parsed)
        {
            if (!IsStampLine(text)) return false;
            if (ours) _lastRefreshLine = now;
            return ours;
        }
        ServerDisabled = false;
        Merge(parsed, now);
        if (ours) _lastRefreshLine = now;
        return ours;
    }

    /// <summary>Ends a refresh once the server has gone quiet; call every so often.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (_refreshStarted is not { } started) return;
        if (_lastRefreshLine is { } last ? now - last > RefreshQuiet : now - started > RefreshTimeout)
            EndRefresh(now);
    }

    private void EndRefresh(DateTimeOffset now)
    {
        if (_refreshStarted is null) return;
        _refreshStarted = null;
        _everRefreshed = true;
        LastRefreshed = now;
        Changed?.Invoke();
    }

    /// <summary>An NPC said something to the player (a tell, speech or emote).</summary>
    public void RecordSpeech(string speaker, string text, string? place, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(speaker) || string.IsNullOrWhiteSpace(text)) return;
        if (!_conversations.TryGetValue(speaker, out var lines)) _conversations[speaker] = lines = [];
        lines.Add(new JournalLine(now, speaker, text.Trim(), place));
        if (lines.Count > ConversationLimit) lines.RemoveRange(0, lines.Count - ConversationLimit);
        Changed?.Invoke();
    }

    private void Merge(QuestEntry parsed, DateTimeOffset now)
    {
        if (_quests.TryGetValue(parsed.Name, out var known))
        {
            known.Solves = parsed.Solves;
            known.LastSolved = parsed.LastSolved;
            known.Message = parsed.Message;
            known.MaxSolves = parsed.MaxSolves;
            known.Cooldown = parsed.Cooldown;
        }
        else
        {
            parsed.FirstSeen = now;
            // A quest new since the journal last looked was most likely given by whoever was just
            // talking. Not on the very first look: those are the character's old quests.
            if (_everRefreshed && LatestSpeaker(now) is { } speaker)
            {
                parsed.Giver = speaker.Name;
                parsed.Place = speaker.Lines[^1].Place;
                parsed.Notes = speaker.Lines.Where(l => now - l.At <= GiverWindow).ToList();
            }
            _quests[parsed.Name] = parsed;
        }
        Changed?.Invoke();
    }

    private (string Name, List<JournalLine> Lines)? LatestSpeaker(DateTimeOffset now)
    {
        (string, List<JournalLine>)? best = null;
        DateTimeOffset bestAt = default;
        foreach (var (name, lines) in _conversations)
            if (lines.Count > 0 && now - lines[^1].At <= GiverWindow && lines[^1].At > bestAt)
            {
                best = (name, lines);
                bestAt = lines[^1].At;
            }
        return best;
    }

    public void SetTracked(string name, bool tracked)
    {
        if (!_quests.TryGetValue(name, out var quest) || quest.Tracked == tracked) return;
        quest.Tracked = tracked;
        Changed?.Invoke();
    }

    /// <summary>Contracts shown on screen (their ids), as quests marked Track are.</summary>
    public IReadOnlySet<uint> TrackedContracts => _trackedContracts;
    private readonly HashSet<uint> _trackedContracts = [];

    public void SetContractTracked(uint contract, bool tracked)
    {
        if (tracked ? _trackedContracts.Add(contract) : _trackedContracts.Remove(contract)) Changed?.Invoke();
    }

    // ---- saving (one file per character) ----

    private sealed record Saved(List<QuestEntry> Quests, Dictionary<string, List<JournalLine>> Conversations, bool EverRefreshed, List<uint>? TrackedContracts = null);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(new Saved(_quests.Values.ToList(), _conversations, _everRefreshed, _trackedContracts.ToList()), Json);

    /// <summary>Restores a saved journal; bad or empty text gives an empty one.</summary>
    public static QuestLog FromJson(string? json)
    {
        var log = new QuestLog();
        if (string.IsNullOrWhiteSpace(json)) return log;
        try
        {
            if (JsonSerializer.Deserialize<Saved>(json, Json) is not { } saved) return log;
            foreach (var q in saved.Quests ?? []) if (!string.IsNullOrEmpty(q.Name)) log._quests[q.Name] = q;
            foreach (var (k, v) in saved.Conversations ?? []) log._conversations[k] = v ?? [];
            log._everRefreshed = saved.EverRefreshed;
            log._trackedContracts.UnionWith(saved.TrackedContracts ?? []);
        }
        catch (JsonException) { }
        return log;
    }
}

/// <summary>Readable titles from ACE's run-together quest names.</summary>
public static class Titles
{
    public const string Aetheria = "Aetheria Quest";

    /// <summary>Realms in their order, for "difficulty-xxx:" flags.</summary>
    public static readonly string[] RealmOrder =
        ["Hard", "Expert", "Master", "Nightmare", "Torment", "Torment II", "Torment III", "Torment IV", "Torment V", "Torment VI"];

    private static readonly Regex RealmPrefix = new(@"^difficulty-([a-z]+(?:-[ivx]+)?):", RegexOptions.IgnoreCase);
    private static readonly Regex PortalFlag = new(@"^Player is flagged to use (?:the )?(.+?) portals?\.?$", RegexOptions.IgnoreCase);
    private static readonly Regex StartedQuest = new(@"^(?:Player has )?start(?:ed?)? (?:the )?(.+?)(?: quest)?\.?$", RegexOptions.IgnoreCase);
    private static readonly Regex OnQuest = new(@"^Player is on (?:the )?(.+?)(?: quest)?\.?$", RegexOptions.IgnoreCase);
    // "Player has picked up X", "You have turned in X": the deed alone.
    private static readonly Regex Doer = new(@"^(?:Player|You) (?:has|have) (?=been given|picked up|received|turned in|obtained|met|heard|put down|forced|found)", RegexOptions.IgnoreCase);
    private static readonly Regex Facility = new(@"^FC\s+", RegexOptions.None);
    /// <summary>Misspellings in the server's quest descriptions.</summary>
    private static readonly (Regex Wrong, string Right)[] Typos =
    [
        (new(@"\bRetreive", RegexOptions.IgnoreCase), "Retrieve"), (new(@"\bDepature\b"), "Departure"),
        (new(@"\bFacilty\b"), "Facility"), (new(@"\bstarte\b"), "started"),
    ];
    private static readonly Regex Permanent = new(@"^PERMANENT\s*-\s*", RegexOptions.IgnoreCase);
    // Flag endings that only say when or how the server made it: "_0612", "1110", "99800193", "_flag".
    private static readonly Regex NameTail = new(@"(?:_flag|_?\d{3,})+$", RegexOptions.IgnoreCase);

    /// <summary>Descriptions that say nothing about the quest.</summary>
    public static bool SaysNothing(string message) =>
        string.IsNullOrWhiteSpace(message) || message.Trim().ToLowerInvariant() is "quest timer" or "tbd" or "timer" or "kill counter" or "quest counter" or "counter"
        || !message.Trim().Contains(' '); // "LoyalToShadeOfLadyAdja", "ACCOUNT_Holiday_Envelope": the flag reads better

    /// <summary>The Enlightened Fountain's Aetheria mana fields, and anything the server describes as Aetheria.</summary>
    public static bool IsAetheria(string name, string message) =>
        Regex.IsMatch(BareName(name), @"^ef[lmu]l(center|north|south|east|west)manafieldused$")
        || message.Contains("Aetheria", StringComparison.OrdinalIgnoreCase);

    /// <summary>"difficulty-torment-iii:x" -> "Torment III"; null when there is no realm prefix.</summary>
    public static string? RealmOf(string name)
    {
        var m = RealmPrefix.Match(name);
        if (!m.Success) return null;
        var parts = m.Groups[1].Value.Split('-');
        string realm = char.ToUpperInvariant(parts[0][0]) + parts[0][1..].ToLowerInvariant();
        return parts.Length > 1 ? $"{realm} {parts[1].ToUpperInvariant()}" : realm;
    }

    /// <summary>The flag without its realm prefix.</summary>
    public static string BareName(string name) => RealmPrefix.Replace(name, "");

    public static string For(string name, string message)
    {
        if (IsAetheria(name, message)) return Aetheria;
        if (!SaysNothing(message))
        {
            string text = Facility.Replace(Permanent.Replace(message.Trim(), ""), "");
            foreach (var (wrong, right) in Typos) text = wrong.Replace(text, right);
            if (PortalFlag.Match(text) is { Success: true } portal) text = $"{portal.Groups[1].Value} Portal Access";
            else if (OnQuest.Match(text) is { Success: true } on) text = $"{on.Groups[1].Value} (In Progress)";
            else if (StartedQuest.Match(text) is { Success: true } started) text = $"{started.Groups[1].Value} (Started)";
            else text = Doer.Replace(text, "").Replace("been given", "given", StringComparison.OrdinalIgnoreCase);
            if (text.Length > 0) text = char.ToUpperInvariant(text[0]) + text[1..];
            text = Regex.Replace(text, @"\s*\(NPC \d+\)", "").TrimEnd('.');
            // "The Unbidden Door, Sanamar - repeatable every 20 hours.": the part before the dash.
            if (text.Length > 48 && text.IndexOf(" - ", StringComparison.Ordinal) is > 0 and var dash && dash <= 48) text = text[..dash];
            if (text.Length is > 0 and <= 48) return text;
        }
        string flag = NameTail.Replace(BareName(name), "") is { Length: > 0 } bare ? bare : BareName(name);
        return QuestWords.Title(flag) ?? FromName(flag);
    }

    public static string FromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Unknown quest";
        var words = Regex.Split(name.Replace('_', ' ').Replace('-', ' '), "(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=[0-9])|\\s+")
            .Where(w => w.Length > 0)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]);
        return string.Join(' ', words);
    }
}
