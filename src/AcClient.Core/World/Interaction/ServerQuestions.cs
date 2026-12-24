using System.Globalization;
using System.Text.RegularExpressions;

namespace AcClient.Core.World.Interaction;

/// <summary>The server's kinds of yes/no question (ConfirmationType).</summary>
public enum QuestionKind : uint
{
    Undefined = 0, SwearAllegiance = 1, AlterSkill = 2, AlterAttribute = 3, Fellowship = 4, Craft = 5, Augmentation = 6, YesNo = 7,
}

/// <summary>
/// A yes/no question from the server (game event 0x0274: kind, context, text). For a craft
/// question (tinkering, imbuing, cooking...) <see cref="Tool"/> and <see cref="Target"/> are the
/// items the player last used one on the other, since the server's question doesn't name them.
/// </summary>
public sealed partial record ServerQuestion(QuestionKind Kind, uint Context, string Text, uint Tool = 0, uint Target = 0)
{
    [GeneratedRegex(@"(?<p>\d+(?:\.\d+)?) percent chance", RegexOptions.IgnoreCase)]
    private static partial Regex ChanceText();

    /// <summary>The chance of success the server gave ("...you have a 67 percent chance to succeed."), or null.</summary>
    public double? Chance =>
        ChanceText().Match(Text) is { Success: true } m && double.TryParse(m.Groups["p"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)
            ? Math.Clamp(p, 0, 100) : null;

    /// <summary>
    /// What to ask the player. For allegiance and fellowship the server sends only the other
    /// player's name; the rest are worded by the server.
    /// </summary>
    public string Prompt => Kind switch
    {
        QuestionKind.SwearAllegiance when Text != "" => $"{Text} wants to swear allegiance to you. Accept?",
        QuestionKind.Fellowship when Text != "" => $"{Text} has invited you to join a fellowship. Accept?",
        _ when Text != "" => Text,
        QuestionKind.AlterSkill => "Change this skill?",
        QuestionKind.AlterAttribute => "Change this attribute?",
        QuestionKind.Augmentation => "Gain this augmentation? It can't be undone.",
        _ => "Are you sure?",
    };

    /// <summary>A title for the question's window.</summary>
    public string Title => Kind switch
    {
        QuestionKind.SwearAllegiance => "Allegiance",
        QuestionKind.Fellowship => "Fellowship",
        QuestionKind.AlterSkill => "Skills",
        QuestionKind.AlterAttribute => "Attributes",
        QuestionKind.Augmentation => "Augmentation",
        QuestionKind.Craft => "Crafting",
        _ => "",
    };
}

/// <summary>
/// The server's open yes/no questions. Each is open from the request until someone answers it
/// (the player, or an automation such as Mag-Tools' auto-confirm) or the server withdraws it
/// (ConfirmationDone, 0x0276). Thread-safe; the events come on the thread that caused them.
/// </summary>
public sealed class ServerQuestions
{
    public const uint RequestEvent = 0x0274, ResponseAction = 0x0275, DoneEvent = 0x0276;

    private readonly object _lock = new();
    private readonly List<ServerQuestion> _open = new();

    /// <summary>A question arrived.</summary>
    public event Action<ServerQuestion>? Asked;
    /// <summary>A question was answered or withdrawn.</summary>
    public event Action<ServerQuestion>? Closed;

    public IReadOnlyList<ServerQuestion> Open { get { lock (_lock) return _open.ToList(); } }

    public bool IsOpen(ServerQuestion q) { lock (_lock) return _open.Contains(q); }

    public void Ask(ServerQuestion q)
    {
        ServerQuestion? replaced;
        lock (_lock)
        {
            // A new question of the same kind and context replaces the old one.
            replaced = _open.Find(o => o.Kind == q.Kind && o.Context == q.Context);
            if (replaced is not null) _open.Remove(replaced);
            _open.Add(q);
        }
        if (replaced is not null) Closed?.Invoke(replaced);
        Asked?.Invoke(q);
    }

    /// <summary>Closes the question with this kind and context, if one is open.</summary>
    public ServerQuestion? Close(uint kind, uint context)
    {
        ServerQuestion? q;
        lock (_lock)
        {
            q = _open.Find(o => (uint)o.Kind == kind && o.Context == context);
            if (q is not null) _open.Remove(q);
        }
        if (q is not null) Closed?.Invoke(q);
        return q;
    }

    /// <summary>Forgets every question (a new login).</summary>
    public void Clear()
    {
        List<ServerQuestion> was;
        lock (_lock) { was = _open.ToList(); _open.Clear(); }
        foreach (var q in was) Closed?.Invoke(q);
    }

    /// <summary>Reads a request (after the game event header).</summary>
    public static ServerQuestion Read(ref Net.PacketReader r)
    {
        var kind = (QuestionKind)r.ReadUInt32();
        uint context = r.ReadUInt32();
        return new ServerQuestion(kind, context, r.Remaining >= 2 ? r.ReadString16L() : "");
    }
}
