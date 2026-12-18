using AcClient.Core.Session;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Social;

/// <summary>Adds the fellowship frame and the friends window to a HUD and wires them to the chat.</summary>
public static class SocialFrames
{
    /// <summary>
    /// Pins a <see cref="PartyFrame"/> to the top-left of <paramref name="root"/> at
    /// <paramref name="partyOffset"/> (under the player frame), adds the <see cref="SocialWindow"/>
    /// (O toggles it), and makes clicks on names in either start a tell in <paramref name="chat"/>.
    /// </summary>
    public static (PartyFrame Party, SocialWindow Social) Attach(Control root, GameClient client, ChatFrame chat, Vector2 partyOffset)
    {
        var party = new PartyFrame(client);
        party.AnchorLeft = party.AnchorRight = party.AnchorTop = party.AnchorBottom = 0;
        party.OffsetLeft = party.OffsetRight = partyOffset.X;
        party.OffsetTop = party.OffsetBottom = partyOffset.Y;
        party.GrowHorizontal = party.GrowVertical = Control.GrowDirection.End;
        root.AddChild(party);

        var friends = new SocialWindow(client);
        root.AddChild(friends);

        party.TellRequested += chat.StartTell;
        friends.TellRequested += chat.StartTell;
        chat.Commands.FriendsWindowRequested += () => friends.Open(SocialWindow.Page.Friends);
        return (party, friends);
    }
}
