using System.Text;
using System.Text.RegularExpressions;
using AcClient.Core.Messages;
using AcClient.Core.World.Social;

namespace AcClient.Core.Diagnostics;

/// <summary>
/// The text of a "/bug" report: titled sections, with what the player would not want to hand on
/// (their login, their Windows user name) taken out of all of it.
/// </summary>
public sealed partial class BugReport
{
    private const int MostRead = 512 * 1024;
    private readonly StringBuilder _text = new();
    private readonly List<(string Secret, string Shown)> _hidden = new();

    /// <summary>Documents\Virindi\Bug Reports, wherever the profile folder has been moved to.</summary>
    public static string DefaultFolder => Path.Combine(Automation.VTank.ProfileLibrary.DefaultRoot, "Bug Reports");

    /// <summary>Shows <paramref name="shown"/> wherever <paramref name="secret"/> stands as a word of its own, in any case.</summary>
    public BugReport Hide(string secret, string shown)
    {
        if (secret.Trim().Length > 0) _hidden.Add((secret.Trim(), shown));
        return this;
    }

    public BugReport Section(string title, IEnumerable<string> lines)
    {
        _text.Append("== ").Append(title).AppendLine(" ==");
        bool any = false;
        foreach (string line in lines) { _text.AppendLine(line); any = true; }
        if (!any) _text.AppendLine("(nothing)");
        _text.AppendLine();
        return this;
    }

    /// <summary>A section worked out by <paramref name="lines"/>; if that fails, the report says so and goes on.</summary>
    public BugReport Try(string title, Func<IEnumerable<string>> lines)
    {
        List<string> made;
        try { made = lines().ToList(); }
        catch (Exception e) { made = [$"(not available: {e.GetType().Name}, {e.Message})"]; }
        return Section(title, made);
    }

    public override string ToString()
    {
        string text = _text.ToString();
        // The longest first: a folder before the user name in it.
        foreach (var (secret, shown) in _hidden.OrderByDescending(h => h.Secret.Length))
            text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(secret)}(?!\w)", shown.Replace("$", "$$"), RegexOptions.IgnoreCase);
        return text;
    }

    /// <summary>Writes the report as bug-date-time.txt in <paramref name="folder"/>, never over an earlier one. Returns its path.</summary>
    public string Save(string folder, DateTime now)
    {
        Directory.CreateDirectory(folder);
        string name = $"bug-{now:yyyy-MM-dd-HHmmss}", path = Path.Combine(folder, name + ".txt");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name}-{i}.txt");
        File.WriteAllText(path, ToString());
        return path;
    }

    /// <summary>The last lines of a log, which may still be open for writing.</summary>
    public static IEnumerable<string> Tail(string path, int lines)
    {
        if (!File.Exists(path)) return [];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        bool cut = file.Length > MostRead;
        if (cut) file.Seek(-MostRead, SeekOrigin.End);
        using var reader = new StreamReader(file);
        if (cut) reader.ReadLine(); // the rest of a line
        var last = new Queue<string>();
        while (reader.ReadLine() is { } line)
        {
            last.Enqueue(line);
            if (last.Count > lines) last.Dequeue();
        }
        return last;
    }

    /// <summary>
    /// A log line that repeats chat: RynthAi's "[BuffChat] ... text='...'", which logs all of it while a
    /// buff is cast, or any line with quoted speech (Joe says, "..."; You tell Joe, "...").
    /// </summary>
    public static bool QuotesChat(string line) => ChatInLog().IsMatch(line);

    [GeneratedRegex(@"\[BuffChat\].*\btext='|\b(says?|think|tells?|shouts?|whispers?|yells?)\b[^""]{0,60}, ?""", RegexOptions.IgnoreCase)]
    private static partial Regex ChatInLog();

    /// <summary>The game's own messages may go in a report; what people say (speech, tells, channels) may not.</summary>
    public static bool MayInclude(ChatLine line) =>
        string.IsNullOrEmpty(line.Sender) && string.IsNullOrEmpty(line.Channel)
        && (line.Type == ChatMessageType.Broadcast || ChatCategories.Of(line) is ChatCategory.System or ChatCategory.Combat or ChatCategory.Magic);
}
