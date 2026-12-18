using System.Globalization;
using System.Text;
using AcClient.Core.Messages;

namespace AcClient.Core.Automation.MagTools.Chat;

/// <summary>One logged line of chat: when, which channel, who, and what (as the chat window showed it).</summary>
public sealed record LoggedChat(DateTime Time, LoggedChannel Channel, string Sender, string Text)
{
    /// <summary>The line as the chat page shows it.</summary>
    public string Display => Sender.Length == 0 ? Text : $"{Sender}: {Text}";

    public static LoggedChat From(DateTime time, LoggedChannel channel, ChatLine line) =>
        new(time, channel, line.Sender, line.Text);
}

/// <summary>What the chat page's search looks for: channels, words, and a date range (inclusive).</summary>
public sealed record ChatSearch(LoggedChannel Channels = LoggedChannel.All, string Text = "", DateTime? From = null, DateTime? To = null)
{
    public bool Matches(LoggedChat c) =>
        (Channels & c.Channel) != 0
        && (From is null || c.Time >= From.Value)
        && (To is null || c.Time <= To.Value)
        && (Text.Length == 0 || c.Display.Contains(Text, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The chat logger's store (after Mag-Tools by Mag-nus): lines in memory for the chat page, and
/// one text file per character per day on disk, so the history survives a restart. A line on
/// disk is "yyyy-MM-dd HH:mm:ss,Channel,Sender,Text" (names never hold a comma; the text may).
/// </summary>
public sealed class ChatLog
{
    public const int MaxInMemory = 20000;
    public const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    private readonly List<LoggedChat> _lines = new();
    private readonly object _lock = new();

    /// <summary>The character's folder (created when the first line is written); null keeps lines in memory only.</summary>
    public string? Folder { get; set; }

    /// <summary>Bumped on every change, for the page to know when to redraw.</summary>
    public int Version { get; private set; }

    public int Count { get { lock (_lock) return _lines.Count; } }

    public IReadOnlyList<LoggedChat> Snapshot() { lock (_lock) return _lines.ToList(); }

    public IReadOnlyList<LoggedChat> Find(ChatSearch search) { lock (_lock) return _lines.Where(search.Matches).ToList(); }

    public void Clear() { lock (_lock) { _lines.Clear(); Version++; } }

    /// <summary>Keeps a line, and writes it to today's file when there is a folder.</summary>
    public void Add(LoggedChat line, bool write = true)
    {
        lock (_lock)
        {
            _lines.Add(line);
            if (_lines.Count > MaxInMemory) _lines.RemoveRange(0, _lines.Count - MaxInMemory);
            Version++;
        }
        if (write && Folder is { } folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(FileFor(folder, line.Time), Format(line) + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Adds several lines in time order, without writing them (from files already on disk).</summary>
    public void AddRange(IEnumerable<LoggedChat> lines)
    {
        lock (_lock)
        {
            _lines.AddRange(lines);
            _lines.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (_lines.Count > MaxInMemory) _lines.RemoveRange(0, _lines.Count - MaxInMemory);
            Version++;
        }
    }

    /// <summary>Reads the last <paramref name="days"/> days of this character's files back into memory.</summary>
    public int LoadRecent(DateTime today, int days)
    {
        if (Folder is not { } folder || !Directory.Exists(folder)) return 0;
        var read = new List<LoggedChat>();
        for (int d = days - 1; d >= 0; d--)
        {
            string path = FileFor(folder, today.AddDays(-d));
            if (!File.Exists(path)) continue;
            try { read.AddRange(File.ReadLines(path).Select(Parse).OfType<LoggedChat>()); }
            catch (IOException) { }
        }
        AddRange(read);
        return read.Count;
    }

    public static string FileFor(string folder, DateTime day) => Path.Combine(folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");

    public static string Format(LoggedChat c) =>
        $"{c.Time.ToString(TimeFormat, CultureInfo.InvariantCulture)},{ChatChannels.NameOf(c.Channel)},{c.Sender.Replace(",", " ")},{c.Text.Replace("\r", " ").Replace("\n", " ")}";

    /// <summary>A line of one of this logger's files; null when it isn't one.</summary>
    public static LoggedChat? Parse(string line)
    {
        var parts = line.Split(',', 4);
        if (parts.Length < 4 || !DateTime.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        return new LoggedChat(time, ChatChannels.Parse(parts[1]), parts[2], parts[3]);
    }

    /// <summary>A folder name made safe from a character's name.</summary>
    public static string SafeName(string name) =>
        string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '\'')).Trim() is { Length: > 0 } s ? s : "Unknown";
}

/// <summary>
/// Reads Mag-Tools' own chat logs ("&lt;Character&gt;.ChatLogger.txt" in Documents\Decal Plugins\Mag-Tools\&lt;Server&gt;):
/// each line is a time ("yyMMddHHmmss", or "yy/MM/dd HH:mm:ss" in old files), the channel (its
/// number, or its name in old files) and the line as the chat window showed it.
/// </summary>
public static class MagToolsChatImport
{
    /// <summary>One Mag-Tools log line; null when it isn't one.</summary>
    public static LoggedChat? ParseLine(string line)
    {
        int first = line.IndexOf(',');
        int second = first < 0 ? -1 : line.IndexOf(',', first + 1);
        if (second < 0) return null;
        string when = line[..first], channel = line[(first + 1)..second], text = line[(second + 1)..];
        DateTime time;
        LoggedChannel kind;
        if (when.Contains('/'))
        {
            if (!DateTime.TryParseExact(when, "yy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) return null;
            kind = ChatChannels.Parse(channel);
        }
        else
        {
            if (!DateTime.TryParseExact(when, "yyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) return null;
            if (!ushort.TryParse(channel, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort number)) return null;
            kind = (LoggedChannel)number;
        }
        return new LoggedChat(time, kind, "", text);
    }

    /// <summary>Every Mag-Tools log line of a file (the last <paramref name="maxBytes"/> of a long one).</summary>
    public static List<LoggedChat> ReadFile(string path, long maxBytes = 8 * 1024 * 1024)
    {
        var result = new List<LoggedChat>();
        using var stream = File.OpenRead(path);
        if (stream.Length > maxBytes) stream.Position = stream.Length - maxBytes;
        using var reader = new StreamReader(stream);
        if (stream.Position > 0) reader.ReadLine(); // a partial first line
        while (reader.ReadLine() is { } line)
            if (ParseLine(line) is { } c) result.Add(c);
        return result;
    }

    /// <summary>
    /// The Mag-Tools logs under <paramref name="folder"/> (a file, a Mag-Tools folder, or a server
    /// folder): every "*.ChatLogger.txt", or only <paramref name="character"/>'s when given.
    /// </summary>
    public static IEnumerable<string> FindLogs(string folder, string? character = null)
    {
        if (File.Exists(folder)) return [folder];
        if (!Directory.Exists(folder)) return [];
        string pattern = string.IsNullOrWhiteSpace(character) ? "*.ChatLogger.txt" : character + ".ChatLogger.txt";
        return Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories);
    }

    /// <summary>The usual Mag-Tools folder (Documents\Decal Plugins\Mag-Tools).</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Decal Plugins", "Mag-Tools");
}
