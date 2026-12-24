using System.Text.RegularExpressions;

namespace AcClient.Core.World.Quests;

/// <summary>
/// Reads ACE's run-together quest flags ("serpentburialgroundsstarted") as words ("Serpent Burial
/// Grounds (Started)"). The words and quest names come from two files the player builds from a
/// data package of their own (tools/quest-words.py): word counts ("word\tcount" lines) and quest
/// names (one a line). Words in the server's own quest descriptions are added too. Without the
/// files nothing is split. The flag is split into its likeliest words (each word costs less the
/// more often it is seen); a flag that begins with a quest's name shows that name and the rest in
/// brackets.
/// </summary>
public static class QuestWords
{
    private sealed class Vocabulary
    {
        public readonly Dictionary<string, double> Cost = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> QuestByKey = new(StringComparer.Ordinal);
        public readonly HashSet<string> Seen = new(StringComparer.Ordinal);
        public long Total;
    }

    private static readonly object Gate = new();
    private static Dictionary<string, long> _counts = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _quests = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _described = new(StringComparer.Ordinal);
    private static volatile Vocabulary? _vocab;
    private static readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);

    /// <summary>Words written out in full, and the small words left lower case in a title.</summary>
    private static readonly Dictionary<string, string> Spelled = new(StringComparer.Ordinal)
    {
        ["fachub"] = "Facility Hub", ["killtask"] = "Kill Task", ["killtasks"] = "Kill Tasks",
        ["assayrow"] = "Assay Row", ["hurler"] = "Hurler", ["afrin"] = "Alfrin", ["dyn"] = "Dynamic",
        ["huntcount"] = "Hunt Count",
        ["eod"] = "End of Days", ["rtw"] = "Rynthid Tentacle Weapons",
        ["aacc"] = "", // a prefix on some pickup flags that says nothing
    };
    private static readonly HashSet<string> Small = ["of", "the", "to", "in", "a", "and", "on", "at", "for", "from", "by"];
    private static readonly HashSet<string> ShortWords = ["of", "to", "in", "at", "on", "up", "an", "by"];
    private const long DescriptionWeight = 200;

    public static bool Loaded => _vocab is not null;

    /// <summary>Loads the word counts and quest names (the files' text); either may be null.</summary>
    public static void Load(string? wordsText, string? namesText)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var line in Lines(wordsText))
        {
            int tab = line.IndexOf('\t');
            if (tab <= 0 || !long.TryParse(line[(tab + 1)..], out long n)) continue;
            string word = Key(line[..tab]);
            if (word.Length > 0) counts[word] = counts.GetValueOrDefault(word) + n;
        }
        var quests = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(namesText))
        {
            string name = line.Trim();
            string key = Key(name);
            if (key.Length >= 6) quests.TryAdd(key, name);
            if (key.StartsWith("the", StringComparison.Ordinal) && key.Length >= 9) quests.TryAdd(key[3..], name);
        }
        lock (Gate)
        {
            _counts = counts;
            _quests = quests;
            foreach (var text in _described) AddWords(text);
            Rebuild();
        }
    }

    /// <summary>
    /// Adds the words of the server's quest descriptions ("Opened a ChestQuestUnlockedLow" adds
    /// chest, quest, unlocked, low). Each description counts once.
    /// </summary>
    public static void Describe(IEnumerable<string?> descriptions)
    {
        lock (Gate)
        {
            bool changed = false;
            foreach (var d in descriptions)
                if (!string.IsNullOrWhiteSpace(d) && _described.Add(d) && _counts.Count > 0) changed |= AddWords(d);
            if (changed) Rebuild();
        }
    }

    private static bool AddWords(string text)
    {
        bool added = false;
        foreach (Match m in Regex.Matches(text, "[A-Z]?[a-z']+|[A-Z]+(?![a-z])"))
        {
            string word = Key(m.Value);
            if (word.Length == 0) continue;
            added = true;
            _counts[word] = _counts.GetValueOrDefault(word) + DescriptionWeight;
        }
        return added;
    }

    private static void Rebuild()
    {
        if (_counts.Count == 0) { _vocab = null; return; }
        var v = new Vocabulary();
        foreach (var (w, n) in _counts) v.Total += n;
        foreach (var (w, n) in _counts) v.Cost[w] = -Math.Log((double)n / v.Total);
        foreach (var w in Spelled.Keys) v.Cost[w] = 1; // always read whole ("fachub", not "fac hub")
        foreach (var (k, name) in _quests) v.QuestByKey[k] = name;
        _cache.Clear();
        _vocab = v;
    }

    /// <summary>
    /// The flag (realm prefix, date code and "_flag" already gone) as a title, or null without
    /// the word files.
    /// </summary>
    public static string? Title(string flag)
    {
        var v = _vocab;
        if (v is null || string.IsNullOrWhiteSpace(flag)) return null;
        lock (Gate)
        {
            if (_cache.TryGetValue(flag, out var hit)) return hit;
            string? title = Build(v, flag);
            _cache[flag] = title;
            return title;
        }
    }

    private static string? Build(Vocabulary v, string flag)
    {
        var words = new List<string>();
        foreach (var part in flag.ToLowerInvariant().Split('_', '-', ' '))
        {
            if (part.Length == 0) continue;
            var split = Split(v, part);
            if (split is null) return null;
            words.AddRange(split);
        }
        if (words.Count == 0) return null;

        // A flag that begins with a quest's name: that name, then the rest.
        for (int n = words.Count; n >= 1; n--)
        {
            string key = string.Concat(words.Take(n));
            if (key.Length < 6 || !v.QuestByKey.TryGetValue(key, out var quest)) continue;
            if (n == words.Count) return quest;
            return $"{quest} ({Case(words.Skip(n).ToList(), first: true)})";
        }
        return Case(words, first: true);
    }

    /// <summary>The likeliest words for a run of letters (digits are kept as numbers).</summary>
    private static List<string>? Split(Vocabulary v, string s)
    {
        int n = s.Length;
        var best = new double[n + 1];
        var from = new int[n + 1];
        Array.Fill(best, double.PositiveInfinity);
        best[0] = 0;
        for (int j = 1; j <= n; j++)
            for (int i = Math.Max(0, j - 24); i < j; i++)
            {
                if (double.IsPositiveInfinity(best[i])) continue;
                string w = s[i..j];
                double c;
                if (v.Cost.TryGetValue(w, out double known)) c = known;
                else if (w.All(char.IsDigit)) c = 5;
                else if (w.Length >= 3) c = 26 + 6 * w.Length; // a word it doesn't know: kept whole, at a price
                else continue;
                if (w.Length == 1 && w != "a" && !char.IsDigit(w[0])) c += 25;
                else if (w.Length == 2 && !ShortWords.Contains(w)) c += 12;
                double total = best[i] + c + 2;
                if (total < best[j]) { best[j] = total; from[j] = i; }
            }
        if (double.IsPositiveInfinity(best[n])) return null;
        var words = new List<string>();
        for (int j = n; j > 0; j = from[j]) words.Add(s[from[j]..j]);
        words.Reverse();
        return words;
    }

    private static string Case(List<string> words, bool first)
    {
        var v = _vocab;
        var parts = new List<string>();
        foreach (var w in words)
        {
            // A lone "s" after a name is its possessive: "riketura s bounty" -> "Riketura's Bounty".
            if (w == "s" && parts.Count > 0) { parts[^1] += "'s"; continue; }
            foreach (var piece in (Spelled.TryGetValue(w, out var full) ? full : w).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                bool small = !first && Small.Contains(piece.ToLowerInvariant());
                // A short word it doesn't know is most likely initials: "eod" -> "EOD".
                bool initials = piece.Length <= 3 && !piece.Any(char.IsDigit) && !Spelled.ContainsKey(w) && v is not null && !v.Cost.ContainsKey(piece) && !Small.Contains(piece);
                parts.Add(small ? piece.ToLowerInvariant() : initials ? piece.ToUpperInvariant() : char.ToUpperInvariant(piece[0]) + piece[1..]);
                first = false;
            }
        }
        return string.Join(' ', parts);
    }

    private static string Key(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static IEnumerable<string> Lines(string? text) =>
        text is null ? [] : text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && !l.StartsWith('#'));
}
