using AcClient.Core.Messages;

namespace AcClient.Core.World.Social;

public enum ChatCommandKind
{
    /// <summary>Plain text, /say, or an @command for the server.</summary>
    Say,
    Emote,
    SoulEmote,
    Tell,
    Reply,
    /// <summary>A group channel: fellowship, allegiance, patron, vassals, monarch, co-vassals.</summary>
    Group,
    /// <summary>A TurbineChat room: general, trade, LFG, roleplay, society, olthoi.</summary>
    Room,
    FriendsList,
    FriendAdd,
    FriendRemove,
    Squelch,
    Unsquelch,
    FellowshipCreate,
    FellowshipQuit,
    FellowshipDisband,
    FellowshipInvite,
    FellowshipDismiss,
    Clear,
    Timestamps,
    /// <summary>"/logout" (also /camp, /charsel): log the character out to character select.</summary>
    Logout,
    Help,
    /// <summary>"/lt ..." (also /lifetank): a LifeTank macro command; <see cref="ChatCommand.Text"/> is everything after the verb.</summary>
    LifeTank,
    /// <summary>A known command used wrongly: <see cref="ChatCommand.Text"/> is the usage line.</summary>
    Usage,
    /// <summary>An unknown /command.</summary>
    Unknown,
}

/// <summary>A parsed chat input line.</summary>
public sealed record ChatCommand(ChatCommandKind Kind, string Text = "", string Target = "",
    GroupChannel Channel = 0, TurbineRoom Room = TurbineRoom.None)
{
    public const string HelpText =
        "Chat: /say, /e (/me), /tell name, msg, /r msg, /f fellowship, /a allegiance, /p patron, /v vassals, /m monarch, /c co-vassals, "
        + "/general /trade /lfg /roleplay /society /olthoi, /friends [add|remove name], /squelch name, /unsquelch name, "
        + "/fs create|quit|disband|invite|dismiss, /timestamps, /clear, /logout (to character select), /lt (the LifeTank macro: /lt help). @commands go to the server.";

    private static readonly Dictionary<string, GroupChannel> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["f"] = GroupChannel.Fellowship, ["fellow"] = GroupChannel.Fellowship,
        ["a"] = GroupChannel.Allegiance, ["allegiance"] = GroupChannel.Allegiance,
        ["p"] = GroupChannel.Patron, ["patron"] = GroupChannel.Patron,
        ["v"] = GroupChannel.Vassals, ["vassals"] = GroupChannel.Vassals,
        ["m"] = GroupChannel.Monarch, ["monarch"] = GroupChannel.Monarch,
        ["c"] = GroupChannel.CoVassals, ["covassals"] = GroupChannel.CoVassals,
    };

    private static readonly Dictionary<string, TurbineRoom> Rooms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["general"] = TurbineRoom.General, ["gen"] = TurbineRoom.General,
        ["trade"] = TurbineRoom.Trade,
        ["lfg"] = TurbineRoom.Lfg,
        ["roleplay"] = TurbineRoom.Roleplay, ["rp"] = TurbineRoom.Roleplay,
        ["society"] = TurbineRoom.Society,
        ["olthoi"] = TurbineRoom.Olthoi,
    };

    /// <summary>Parses one line of chat input; null when it is blank.</summary>
    public static ChatCommand? Parse(string input)
    {
        string text = input.Trim();
        if (text == "") return null;
        if (text[0] != '/') return new ChatCommand(ChatCommandKind.Say, text);

        int space = text.IndexOf(' ');
        string verb = (space < 0 ? text[1..] : text[1..space]).ToLowerInvariant();
        string rest = space < 0 ? "" : text[(space + 1)..].Trim();

        ChatCommand NeedsText(ChatCommandKind kind, string usage, GroupChannel channel = 0, TurbineRoom room = TurbineRoom.None) =>
            rest == "" ? new ChatCommand(ChatCommandKind.Usage, usage) : new ChatCommand(kind, rest, "", channel, room);

        if (Groups.TryGetValue(verb, out var group)) return NeedsText(ChatCommandKind.Group, $"Usage: /{verb} message", group);
        if (Rooms.TryGetValue(verb, out var room)) return NeedsText(ChatCommandKind.Room, $"Usage: /{verb} message", room: room);

        switch (verb)
        {
            case "s" or "say": return NeedsText(ChatCommandKind.Say, "Usage: /say message");
            case "e" or "me" or "em" or "emote": return NeedsText(ChatCommandKind.Emote, "Usage: /e waves");
            case "se" or "soulemote": return NeedsText(ChatCommandKind.SoulEmote, "Usage: /se waves");
            case "r" or "reply": return NeedsText(ChatCommandKind.Reply, "Usage: /r message");
            case "t" or "tell" or "w" or "whisper":
            {
                int comma = rest.IndexOf(',');
                string target = comma < 0 ? "" : rest[..comma].Trim();
                string message = comma < 0 ? "" : rest[(comma + 1)..].Trim();
                return target == "" || message == ""
                    ? new ChatCommand(ChatCommandKind.Usage, "Usage: /tell name, message")
                    : new ChatCommand(ChatCommandKind.Tell, message, target);
            }
            case "friends" or "friend":
                return ParseSub(rest, "Usage: /friends [add|remove] name", ChatCommandKind.FriendsList, new()
                {
                    ["add"] = ChatCommandKind.FriendAdd,
                    ["remove"] = ChatCommandKind.FriendRemove, ["del"] = ChatCommandKind.FriendRemove,
                }, needsName: ["add", "remove", "del"]);
            case "squelch": return rest == "" ? new ChatCommand(ChatCommandKind.Usage, "Usage: /squelch name") : new ChatCommand(ChatCommandKind.Squelch, "", rest);
            case "unsquelch": return rest == "" ? new ChatCommand(ChatCommandKind.Usage, "Usage: /unsquelch name") : new ChatCommand(ChatCommandKind.Unsquelch, "", rest);
            case "fs" or "fellowship":
                return ParseSub(rest, "Usage: /fs create name | quit | disband | invite name | dismiss name", null, new()
                {
                    ["create"] = ChatCommandKind.FellowshipCreate,
                    ["quit"] = ChatCommandKind.FellowshipQuit, ["leave"] = ChatCommandKind.FellowshipQuit,
                    ["disband"] = ChatCommandKind.FellowshipDisband,
                    ["invite"] = ChatCommandKind.FellowshipInvite, ["recruit"] = ChatCommandKind.FellowshipInvite,
                    ["dismiss"] = ChatCommandKind.FellowshipDismiss, ["kick"] = ChatCommandKind.FellowshipDismiss,
                }, needsName: ["create", "invite", "recruit", "dismiss", "kick"]);
            case "clear": return new ChatCommand(ChatCommandKind.Clear);
            case "logout" or "logoff" or "camp" or "charsel": return new ChatCommand(ChatCommandKind.Logout);
            case "timestamps" or "ts": return new ChatCommand(ChatCommandKind.Timestamps);
            case "help" or "?": return new ChatCommand(ChatCommandKind.Help, HelpText);
            case "lt" or "lifetank": return new ChatCommand(ChatCommandKind.LifeTank, rest);
            default: return new ChatCommand(ChatCommandKind.Unknown, $"Unknown command /{verb}. Type /help for the list.");
        }
    }

    /// <summary>"sub name..." forms; with no sub-command gives <paramref name="bare"/> (or the usage line).</summary>
    private static ChatCommand ParseSub(string rest, string usage, ChatCommandKind? bare,
        Dictionary<string, ChatCommandKind> subs, string[] needsName)
    {
        if (rest == "") return bare is { } b ? new ChatCommand(b) : new ChatCommand(ChatCommandKind.Usage, usage);
        int space = rest.IndexOf(' ');
        string sub = (space < 0 ? rest : rest[..space]).ToLowerInvariant();
        string name = space < 0 ? "" : rest[(space + 1)..].Trim();
        if (!subs.TryGetValue(sub, out var kind)) return new ChatCommand(ChatCommandKind.Usage, usage);
        if (needsName.Contains(sub) && name == "") return new ChatCommand(ChatCommandKind.Usage, usage);
        return new ChatCommand(kind, "", name);
    }
}

/// <summary>What a chat line is about, for filter tabs and colours.</summary>
[Flags]
public enum ChatCategory
{
    None = 0,
    Speech = 1 << 0,
    Emote = 1 << 1,
    Tell = 1 << 2,
    Fellowship = 1 << 3,
    Allegiance = 1 << 4,
    General = 1 << 5,
    Trade = 1 << 6,
    Lfg = 1 << 7,
    Roleplay = 1 << 8,
    Society = 1 << 9,
    System = 1 << 10,
    Combat = 1 << 11,
    Magic = 1 << 12,

    Rooms = General | Trade | Lfg | Roleplay | Society,
    All = (1 << 13) - 1,
}

public static class ChatCategories
{
    /// <summary>Sorts a line into one category, by channel name first, then by message type.</summary>
    public static ChatCategory Of(ChatLine line)
    {
        switch (line.Channel)
        {
            case "Tell": return ChatCategory.Tell;
            case "Fellowship": return ChatCategory.Fellowship;
            case "Allegiance" or "Patron" or "Vassals" or "Monarch" or "Co-Vassals": return ChatCategory.Allegiance;
            case "General": return ChatCategory.General;
            case "Trade": return ChatCategory.Trade;
            case "LFG": return ChatCategory.Lfg;
            case "Roleplay": return ChatCategory.Roleplay;
            case "Society" or "Olthoi": return ChatCategory.Society;
        }
        return line.Type switch
        {
            ChatMessageType.Speech or ChatMessageType.Broadcast => ChatCategory.Speech,
            ChatMessageType.Emote => ChatCategory.Emote,
            ChatMessageType.Tell or ChatMessageType.OutgoingTell or ChatMessageType.AdminTell => ChatCategory.Tell,
            ChatMessageType.Fellowship => ChatCategory.Fellowship,
            ChatMessageType.Allegiance => ChatCategory.Allegiance,
            ChatMessageType.Channel or ChatMessageType.ChannelSend or ChatMessageType.AllChannels
                or ChatMessageType.Social or ChatMessageType.SocialSend => ChatCategory.General,
            ChatMessageType.Combat or ChatMessageType.CombatEnemy or ChatMessageType.CombatSelf => ChatCategory.Combat,
            ChatMessageType.Magic or ChatMessageType.Spellcasting => ChatCategory.Magic,
            _ => ChatCategory.System,
        };
    }

    /// <summary>Names for the filter editor, in display order.</summary>
    public static readonly (ChatCategory Category, string Name)[] Named =
    {
        (ChatCategory.Speech, "Speech"), (ChatCategory.Emote, "Emotes"), (ChatCategory.Tell, "Tells"),
        (ChatCategory.Fellowship, "Fellowship"), (ChatCategory.Allegiance, "Allegiance"),
        (ChatCategory.General, "General"), (ChatCategory.Trade, "Trade"), (ChatCategory.Lfg, "LFG"),
        (ChatCategory.Roleplay, "Roleplay"), (ChatCategory.Society, "Society"),
        (ChatCategory.System, "System"), (ChatCategory.Combat, "Combat"), (ChatCategory.Magic, "Magic"),
    };
}
