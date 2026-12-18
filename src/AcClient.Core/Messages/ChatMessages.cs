using System.Text;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Social;

namespace AcClient.Core.Messages;

/// <summary>
/// Builders and parsers for chat and social messages: emotes, direct tells, group channels,
/// TurbineChat rooms, fellowships, friends and squelches. Layouts follow what ACE reads and writes.
/// </summary>
public static class ChatMessages
{
    // Top-level opcodes not in Opcode (kept here so the shared enum does not need to change).
    public const uint EmoteTextOpcode = 0x01E0;
    public const uint SoulEmoteOpcode = 0x01E2;

    // GameEvent types.
    public const uint FriendsListUpdateEvent = 0x0021;
    public const uint FellowshipQuitEvent = 0x00A3;
    public const uint FellowshipDismissEvent = 0x00A4;
    public const uint SetSquelchDbEvent = 0x01F4;
    public const uint SetTurbineChatChannelsEvent = 0x0295;
    public const uint FellowshipFullUpdateEvent = 0x02BE;
    public const uint FellowshipDisbandEvent = 0x02BF;
    public const uint FellowshipUpdateFellowEvent = 0x02C0;

    // GameAction types.
    public const uint RemoveFriendAction = 0x0017;
    public const uint AddFriendAction = 0x0018;
    public const uint TalkDirectAction = 0x0032;
    public const uint ModifyCharacterSquelchAction = 0x0058;
    public const uint FellowshipCreateAction = 0x00A2;
    public const uint FellowshipQuitAction = 0x00A3;
    public const uint FellowshipDismissAction = 0x00A4;
    public const uint FellowshipRecruitAction = 0x00A5;
    public const uint FellowshipUpdateRequestAction = 0x00A6;
    public const uint FellowshipAssignNewLeaderAction = 0x0290;
    public const uint FellowshipChangeOpennessAction = 0x0291;
    public const uint SwearAllegianceAction = 0x001D;
    public const uint BreakAllegianceAction = 0x001E;
    public const uint AllegianceUpdateRequestAction = 0x001F;
    public const uint ChatChannelAction = 0x0147;
    public const uint EmoteAction = 0x01DF;
    public const uint SoulEmoteAction = 0x01E1;

    // TurbineChat blob types and dispatch types.
    public const uint BlobEvent = 1, BlobRequest = 3, BlobResponse = 5;
    public const uint SendToRoomByName = 1, SendToRoomById = 2;

    // ------------------------------------------------------------------ client -> server

    /// <summary>Emote (0x01DF): "/e waves" shows "Name waves" to everyone near.</summary>
    public static GameMessage Emote(uint sequence, string text) =>
        ClientMessages.GameAction(sequence, (GameActionType)EmoteAction, w => w.WriteString16L(text));

    /// <summary>SoulEmote (0x01E1): an emote that also plays an animation.</summary>
    public static GameMessage SoulEmote(uint sequence, string text) =>
        ClientMessages.GameAction(sequence, (GameActionType)SoulEmoteAction, w => w.WriteString16L(text));

    /// <summary>TalkDirect (0x0032): a tell by guid: message, then target guid.</summary>
    public static GameMessage TellByGuid(uint sequence, uint target, string text) =>
        ClientMessages.GameAction(sequence, (GameActionType)TalkDirectAction, w => { w.WriteString16L(text); w.Write(target); });

    /// <summary>ChatChannel (0x0147): fellowship, allegiance, patron, vassal... channel, then message.</summary>
    public static GameMessage ChannelSend(uint sequence, GroupChannel channel, string text) =>
        ClientMessages.GameAction(sequence, (GameActionType)ChatChannelAction, w => { w.Write((uint)channel); w.WriteString16L(text); });

    /// <summary>AddFriend (0x0018): by name.</summary>
    public static GameMessage AddFriend(uint sequence, string name) =>
        ClientMessages.GameAction(sequence, (GameActionType)AddFriendAction, w => w.WriteString16L(name));

    /// <summary>RemoveFriend (0x0017): by guid.</summary>
    public static GameMessage RemoveFriend(uint sequence, uint guid) =>
        ClientMessages.GameAction(sequence, (GameActionType)RemoveFriendAction, w => w.Write(guid));

    /// <summary>
    /// ModifyCharacterSquelch (0x0058): on/off, guid (0 to go by name), name, and the message type
    /// to squelch (<see cref="ChatMessageType.AllChannels"/> for everything).
    /// </summary>
    public static GameMessage Squelch(uint sequence, bool on, uint guid, string name, ChatMessageType type = ChatMessageType.AllChannels) =>
        ClientMessages.GameAction(sequence, (GameActionType)ModifyCharacterSquelchAction,
            w => { w.Write(on ? 1u : 0u); w.Write(guid); w.WriteString16L(name); w.Write((uint)type); });

    /// <summary>FellowshipCreate (0x00A2): name, share experience.</summary>
    public static GameMessage FellowshipCreate(uint sequence, string name, bool shareXp = true) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipCreateAction, w => { w.WriteString16L(name); w.Write(shareXp ? 1u : 0u); });

    /// <summary>FellowshipQuit (0x00A3): disband too (leader only).</summary>
    public static GameMessage FellowshipQuit(uint sequence, bool disband) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipQuitAction, w => w.Write(disband ? 1u : 0u));

    /// <summary>FellowshipDismiss (0x00A4): the member's guid.</summary>
    public static GameMessage FellowshipDismiss(uint sequence, uint guid) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipDismissAction, w => w.Write(guid));

    /// <summary>FellowshipRecruit (0x00A5): the invitee's guid.</summary>
    public static GameMessage FellowshipRecruit(uint sequence, uint guid) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipRecruitAction, w => w.Write(guid));

    /// <summary>FellowshipAssignNewLeader (0x0290): the new leader's guid (leader only).</summary>
    public static GameMessage FellowshipAssignNewLeader(uint sequence, uint guid) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipAssignNewLeaderAction, w => w.Write(guid));

    /// <summary>FellowshipChangeOpenness (0x0291): whether any member may recruit (leader only).</summary>
    public static GameMessage FellowshipChangeOpenness(uint sequence, bool open) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipChangeOpennessAction, w => w.Write(open ? 1u : 0u));

    /// <summary>SwearAllegiance (0x001D): the new patron's guid.</summary>
    public static GameMessage SwearAllegiance(uint sequence, uint patron) =>
        ClientMessages.GameAction(sequence, (GameActionType)SwearAllegianceAction, w => w.Write(patron));

    /// <summary>BreakAllegiance (0x001E): the patron or vassal to break from.</summary>
    public static GameMessage BreakAllegiance(uint sequence, uint guid) =>
        ClientMessages.GameAction(sequence, (GameActionType)BreakAllegianceAction, w => w.Write(guid));

    /// <summary>AllegianceUpdateRequest (0x001F): whether the allegiance panel is open (the server then sends AllegianceUpdate).</summary>
    public static GameMessage AllegianceUpdateRequest(uint sequence, bool panelOpen) =>
        ClientMessages.GameAction(sequence, (GameActionType)AllegianceUpdateRequestAction, w => w.Write(panelOpen ? 1u : 0u));

    /// <summary>FellowshipUpdateRequest (0x00A6): whether the fellowship panel is open (the server then sends vitals).</summary>
    public static GameMessage FellowshipUpdateRequest(uint sequence, bool panelOpen) =>
        ClientMessages.GameAction(sequence, (GameActionType)FellowshipUpdateRequestAction, w => w.Write(panelOpen ? 1u : 0u));

    /// <summary>
    /// A TurbineChat (0xF7DE) request to a room by id: a blob header (two "bytes to follow" counts),
    /// then context id, 2, 2, room id, the message as a packed-length UTF-16 string, 0x0C, sender
    /// guid, 0, and the room type.
    /// </summary>
    public static GameMessage TurbineChat(uint contextId, uint roomId, TurbineRoom type, uint sender, string text)
    {
        var body = new PacketWriter();
        body.Write(contextId).Write(2u).Write(2u).Write(roomId);
        body.WriteUnicodeString(text);
        body.Write(0x0Cu).Write(sender).Write(0u).Write((uint)type);

        var w = new PacketWriter();
        w.Write((uint)(4 * 7 + 4 + body.Length)); // the rest of the message
        w.Write(BlobRequest).Write(SendToRoomById);
        w.Write(1u).Write(0u).Write(0u).Write(0u).Write(0u);
        w.Write((uint)body.Length);
        w.Write(body.Span);
        return new GameMessage(Opcode.TurbineChat, w.ToArray(), MessageQueue.Login);
    }

    // ------------------------------------------------------------------ server -> client

    /// <summary>EmoteText (0x01E0) and SoulEmote (0x01E2): sender guid, sender name, text.</summary>
    public static ChatLine ReadEmote(GameMessage m)
    {
        var r = m.Reader();
        r.ReadUInt32();
        string sender = r.ReadString16L();
        return new ChatLine(ChatMessageType.Emote, sender, r.ReadString16L());
    }

    /// <summary>A TurbineChat (0xF7DE) message: an incoming room line, or null for acks and anything else.</summary>
    public static TurbineChatLine? ReadTurbineChat(GameMessage m)
    {
        var r = m.Reader();
        r.ReadUInt32(); // bytes to follow
        uint blob = r.ReadUInt32();
        r.ReadUInt32(); // dispatch type
        r.Skip(5 * 4);
        r.ReadUInt32(); // bytes to follow
        if (blob != BlobEvent) return null;

        uint room = r.ReadUInt32();
        string sender = r.ReadUnicodeString();
        string text = r.ReadUnicodeString();
        r.ReadUInt32(); // 0x0C
        uint senderGuid = r.ReadUInt32();
        r.ReadUInt32();
        var type = (TurbineRoom)r.ReadUInt32();
        return new TurbineChatLine(room, type, sender, senderGuid, text);
    }

    /// <summary>SetTurbineChatChannels (event 0x0295): ten room ids. <paramref name="r"/> is past the event header.</summary>
    public static TurbineChannels ReadTurbineChannels(ref PacketReader r) => new(
        Allegiance: r.ReadUInt32(), General: r.ReadUInt32(), Trade: r.ReadUInt32(), Lfg: r.ReadUInt32(),
        Roleplay: r.ReadUInt32(), Olthoi: r.ReadUInt32(), Society: r.ReadUInt32(),
        SocietyCelestialHand: r.ReadUInt32(), SocietyEldrytchWeb: r.ReadUInt32(), SocietyRadiantBlood: r.ReadUInt32());

    /// <summary>
    /// HearDirectSpeech / Tell (event 0x02BD): text, sender name, sender guid, target guid, type, 0.
    /// The trailing fields are optional so older layouts still read.
    /// </summary>
    public static (ChatLine Line, uint SenderGuid) ReadTell(ref PacketReader r)
    {
        string text = r.ReadString16L();
        string sender = r.ReadString16L();
        uint senderGuid = r.Remaining >= 4 ? r.ReadUInt32() : 0;
        if (r.Remaining >= 4) r.ReadUInt32(); // target
        var type = r.Remaining >= 4 ? (ChatMessageType)r.ReadUInt32() : ChatMessageType.Tell;
        return (new ChatLine(type, sender, text, "Tell"), senderGuid);
    }

    /// <summary>
    /// FellowshipFullUpdate (event 0x02BE): a packed table of fellows, then name, leader, share
    /// experience, even share, open, locked. Departed members and locks follow and are not needed.
    /// An empty body means "no fellowship".
    /// </summary>
    public static Fellowship? ReadFellowship(ref PacketReader r)
    {
        if (r.Remaining < 4) return null;
        int count = r.ReadUInt16();
        r.ReadUInt16(); // buckets
        var members = new List<Fellow>(count);
        for (int i = 0; i < count; i++) members.Add(ReadFellow(ref r));
        string name = r.ReadString16L();
        uint leader = r.ReadUInt32();
        bool shareXp = r.ReadUInt32() != 0, evenShare = r.ReadUInt32() != 0, open = r.ReadUInt32() != 0;
        bool locked = r.Remaining >= 4 && r.ReadUInt32() != 0;
        return new Fellowship(name, leader, shareXp, evenShare, open, locked, members);
    }

    /// <summary>FellowshipUpdateFellow (event 0x02C0): one fellow, then the kind of update (1 full, 2 stats, 3 vitals).</summary>
    public static (Fellow Fellow, uint UpdateType) ReadUpdateFellow(ref PacketReader r)
    {
        var fellow = ReadFellow(ref r);
        return (fellow, r.Remaining >= 4 ? r.ReadUInt32() : 1);
    }

    /// <summary>A fellow: guid, cached cp, cached luminance, level, max H/S/M, current H/S/M, loot flags, name.</summary>
    private static Fellow ReadFellow(ref PacketReader r)
    {
        uint guid = r.ReadUInt32();
        r.ReadUInt32();
        r.ReadUInt32();
        uint level = r.ReadUInt32();
        uint maxH = r.ReadUInt32(), maxS = r.ReadUInt32(), maxM = r.ReadUInt32();
        uint curH = r.ReadUInt32(), curS = r.ReadUInt32(), curM = r.ReadUInt32();
        uint loot = r.ReadUInt32();
        string name = r.ReadString16L();
        return new Fellow(guid, name, level, new Vital(curH, maxH), new Vital(curS, maxS), new Vital(curM, maxM), loot != 0);
    }

    /// <summary>
    /// FriendsListUpdate (event 0x0021): count, then per friend guid, online, appear-offline, name
    /// and two guid lists; then the kind of update.
    /// </summary>
    public static (IReadOnlyList<Friend> Friends, FriendsUpdate Update) ReadFriends(ref PacketReader r)
    {
        int count = r.ReadInt32();
        var friends = new List<Friend>(count);
        for (int i = 0; i < count; i++)
        {
            uint guid = r.ReadUInt32();
            bool online = r.ReadUInt32() != 0;
            r.ReadUInt32();
            string name = r.ReadString16L();
            r.Skip(r.ReadInt32() * 4);
            r.Skip(r.ReadInt32() * 4);
            friends.Add(new Friend(guid, name, online));
        }
        var update = r.Remaining >= 4 ? (FriendsUpdate)r.ReadUInt32() : FriendsUpdate.FullList;
        return (friends, update);
    }

    /// <summary>
    /// SetSquelchDB (event 0x01F4): an (always empty) account table, then a table of squelched
    /// characters (guid -> filter list, name, account flag), then the global filter. Gives the names.
    /// </summary>
    public static IReadOnlyList<string> ReadSquelchedNames(ref PacketReader r)
    {
        int accounts = r.ReadUInt16();
        r.ReadUInt16();
        for (int i = 0; i < accounts; i++) { r.ReadString16L(); r.ReadUInt32(); }

        int characters = r.ReadUInt16();
        r.ReadUInt16();
        var names = new List<string>(characters);
        for (int i = 0; i < characters; i++)
        {
            r.ReadUInt32(); // guid
            r.Skip(r.ReadInt32() * 4);
            names.Add(r.ReadString16L());
            r.ReadUInt32(); // account-wide
        }
        return names;
    }
}

/// <summary>A line heard in a TurbineChat room.</summary>
public sealed record TurbineChatLine(uint Room, TurbineRoom Type, string Sender, uint SenderGuid, string Text);
