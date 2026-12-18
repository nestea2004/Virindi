using AcClient.Core.Messages;

namespace AcClient.Core.Automation.MagTools.Chat;

/// <summary>
/// The kinds of chat the chat logger keeps apart (after Mag-Tools by Mag-nus, whose chat
/// logger sorts lines the same way). The numbers match Mag-Tools' own, so its log files
/// (which store the number) import with their channels.
/// </summary>
[Flags]
public enum LoggedChannel : ushort
{
    None = 0,
    Area = 0x0001,
    Tells = 0x0002,
    Fellowship = 0x0004,
    Allegiance = 0x0008,
    General = 0x0010,
    Trade = 0x0020,
    Lfg = 0x0040,
    Roleplay = 0x0080,
    Society = 0x0100,
    /// <summary>Not in Mag-Tools: emotes, kept apart so they can be logged or left out.</summary>
    Emotes = 0x0200,
    /// <summary>Not in Mag-Tools: the Olthoi channel.</summary>
    Olthoi = 0x0400,
    All = 0xFFFF,
}

/// <summary>Sorting a chat line into a <see cref="LoggedChannel"/>.</summary>
public static class ChatChannels
{
    /// <summary>The channels in the order the chat page lists them.</summary>
    public static readonly LoggedChannel[] Listed =
    [
        LoggedChannel.Tells, LoggedChannel.Area, LoggedChannel.Emotes, LoggedChannel.Fellowship, LoggedChannel.Allegiance,
        LoggedChannel.General, LoggedChannel.Trade, LoggedChannel.Lfg, LoggedChannel.Roleplay, LoggedChannel.Society, LoggedChannel.Olthoi,
    ];

    public static string NameOf(LoggedChannel c) => c switch
    {
        LoggedChannel.Lfg => "LFG",
        _ => c.ToString(),
    };

    public static LoggedChannel Parse(string name) => name.Trim().ToLowerInvariant() switch
    {
        "lfg" => LoggedChannel.Lfg,
        var n => Enum.TryParse<LoggedChannel>(n, true, out var c) ? c : LoggedChannel.None,
    };

    /// <summary>
    /// The channel a line belongs to, or <see cref="LoggedChannel.None"/> for what isn't
    /// conversation: system and combat lines, spell words, and what NPCs and monsters say.
    /// </summary>
    public static LoggedChannel Of(ChatLine line)
    {
        // Spoken by a non-player (an NPC or monster, which have guids outside the player range): not chat.
        bool fromNpc = line.SenderGuid is { } g && g != 0 && g is < 0x50000000 or >= 0x60000000;
        switch (line.Type)
        {
            case ChatMessageType.Spellcasting:
                return LoggedChannel.None;
            case ChatMessageType.Speech:
                return fromNpc ? LoggedChannel.None : LoggedChannel.Area;
            case ChatMessageType.Tell or ChatMessageType.OutgoingTell or ChatMessageType.AdminTell:
                return fromNpc ? LoggedChannel.None : LoggedChannel.Tells;
            case ChatMessageType.Emote or ChatMessageType.Social or ChatMessageType.SocialSend:
                return fromNpc ? LoggedChannel.None : LoggedChannel.Emotes;
            case ChatMessageType.Fellowship:
                return LoggedChannel.Fellowship;
            case ChatMessageType.Allegiance:
                return LoggedChannel.Allegiance;
        }
        if (line.Channel is { } name && line.Type is ChatMessageType.Channel or ChatMessageType.ChannelSend or ChatMessageType.Broadcast)
            return name switch
            {
                "Fellowship" => LoggedChannel.Fellowship,
                "Allegiance" or "Patron" or "Vassals" or "Monarch" or "Co-Vassals" => LoggedChannel.Allegiance,
                "General" => LoggedChannel.General,
                "Trade" => LoggedChannel.Trade,
                "LFG" => LoggedChannel.Lfg,
                "Roleplay" => LoggedChannel.Roleplay,
                "Society" => LoggedChannel.Society,
                "Olthoi" => LoggedChannel.Olthoi,
                _ => LoggedChannel.None,
            };
        return LoggedChannel.None;
    }
}
