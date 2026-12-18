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
    /// A readable title: the quest's own short description when it has one, else its name made
    /// readable ("pathwarden_finished" becomes "Pathwarden Finished").
    /// </summary>
    [JsonIgnore]
    public string Title => !string.IsNullOrWhiteSpace(Message) && Message.Length <= 48 ? Message.Trim() : Titles.FromName(Name);

    public QuestStatus StatusAt(DateTimeOffset now) =>
        MaxSolves > 0 && Solves >= MaxSolves ? QuestStatus.Finished
        : NextSolveAt is { } next && next > now ? QuestStatus.Cooldown
        : QuestStatus.Ready;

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

    private readonly Dictionary<string, QuestEntry> _quests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<JournalLine>> _conversations = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _refreshStarted, _lastRefreshLine;
    private bool _everRefreshed;

    public IReadOnlyCollection<QuestEntry> Quests => _quests.Values;
    public IReadOnlyDictionary<string, List<JournalLine>> Conversations => _conversations;

    /// <summary>The server said quest info is turned off (its quest_info_enabled setting).</summary>
    public bool ServerDisabled { get; private set; }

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

    /// <summary>Starts a refresh: send <see cref="RefreshCommand"/> right after.</summary>
    public void BeginRefresh(DateTimeOffset now)
    {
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
            ServerDisabled = false;
            EndRefresh(now);
            Changed?.Invoke();
            return ours;
        }
        if (ParseLine(text) is not { } parsed) return false;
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

    // ---- saving (one file per character) ----

    private sealed record Saved(List<QuestEntry> Quests, Dictionary<string, List<JournalLine>> Conversations, bool EverRefreshed);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(new Saved(_quests.Values.ToList(), _conversations, _everRefreshed), Json);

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
        }
        catch (JsonException) { }
        return log;
    }
}

/// <summary>Readable titles from ACE's run-together quest names.</summary>
public static class Titles
{
    public static string FromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Unknown quest";
        var words = Regex.Split(name.Replace('_', ' ').Replace('-', ' '), "(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=[0-9])|\\s+")
            .Where(w => w.Length > 0)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]);
        return string.Join(' ', words);
    }
}
