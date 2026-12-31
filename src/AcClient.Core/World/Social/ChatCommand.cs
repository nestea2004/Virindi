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
    /// <summary>A game action for the server (<see cref="ChatCommand.Message"/>): @age, @lifestone, @house recall ...</summary>
    Server,
    /// <summary>
    /// A command the client answers itself: <see cref="ChatCommand.Target"/> says which ("chat",
    /// "filter", "log" ...), <see cref="ChatCommand.Text"/> holds its arguments.
    /// </summary>
    Local,
    /// <summary>A standard emote (*wave*): <see cref="ChatCommand.Motion"/> is its motion.</summary>
    Gesture,
}

/// <summary>A parsed chat input line.</summary>
public sealed record ChatCommand(ChatCommandKind Kind, string Text = "", string Target = "",
    GroupChannel Channel = 0, TurbineRoom Room = TurbineRoom.None)
{
    /// <summary>For <see cref="ChatCommandKind.Server"/>: the game action, built with its sequence number.</summary>
    public Func<uint, GameMessage>? Message { get; init; }
    /// <summary>For <see cref="ChatCommandKind.Gesture"/>: the motion command.</summary>
    public uint Motion { get; init; }

    public const string HelpText =
        "Commands start with @ or /. Topics: @help chatting, channels, emote, squelch, text, status, death, house, allegiance, friends. "
        + "Everything: @commands. Virindi's own: /timestamps, /logout, /bug what went wrong (saves a report in Documents), /lt (LifeTank), /vt, /ub, /mt. Anything else goes to the server.";

    private static readonly Dictionary<string, GroupChannel> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["f"] = GroupChannel.Fellowship, ["fellow"] = GroupChannel.Fellowship,
        ["a"] = GroupChannel.Allegiance, ["guild"] = GroupChannel.Allegiance, ["gu"] = GroupChannel.Allegiance,
        ["p"] = GroupChannel.Patron, ["patron"] = GroupChannel.Patron,
        ["v"] = GroupChannel.Vassals, ["vassals"] = GroupChannel.Vassals,
        ["m"] = GroupChannel.Monarch, ["monarch"] = GroupChannel.Monarch,
        ["c"] = GroupChannel.CoVassals, ["covassals"] = GroupChannel.CoVassals,
    };

    private static readonly Dictionary<string, TurbineRoom> Rooms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["general"] = TurbineRoom.General, ["gen"] = TurbineRoom.General, ["cg"] = TurbineRoom.General,
        ["trade"] = TurbineRoom.Trade, ["ct"] = TurbineRoom.Trade,
        ["lfg"] = TurbineRoom.Lfg, ["clfg"] = TurbineRoom.Lfg,
        ["roleplay"] = TurbineRoom.Roleplay, ["crp"] = TurbineRoom.Roleplay,
        ["society"] = TurbineRoom.Society, ["soc"] = TurbineRoom.Society,
        ["olthoi"] = TurbineRoom.Olthoi, ["o"] = TurbineRoom.Olthoi,
    };

    /// <summary>Parses one line of chat input; null when it is blank.</summary>
    public static ChatCommand? Parse(string input)
    {
        string text = input.Trim();
        if (text == "") return null;
        // The standard emotes: *wave*.
        if (GameCommands.Gesture(text) is { } motion) return new ChatCommand(ChatCommandKind.Gesture, text) { Motion = motion };
        // "; text" and ": text" emote, as @e does (":)" and the like stay speech).
        if (text[0] is ';' or ':' && text.Length > 1 && (text[1] == ' ' || char.IsLetter(text[1])))
            return text[1..].Trim() is { Length: > 0 } emote ? new ChatCommand(ChatCommandKind.Emote, emote) : null;
        // The retail client takes @ and / alike.
        if (text[0] is not ('/' or '@') || text.Length == 1) return new ChatCommand(ChatCommandKind.Say, text);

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
            case "r" or "reply" or "rp": return NeedsText(ChatCommandKind.Reply, "Usage: @reply message");
            case "rt" or "retell": return rest == "" ? new ChatCommand(ChatCommandKind.Usage, "Usage: @retell message") : Local("retell", rest);
            case "mr": return rest == "" ? new ChatCommand(ChatCommandKind.Usage, "Usage: @mr message") : Local("mr", rest);
            case "pr": return rest == "" ? new ChatCommand(ChatCommandKind.Usage, "Usage: @pr message") : Local("pr", rest);
            case "t" or "tell" or "w" or "whisper" or "send":
            {
                int comma = rest.IndexOf(',');
                string target = comma < 0 ? "" : rest[..comma].Trim();
                string message = comma < 0 ? "" : rest[(comma + 1)..].Trim();
                return target == "" || message == ""
                    ? new ChatCommand(ChatCommandKind.Usage, "Usage: /tell name, message")
                    : new ChatCommand(ChatCommandKind.Tell, message, target);
            }
            case "friends" or "friend" when rest.Equals("online", StringComparison.OrdinalIgnoreCase): return Local("friends-online");
            case "friends" or "friend" when rest.Equals("old", StringComparison.OrdinalIgnoreCase): return Local("friends-old");
            case "friends" or "friend" when rest.Equals("remove -all", StringComparison.OrdinalIgnoreCase): return Local("friends-clear");
            case "friends" or "friend":
                return ParseSub(rest, "Usage: /friends [add|remove] name", ChatCommandKind.FriendsList, new()
                {
                    ["add"] = ChatCommandKind.FriendAdd,
                    ["remove"] = ChatCommandKind.FriendRemove, ["del"] = ChatCommandKind.FriendRemove,
                }, needsName: ["add", "remove", "del"]);
            // With no name, or with -account / -message_type / -reply, the client works it out.
            case "squelch": return rest == "" || rest.StartsWith('-') ? Local("squelch", rest) : new ChatCommand(ChatCommandKind.Squelch, "", rest);
            case "unsquelch": return rest == "" || rest.StartsWith('-') ? Local("unsquelch", rest) : new ChatCommand(ChatCommandKind.Unsquelch, "", rest);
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
            case "help" or "?": return rest == "" ? new ChatCommand(ChatCommandKind.Help, HelpText) : Local("help", rest.ToLowerInvariant());
            case "commands": return Local("help", "commands");
            case "lt" or "lifetank": return new ChatCommand(ChatCommandKind.LifeTank, rest);
            case "chat" or "notell" or "filter" or "unfilter" or "messagetypes" or "join" or "leave" or "log" or "loadfile"
                or "loc" or "objinfo" or "version" or "emotes" or "endurance" or "title" or "fillcomps" or "music" or "bug"
                or "lockui" or "day" or "framerate":
                return Local(verb, rest);
            // Not in Virindi: render settings, speaker, deaths, the retail UI layout files.
            case "render" or "speaker" or "deaths" or "saveui" or "loadui"
                or "saveautoui" or "loadautoui":
                return new ChatCommand(ChatCommandKind.Unknown, $"@{verb} is not available in Virindi.");
            default:
                // @age, @lifestone, @house ...; anything else is the server's (ACE's @commands).
                return GameCommands.Parse(verb, rest) ?? new ChatCommand(ChatCommandKind.Say, rest == "" ? $"@{verb}" : $"@{verb} {rest}");
        }
    }

    private static ChatCommand Local(string what, string rest = "") => new(ChatCommandKind.Local, rest, what);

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
