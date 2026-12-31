using AcClient.Core.Net;

namespace AcClient.Core.Messages;

/// <param name="DeletionSeconds">
/// 0 for a character that can be played; anything else marks it for deletion. It isn't a countdown:
/// ACE sends 1 for as long as the character can be restored, then the seconds since that ran out.
/// </param>
public sealed record CharacterEntry(uint Id, string Name, uint DeletionSeconds)
{
    public bool PendingDeletion => DeletionSeconds != 0;
}

public sealed record CharacterList(IReadOnlyList<CharacterEntry> Characters, uint SlotCount, string Account, bool UseTurbineChat);

public sealed record ServerName(string Name, int Online, int Max);

/// <summary>A line of chat or a system notice, normalised across the several messages that carry one.</summary>
/// <param name="Item">An item the line is about (an appraisal summary): the chat shows its name as a link that opens the item.</param>
/// <param name="SenderGuid">Who said it, when the message names them (speech and tells).</param>
public sealed record ChatLine(ChatMessageType Type, string Sender, string Text, string? Channel = null, uint? Item = null, string? ItemName = null, uint? SenderGuid = null)
{
    /// <summary>A tell you sent to yourself, which the original client words as a thought: You think, "...".</summary>
    public bool ToSelf { get; init; }

    public override string ToString() => Channel is not null
        ? $"[{Channel}] {Sender}: {Text}"
        : string.IsNullOrEmpty(Sender) ? Text : $"{Sender}: {Text}";
}

/// <summary>Parsers for the server-to-client messages the client understands so far.</summary>
public static class ServerMessages
{
    public static CharacterList ReadCharacterList(GameMessage m)
    {
        var r = m.Reader();
        r.ReadUInt32(); // always 0
        int count = r.ReadInt32();
        var characters = new List<CharacterEntry>(count);
        for (int i = 0; i < count; i++)
            characters.Add(new CharacterEntry(r.ReadUInt32(), r.ReadString16L(), r.ReadUInt32()));
        r.ReadUInt32(); // always 0
        uint slots = r.ReadUInt32();
        string account = r.ReadString16L();
        bool turbineChat = r.ReadUInt32() != 0;
        return new CharacterList(characters, slots, account, turbineChat);
    }

    public static ServerName ReadServerName(GameMessage m)
    {
        var r = m.Reader();
        int online = r.ReadInt32();
        int max = r.ReadInt32();
        return new ServerName(r.ReadString16L(), online, max);
    }

    public static uint ReadCharacterError(GameMessage m) => m.Reader().ReadUInt32();

    /// <summary>A CharacterError (0xF659) in words where its meaning is plain (ACE's CharacterError names), with its number kept.</summary>
    public static string DescribeCharacterError(uint code) => code switch
    {
        0x0B => $"the server couldn't put the character into the world (character error 0x{code:X4})",
        0x0D => $"that character is already in the world: wait a moment and try again (character error 0x{code:X4})",
        0x0F => $"that character isn't on this account (character error 0x{code:X4})",
        0x15 => $"the server is full (character error 0x{code:X4})",
        _ => $"character error 0x{code:X4}",
    };

    public static string ReadBootReason(GameMessage m)
    {
        var r = m.Reader();
        return r.Remaining >= 2 ? r.ReadString16L().Trim() : "for Code of Conduct violations";
    }

    public static uint ReadGuid(GameMessage m) => m.Reader().ReadUInt32();

    public static ChatLine ReadHearSpeech(GameMessage m, bool ranged)
    {
        var r = m.Reader();
        string text = r.ReadString16L();
        string sender = r.ReadString16L();
        uint guid = r.ReadUInt32();
        if (ranged) r.ReadSingle(); // range
        var type = (ChatMessageType)r.ReadUInt32();
        return new ChatLine(type, sender, text, SenderGuid: guid);
    }

    public static ChatLine ReadServerMessage(GameMessage m)
    {
        var r = m.Reader();
        string text = r.ReadString16L();
        var type = (ChatMessageType)r.ReadUInt32();
        return new ChatLine(type, "", text);
    }
}

/// <summary>The header every GameEvent carries before its own fields.</summary>
public readonly record struct GameEventHeader(uint PlayerGuid, uint Sequence, GameEventType Type)
{
    public static GameEventHeader Read(ref PacketReader r) =>
        new(r.ReadUInt32(), r.ReadUInt32(), (GameEventType)r.ReadUInt32());
}
