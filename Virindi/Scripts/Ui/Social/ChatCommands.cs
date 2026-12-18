using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Social;

namespace Virindi.Ui.Social;

/// <summary>
/// Turns a line of chat input into what the server should hear: speech, emotes, tells and replies,
/// group channels, TurbineChat rooms, friends, squelches and fellowship management. Feedback
/// (usage lines, "no one to reply to") goes to <see cref="Notice"/>. Main thread.
/// </summary>
public sealed class ChatCommands
{
    private readonly GameClient _client;
    private readonly HashSet<string> _squelched = new(StringComparer.OrdinalIgnoreCase);

    public ChatCommands(GameClient client) => _client = client;

    /// <summary>Local feedback to show in the chat log.</summary>
    public event Action<ChatLine>? Notice;
    /// <summary>"/clear": empty the log.</summary>
    public event Action? ClearRequested;
    /// <summary>"/timestamps": toggle timestamps.</summary>
    public event Action? TimestampsToggled;

    /// <summary>"/logout" (/camp, /charsel): back to character select.</summary>
    public event Action? LogoutRequested;
    /// <summary>"/friends" with no name: show the friends window.</summary>
    public event Action? FriendsWindowRequested;

    /// <summary>"/lt ...": the LifeTank macro's commands (null when the macro isn't running in this client).</summary>
    public Action<string>? LifeTankCommand { get; set; }

    /// <summary>Who "/r" replies to: the sender of the last tell.</summary>
    public string? ReplyTarget { get; set; }

    /// <summary>Call for every incoming line: remembers tell senders for "/r".</summary>
    public void NoteIncoming(ChatLine line)
    {
        if (line.Sender != "" && (line.Channel == "Tell" || line.Type is ChatMessageType.Tell)) ReplyTarget = line.Sender;
    }

    /// <summary>True for lines whose sender the player has squelched (here or on the server).</summary>
    public bool IsSquelched(string sender) =>
        sender != "" && (_squelched.Contains(sender) || _client.Social.Squelched.Contains(sender, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Handles one line of chat input. Returns false only for blank input; everything else is
    /// either sent or answered with a notice.
    /// </summary>
    public bool TryHandle(string input)
    {
        // VirindiTank and UtilityBelt lines ("/vt opt set ...", "/ub mexec ...") go to LifeTank's meta runner.
        string first = input.TrimStart().Split(' ', 2)[0].ToLowerInvariant();
        // and Mag-Tools lines ("/mt use ...") to its commands (a LifeTank command handler for "mt").
        if (first is "/vt" or "/vtank" or "/ub" or "/utilitybelt" or "/mt" or "/magtools" && LifeTankCommand is { } lifeTank)
        {
            string rest = input.TrimStart()[first.Length..].Trim();
            lifeTank((first.StartsWith("/v") ? "vt " : first.StartsWith("/u") ? "ub " : "mt ") + rest);
            return true;
        }
        if (ChatCommand.Parse(input) is not { } command) return false;
        try
        {
            Run(command);
        }
        catch (InvalidOperationException)
        {
            Say("You are not connected.");
        }
        return true;
    }

    private void Run(ChatCommand c)
    {
        var social = _client.Social;
        switch (c.Kind)
        {
            case ChatCommandKind.Say: _client.Say(c.Text); break;
            case ChatCommandKind.Emote: _client.SendAction(s => ChatMessages.Emote(s, c.Text)); break;
            case ChatCommandKind.SoulEmote: _client.SendAction(s => ChatMessages.SoulEmote(s, c.Text)); break;
            case ChatCommandKind.Tell:
                _client.Tell(c.Target, c.Text);
                ReplyTarget ??= c.Target;
                break;
            case ChatCommandKind.Reply:
                if (ReplyTarget is { } target) _client.Tell(target, c.Text);
                else Say("No one has sent you a tell to reply to.");
                break;

            case ChatCommandKind.Group when c.Channel == GroupChannel.Allegiance && social.Channels.Allegiance != 0:
                // With TurbineChat, allegiance chat is a room of its own.
                SendRoom(TurbineRoom.Allegiance, social.Channels.Allegiance, c.Text);
                break;
            case ChatCommandKind.Group:
                if (c.Channel == GroupChannel.Fellowship && social.Fellowship is null) { Say("You are not in a fellowship."); break; }
                _client.SendAction(s => ChatMessages.ChannelSend(s, c.Channel, c.Text));
                break;
            case ChatCommandKind.Room:
            {
                uint id = social.Channels.IdOf(c.Room);
                if (id == 0) Say(c.Room == TurbineRoom.Society ? "You do not belong to a society." : "That channel is not available.");
                else SendRoom(c.Room, id, c.Text);
                break;
            }

            case ChatCommandKind.FriendsList:
                FriendsWindowRequested?.Invoke();
                var friends = social.Friends;
                Say(friends.Count == 0 ? "Your friends list is empty."
                    : "Friends: " + string.Join(", ", friends.Select(f => f.Online ? $"{f.Name} (online)" : f.Name)));
                break;
            case ChatCommandKind.FriendAdd: _client.SendAction(s => ChatMessages.AddFriend(s, c.Target)); break;
            case ChatCommandKind.FriendRemove:
                if (social.FindFriend(c.Target) is { } friend) _client.SendAction(s => ChatMessages.RemoveFriend(s, friend.Guid));
                else Say($"{c.Target} is not on your friends list.");
                break;

            case ChatCommandKind.Squelch:
                _squelched.Add(c.Target);
                _client.SendAction(s => ChatMessages.Squelch(s, true, 0, c.Target));
                Say($"You squelch {c.Target}.");
                break;
            case ChatCommandKind.Unsquelch:
                _squelched.Remove(c.Target);
                _client.SendAction(s => ChatMessages.Squelch(s, false, 0, c.Target));
                Say($"You unsquelch {c.Target}.");
                break;

            case ChatCommandKind.FellowshipCreate: _client.SendAction(s => ChatMessages.FellowshipCreate(s, c.Target)); break;
            case ChatCommandKind.FellowshipQuit: _client.SendAction(s => ChatMessages.FellowshipQuit(s, disband: false)); break;
            case ChatCommandKind.FellowshipDisband: _client.SendAction(s => ChatMessages.FellowshipQuit(s, disband: true)); break;
            case ChatCommandKind.FellowshipInvite:
                if (FindPlayer(c.Target) is { } invitee) _client.SendAction(s => ChatMessages.FellowshipRecruit(s, invitee));
                else Say($"{c.Target} is not near enough to invite.");
                break;
            case ChatCommandKind.FellowshipDismiss:
                if (social.Fellowship?.Find(c.Target) is { } fellow) _client.SendAction(s => ChatMessages.FellowshipDismiss(s, fellow.Guid));
                else Say($"{c.Target} is not in your fellowship.");
                break;

            case ChatCommandKind.Clear: ClearRequested?.Invoke(); break;
            case ChatCommandKind.Timestamps: TimestampsToggled?.Invoke(); break;
            case ChatCommandKind.Logout:
                if (LogoutRequested is null) Say("You can't log out from here.");
                else LogoutRequested();
                break;
            case ChatCommandKind.LifeTank:
                if (LifeTankCommand is null) Say("LifeTank is not available here.");
                else LifeTankCommand(c.Text);
                break;
            default: Say(c.Text); break; // help, usage, unknown
        }
    }

    /// <summary>Starts a tell to <paramref name="name"/> from a click: the text to put in the input line.</summary>
    public static string TellPrefix(string name) => $"/t {name}, ";

    private void SendRoom(TurbineRoom room, uint id, string text) =>
        _client.SendMessage(ChatMessages.TurbineChat(_client.Social.NextTurbineContext(), id, room, _client.PlayerGuid ?? 0, text));

    /// <summary>A player the client knows of by name (for invitations, which go by guid).</summary>
    private uint? FindPlayer(string name)
    {
        try
        {
            return _client.Objects.Values.ToList()
                .FirstOrDefault(o => o.IsPlayer && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))?.Guid;
        }
        catch (InvalidOperationException)
        {
            return null; // the network thread changed the table mid-copy
        }
    }

    private void Say(string text) => Notice?.Invoke(new ChatLine(ChatMessageType.System, "", text));
}
