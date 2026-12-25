namespace AcClient.Core.World.Quests;

/// <summary>
/// Whether chat shows the quest stamp lines a <c>/myquests</c> brings (often hundreds). Metas and
/// plugins ask for that list all the time, so its lines are left out unless the player typed the
/// command, or has chosen to always see them. The journal and plugins read them either way.
/// </summary>
public sealed class QuestStampFilter
{
    /// <summary>How long after typing the command its answer is shown.</summary>
    public static readonly TimeSpan AskedWindow = TimeSpan.FromSeconds(10);

    private DateTimeOffset? _asked;

    /// <summary>Whether a typed line asks the server for the quest list.</summary>
    public static bool IsRequest(string text)
    {
        text = text.Trim();
        return text.Length > 1 && text[0] is '/' or '@' && text[1..].Equals("myquests", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The player sent a line of their own from the chat box.</summary>
    public void PlayerTyped(string text, DateTimeOffset now)
    {
        if (IsRequest(text)) _asked = now;
    }

    /// <summary>
    /// Whether to leave a quest stamp line out of chat. <paramref name="ours"/>: it answers the
    /// journal's own refresh, which even <paramref name="showAll"/> doesn't show.
    /// </summary>
    public bool Hides(bool ours, bool showAll, DateTimeOffset now) =>
        !(_asked is { } at && now - at < AskedWindow) && (ours || !showAll);
}
