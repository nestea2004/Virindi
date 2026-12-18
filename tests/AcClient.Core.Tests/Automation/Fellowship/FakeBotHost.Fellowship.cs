using AcClient.Core.World.Social;

namespace AcClient.Core.Tests.Automation;

/// <summary>The fake game's fellowship, experience and log-out (see FellowshipHost.cs).</summary>
public sealed partial class FakeBotHost
{
    public Fellowship? SocialFellowship { get; set; }
    public void SocialRecruit(uint guid) => Sent.Add($"Recruit {guid:X}");
    public void SocialFellowshipSay(string text) => Sent.Add($"Fellow {text}");
    public long SocialTotalXp { get; set; }
    public int SocialLevel { get; set; }
    public long? SocialXpToNextLevel { get; set; }
    public void SocialLogOut(string reason) { Sent.Add($"LogOut {reason}"); SocialLoggingOut = true; }
    public bool SocialLoggingOut { get; set; }

    /// <summary>A tell to the player.</summary>
    public void TellMe(string from, string text, uint? guid = null) =>
        Say(new AcClient.Core.Messages.ChatLine(AcClient.Core.Messages.ChatMessageType.Tell, from, text, "Tell", SenderGuid: guid));

    /// <summary>A line on the fellowship channel.</summary>
    public void FellowSays(string from, string text) =>
        Say(new AcClient.Core.Messages.ChatLine(AcClient.Core.Messages.ChatMessageType.Fellowship, from, text, "Fellowship"));
}
