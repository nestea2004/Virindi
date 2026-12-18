namespace AcClient.Core.Automation.MagTools.Macros;

/// <summary>
/// Chat lines waiting to be run, one at a time and a little apart, as if the player typed them:
/// server commands, emotes and chat, and "/mt", "/vt", "/ub" and "/lt" lines, which the chat box
/// hands to their handlers (through <see cref="IBotHost.NavChat"/>).
/// </summary>
public sealed class CommandQueue
{
    private readonly Queue<(string Line, DateTime NotBefore)> _lines = new();
    private DateTime _next;

    public int Count => _lines.Count;

    /// <summary>Queues <paramref name="lines"/>, the first not before <paramref name="notBefore"/>.</summary>
    public void Add(IEnumerable<string> lines, DateTime notBefore)
    {
        foreach (var line in lines)
            if (!string.IsNullOrWhiteSpace(line)) _lines.Enqueue((line.Trim(), notBefore));
    }

    public void Clear() => _lines.Clear();

    /// <summary>Sends the next line when its time has come; <paramref name="spacing"/> apart.</summary>
    public string? Pump(BotContext ctx, TimeSpan spacing)
    {
        if (_lines.Count == 0 || ctx.Now < _next || ctx.Now < _lines.Peek().NotBefore) return null;
        var (line, _) = _lines.Dequeue();
        _next = ctx.Now + spacing;
        ctx.Host.NavChat(line);
        return line;
    }
}

/// <summary>Spots the player entering the world: a new player guid, and when the world has had time to arrive.</summary>
public sealed class LoginWatch
{
    private uint? _guid;

    /// <summary>When the current character entered the world, or null when not in it.</summary>
    public DateTime? EnteredAt { get; private set; }

    /// <summary>True on the tick the player first appears (a login, or a different character).</summary>
    public bool Update(BotContext ctx)
    {
        var guid = ctx.Host.PlayerGuid;
        if (guid == _guid) return false;
        _guid = guid;
        EnteredAt = guid is null ? null : ctx.Now;
        return guid is not null;
    }
}
