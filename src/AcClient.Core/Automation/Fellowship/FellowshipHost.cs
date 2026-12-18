using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Character;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation;

/// <summary>What the social and control side of the macro (fellowship, stats, safety) needs of the game.</summary>
public partial interface IBotHost
{
    /// <summary>The player's fellowship (an immutable snapshot, replaced on each change), or null.</summary>
    Fellowship? SocialFellowship { get; }

    /// <summary>Invites a player into the player's fellowship.</summary>
    void SocialRecruit(uint guid);

    /// <summary>Says <paramref name="text"/> on the fellowship channel.</summary>
    void SocialFellowshipSay(string text);

    /// <summary>Total experience earned by the character.</summary>
    long SocialTotalXp { get; }

    /// <summary>The character's level (0 until known).</summary>
    int SocialLevel { get; }

    /// <summary>Experience still needed for the next level; null when unknown (no level table) or at max level.</summary>
    long? SocialXpToNextLevel { get; }

    /// <summary>Logs the character out to character select (never closes the game).</summary>
    void SocialLogOut(string reason);

    /// <summary>True between asking to log out and the server confirming it.</summary>
    bool SocialLoggingOut { get; }
}

public sealed partial class GameClientBotHost
{
    /// <summary>The level table (from the portal dat) for "experience to next level"; set by the UI.</summary>
    public Func<CharacterRules?>? SocialXpRules { get; set; }

    /// <summary>
    /// How the UI logs out to character select (so it can switch screens); when null the client is
    /// asked directly.
    /// </summary>
    public Action? SocialLogoutHandler { get; set; }

    public Fellowship? SocialFellowship => _client.Social.Fellowship;

    public void SocialRecruit(uint guid) => _client.SendAction(s => ChatMessages.FellowshipRecruit(s, guid));

    public void SocialFellowshipSay(string text) => _client.SendAction(s => ChatMessages.ChannelSend(s, GroupChannel.Fellowship, text));

    public long SocialTotalXp => _client.Character.TotalXp;

    public int SocialLevel => _client.Character.Level != 0 ? _client.Character.Level : _client.Sheet.Level;

    public long? SocialXpToNextLevel
    {
        get
        {
            if (SocialXpRules?.Invoke() is not { } rules) return null;
            var (into, span) = rules.LevelProgress(_client.Character);
            return span <= 0 ? null : span - into;
        }
    }

    public bool SocialLoggingOut => _client.LoggingOut;

    public void SocialLogOut(string reason)
    {
        Notify("Logging out: " + reason);
        if (SocialLogoutHandler is { } handler) { handler(); return; }
        if (_client.LoggingOut || _client.Stage != ClientStage.InWorld) return;
        _ = LogOutQuietly();
    }

    private async Task LogOutQuietly()
    {
        try { await _client.LogOutToCharacterSelectAsync(); }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or IOException or OperationCanceledException) { }
    }
}
