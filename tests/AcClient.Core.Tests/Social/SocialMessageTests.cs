using System.Text;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Social;

namespace AcClient.Core.Tests.Social;

/// <summary>Chat and social payloads, built the way ACE writes or reads them.</summary>
public class SocialMessageTests
{
    private const uint Me = 0x50000001, Bob = 0x50000002, Sue = 0x50000003;

    private static GameMessage Event(uint type, Action<PacketWriter> body)
    {
        var w = new PacketWriter();
        w.Write(Me).Write(7u).Write(type);
        body(w);
        return new GameMessage(Opcode.GameEvent, w.ToArray());
    }

    private static byte[] ActionBody(GameMessage m)
    {
        var r = m.Reader();
        Assert.Equal(Opcode.GameAction, m.Opcode);
        Assert.Equal(42u, r.ReadUInt32()); // sequence
        r.ReadUInt32();                   // action type, checked by callers
        return r.Rest.ToArray();
    }

    private static uint ActionType(GameMessage m) { var r = m.Reader(); r.ReadUInt32(); return r.ReadUInt32(); }

    private static void WriteFellow(PacketWriter w, uint guid, string name, uint hp, uint maxHp)
    {
        w.Write(guid).Write(0u).Write(0u).Write(20u);
        w.Write(maxHp).Write(200u).Write(150u);
        w.Write(hp).Write(180u).Write(75u);
        w.Write(0x10u);
        w.WriteString16L(name);
    }

    // ------------------------------------------------------------------ client messages

    [Theory]
    [InlineData(4294967294u, null, 4294967294L, false)]
    [InlineData(4294967295u, null, 4294967295L, true)] // the most the message holds: the server's count is higher
    [InlineData(4294967295u, 98765432109L, 98765432109L, false)] // a server that sends its own count
    [InlineData(500u, 0L, 500L, false)]
    public void Passed_up_experience_is_marked_where_the_message_ends(uint sent, long? whole, long shown, bool more) =>
        Assert.Equal($"{shown:N0}" + (more ? "+" : ""),
            new AcClient.Core.World.Social.AllegianceMember(1, "Joe", 180, 1, 1, 1, 10, 10, true, 0, sent).PassedUp(whole));

    [Fact]
    public void Emote_and_soul_emote_carry_one_string()
    {
        var m = ChatMessages.Emote(42, "waves");
        Assert.Equal(0x01DFu, ActionType(m));
        var r = new PacketReader(ActionBody(m));
        Assert.Equal("waves", r.ReadString16L());
        Assert.Equal(0, r.Remaining);
        Assert.Equal(0x01E1u, ActionType(ChatMessages.SoulEmote(42, "bows")));
    }

    [Fact]
    public void Channel_send_is_channel_then_message()
    {
        var m = ChatMessages.ChannelSend(42, GroupChannel.Fellowship, "inc");
        Assert.Equal(0x0147u, ActionType(m));
        var r = new PacketReader(ActionBody(m));
        Assert.Equal(0x800u, r.ReadUInt32());
        Assert.Equal("inc", r.ReadString16L());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void Tell_by_guid_is_message_then_guid()
    {
        var m = ChatMessages.TellByGuid(42, Bob, "hi");
        Assert.Equal(0x0032u, ActionType(m));
        var r = new PacketReader(ActionBody(m));
        Assert.Equal("hi", r.ReadString16L());
        Assert.Equal(Bob, r.ReadUInt32());
    }

    [Fact]
    public void Friend_and_fellowship_actions()
    {
        var add = ChatMessages.AddFriend(42, "Bob");
        Assert.Equal(0x0018u, ActionType(add));
        Assert.Equal("Bob", new PacketReader(ActionBody(add)).ReadString16L());

        var remove = ChatMessages.RemoveFriend(42, Bob);
        Assert.Equal(0x0017u, ActionType(remove));
        Assert.Equal(Bob, new PacketReader(ActionBody(remove)).ReadUInt32());

        var create = ChatMessages.FellowshipCreate(42, "Band", shareXp: true);
        Assert.Equal(0x00A2u, ActionType(create));
        var r = new PacketReader(ActionBody(create));
        Assert.Equal("Band", r.ReadString16L());
        Assert.Equal(1u, r.ReadUInt32());

        Assert.Equal(1u, new PacketReader(ActionBody(ChatMessages.FellowshipQuit(42, disband: true))).ReadUInt32());
        Assert.Equal(0x00A5u, ActionType(ChatMessages.FellowshipRecruit(42, Bob)));
        Assert.Equal(0x00A4u, ActionType(ChatMessages.FellowshipDismiss(42, Bob)));
    }

    [Fact]
    public void Squelch_is_flag_guid_name_type()
    {
        var m = ChatMessages.Squelch(42, true, 0, "Spammer");
        Assert.Equal(0x0058u, ActionType(m));
        var r = new PacketReader(ActionBody(m));
        Assert.Equal(1u, r.ReadUInt32());
        Assert.Equal(0u, r.ReadUInt32());
        Assert.Equal("Spammer", r.ReadString16L());
        Assert.Equal((uint)ChatMessageType.AllChannels, r.ReadUInt32());
    }

    /// <summary>Reads the request the way ACE's TurbineChatHandler does.</summary>
    [Fact]
    public void Turbine_chat_request_matches_the_server_reader()
    {
        var m = ChatMessages.TurbineChat(5, 3, TurbineRoom.Trade, Me, "WTB pyreals");
        Assert.Equal(Opcode.TurbineChat, m.Opcode);
        var r = m.Reader();
        uint follow = r.ReadUInt32();
        Assert.Equal((uint)(m.Payload.Length - 4), follow);
        Assert.Equal(3u, r.ReadUInt32());  // request
        Assert.Equal(2u, r.ReadUInt32());  // send to room by id
        Assert.Equal(1u, r.ReadUInt32());
        for (int i = 0; i < 4; i++) Assert.Equal(0u, r.ReadUInt32());
        uint follow2 = r.ReadUInt32();
        Assert.Equal((uint)r.Remaining, follow2);
        Assert.Equal(5u, r.ReadUInt32());  // context
        Assert.Equal(2u, r.ReadUInt32());
        Assert.Equal(2u, r.ReadUInt32());
        Assert.Equal(3u, r.ReadUInt32());  // room
        Assert.Equal("WTB pyreals", r.ReadUnicodeString());
        Assert.Equal(0x0Cu, r.ReadUInt32());
        Assert.Equal(Me, r.ReadUInt32());
        Assert.Equal(0u, r.ReadUInt32());
        Assert.Equal(3u, r.ReadUInt32());  // Trade
        Assert.Equal(0, r.Remaining);
    }

    // ------------------------------------------------------------------ server messages

    private static GameMessage TurbineEvent(uint room, string sender, string text, uint type)
    {
        var body = new PacketWriter();
        body.Write(room).WriteUnicodeString(sender).WriteUnicodeString(text);
        body.Write(0x0Cu).Write(Bob).Write(0u).Write(type);
        var w = new PacketWriter();
        w.Write((uint)(32 + body.Length));
        w.Write(1u).Write(1u).Write(1u).Write(0x000B00B5u).Write(1u).Write(0x000B00B5u).Write(0u);
        w.Write((uint)body.Length).Write(body.Span);
        return new GameMessage(Opcode.TurbineChat, w.ToArray());
    }

    [Fact]
    public void Turbine_chat_event_becomes_a_room_line()
    {
        var social = new SocialState();
        Assert.True(social.TryHandle(TurbineEvent(4, "Bob", "LF healer", 4), out var line));
        Assert.Equal(new ChatLine(ChatMessageType.Channel, "Bob", "LF healer", "LFG"), line);
        Assert.Equal(ChatCategory.Lfg, ChatCategories.Of(line!));
    }

    [Fact]
    public void Turbine_chat_ack_is_swallowed()
    {
        var w = new PacketWriter();
        w.Write(48u).Write(5u).Write(1u).Write(1u).Write(0x000B00B5u).Write(1u).Write(0x000B00B5u).Write(0u);
        w.Write(16u).Write(3u).Write(2u).Write(2u).Write(0u);
        var social = new SocialState();
        Assert.True(social.TryHandle(new GameMessage(Opcode.TurbineChat, w.ToArray()), out var line));
        Assert.Null(line);
    }

    [Fact]
    public void Turbine_channels_label_allegiance_rooms()
    {
        var social = new SocialState();
        var set = Event(0x0295, w => { foreach (uint id in new uint[] { 77, 2, 3, 4, 5, 10, 8, 7, 8, 9 }) w.Write(id); });
        Assert.True(social.TryHandle(set, out _));
        Assert.Equal(77u, social.Channels.IdOf(TurbineRoom.Allegiance));
        Assert.Equal(8u, social.Channels.IdOf(TurbineRoom.Society));
        social.TryHandle(TurbineEvent(77, "Monarch", "hello all", 0), out var line);
        Assert.Equal("Allegiance", line!.Channel);
    }

    [Fact]
    public void Emote_text_reads_guid_name_text()
    {
        var w = new PacketWriter();
        w.Write(Bob).WriteString16L("Bob").WriteString16L("waves.");
        var social = new SocialState();
        Assert.True(social.TryHandle(new GameMessage((Opcode)0x01E0, w.ToArray()), out var line));
        Assert.Equal(new ChatLine(ChatMessageType.Emote, "Bob", "waves."), line);
    }

    [Fact]
    public void Tell_event_reads_the_full_layout()
    {
        var w = new PacketWriter();
        w.WriteString16L("psst").WriteString16L("Bob").Write(Bob).Write(Me).Write((uint)ChatMessageType.Tell).Write(0u);
        var r = new PacketReader(w.ToArray());
        var (line, sender) = ChatMessages.ReadTell(ref r);
        Assert.Equal(Bob, sender);
        Assert.Equal("Bob", line.Sender);
        Assert.Equal("psst", line.Text);
        Assert.Equal(ChatCategory.Tell, ChatCategories.Of(line));
    }

    private static GameMessage FullUpdate(params (uint Guid, string Name, uint Hp)[] fellows) => Event(0x02BE, w =>
    {
        w.Write((ushort)fellows.Length).Write((ushort)16);
        foreach (var f in fellows) WriteFellow(w, f.Guid, f.Name, f.Hp, 100);
        w.WriteString16L("The Band");
        w.Write(Me).Write(1u).Write(0u).Write(1u).Write(0u);
        w.Write((ushort)1).Write((ushort)32).Write(Sue).Write(12345); // departed
        w.Write((ushort)0).Write((ushort)32);                          // locks
    });

    [Fact]
    public void Fellowship_full_update_lists_members_with_vitals()
    {
        var social = new SocialState { PlayerGuid = Me };
        Fellowship? seen = null;
        social.FellowshipChanged += f => seen = f;
        Assert.True(social.TryHandle(FullUpdate((Me, "Me", 90), (Bob, "Bob", 40)), out _));

        Assert.NotNull(seen);
        Assert.Equal("The Band", seen!.Name);
        Assert.Equal(Me, seen.Leader);
        Assert.True(seen.ShareXp);
        Assert.False(seen.EvenShare);
        Assert.True(seen.Open);
        Assert.Equal(new[] { "Me", "Bob" }, seen.Members.Select(m => m.Name));
        var bob = seen.Find("bob")!;
        Assert.Equal(40u, bob.Health.Current);
        Assert.Equal(100u, bob.Health.Max);
        Assert.Equal(200u, bob.Stamina.Max);
        Assert.Equal(75u, bob.Mana.Current);
        Assert.Equal(20u, bob.Level);
    }

    [Fact]
    public void Fellowship_update_fellow_quit_dismiss_and_disband()
    {
        var social = new SocialState { PlayerGuid = Me };
        social.TryHandle(FullUpdate((Me, "Me", 90), (Bob, "Bob", 40)), out _);

        social.TryHandle(Event(0x02C0, w => { WriteFellow(w, Bob, "Bob", 10, 100); w.Write(3u); }), out _);
        Assert.Equal(10u, social.Fellowship!.Find(Bob)!.Health.Current);

        social.TryHandle(Event(0x02C0, w => { WriteFellow(w, Sue, "Sue", 50, 100); w.Write(1u); }), out _);
        Assert.Equal(3, social.Fellowship!.Members.Count);

        social.TryHandle(Event(0x00A3, w => w.Write(Bob)), out var quit);
        Assert.Equal("Bob has left the fellowship.", quit!.Text);
        Assert.Equal(ChatCategory.Fellowship, ChatCategories.Of(quit));
        Assert.Null(social.Fellowship!.Find(Bob));

        social.TryHandle(Event(0x00A4, w => w.Write(Me)), out _);
        Assert.Null(social.Fellowship);

        social.TryHandle(FullUpdate((Me, "Me", 90)), out _);
        social.TryHandle(Event(0x02BF, _ => { }), out _);
        Assert.Null(social.Fellowship);
    }

    private static GameMessage FriendsUpdate(uint update, params (uint Guid, string Name, bool Online)[] friends) => Event(0x0021, w =>
    {
        w.Write((uint)friends.Length);
        foreach (var f in friends)
        {
            w.Write(f.Guid).Write(f.Online ? 1u : 0u).Write(0u).WriteString16L(f.Name);
            w.Write(0u).Write(0u);
        }
        w.Write(update);
    });

    [Fact]
    public void Friends_list_full_add_status_remove()
    {
        var social = new SocialState();
        int changes = 0;
        social.FriendsChanged += _ => changes++;

        social.TryHandle(FriendsUpdate(0, (Bob, "Bob", true), (Sue, "Sue", false)), out _);
        Assert.Equal(new[] { "Bob", "Sue" }, social.Friends.Select(f => f.Name));

        social.TryHandle(FriendsUpdate(4, (Sue, "Sue", true)), out _);
        Assert.True(social.FindFriend("sue")!.Online);

        social.TryHandle(FriendsUpdate(2, (Bob, "Bob", true)), out _);
        Assert.Equal(new[] { "Sue" }, social.Friends.Select(f => f.Name));

        social.TryHandle(FriendsUpdate(1, (0x50000009, "Ann", false)), out _);
        Assert.Equal(new[] { "Ann", "Sue" }, social.Friends.Select(f => f.Name));
        Assert.Equal(4, changes);
    }

    [Fact]
    public void Squelch_db_gives_names()
    {
        var m = Event(0x01F4, w =>
        {
            w.Write((ushort)0).Write((ushort)0);
            w.Write((ushort)1).Write((ushort)32);
            w.Write(Bob).Write(4).Write(4u).Write(4u).Write(4u).Write(4u).WriteString16L("Bob").Write(0u);
            w.Write(0).WriteString16L("").Write(0u); // globals
        });
        var social = new SocialState();
        Assert.True(social.TryHandle(m, out _));
        Assert.Equal(new[] { "Bob" }, social.Squelched);
    }

    [Fact]
    public void Other_events_are_left_alone()
    {
        var social = new SocialState();
        Assert.False(social.TryHandle(Event(0x01C0, w => w.Write(Bob).Write(1f)), out _));
        Assert.False(social.TryHandle(new GameMessage(Opcode.UpdatePosition, new byte[8]), out _));
    }

    // ------------------------------------------------------------------ commands and categories

    [Theory]
    [InlineData("hello there", ChatCommandKind.Say, "hello there", "")]
    [InlineData("@loc", ChatCommandKind.Local, "", "loc")]
    [InlineData("@pop", ChatCommandKind.Say, "@pop", "")]
    [InlineData("/say hi", ChatCommandKind.Say, "hi", "")]
    [InlineData("/e waves", ChatCommandKind.Emote, "waves", "")]
    [InlineData("/me bows deeply", ChatCommandKind.Emote, "bows deeply", "")]
    [InlineData("/tell Bob Smith, are you there?", ChatCommandKind.Tell, "are you there?", "Bob Smith")]
    [InlineData("/t Bob,hi", ChatCommandKind.Tell, "hi", "Bob")]
    [InlineData("/r thanks", ChatCommandKind.Reply, "thanks", "")]
    [InlineData("/friends add Bob", ChatCommandKind.FriendAdd, "", "Bob")]
    [InlineData("/friends remove Bob", ChatCommandKind.FriendRemove, "", "Bob")]
    [InlineData("/friends", ChatCommandKind.FriendsList, "", "")]
    [InlineData("/fs create The Band", ChatCommandKind.FellowshipCreate, "", "The Band")]
    [InlineData("/fs invite Bob", ChatCommandKind.FellowshipInvite, "", "Bob")]
    [InlineData("/fs quit", ChatCommandKind.FellowshipQuit, "", "")]
    [InlineData("/squelch Spammer", ChatCommandKind.Squelch, "", "Spammer")]
    [InlineData("/tell Bob", ChatCommandKind.Usage, "Usage: /tell name, message", "")]
    [InlineData("/frobnicate now", ChatCommandKind.Say, "@frobnicate now", "")]
    [InlineData("/lockui", ChatCommandKind.Local, "", "lockui")]
    [InlineData("@day", ChatCommandKind.Local, "", "day")]
    [InlineData("/framerate", ChatCommandKind.Local, "", "framerate")]
    [InlineData("/render radius 5", ChatCommandKind.Unknown, "@render is not available in Virindi.", "")]
    public void Parses_commands(string input, ChatCommandKind kind, string text, string target)
    {
        var c = ChatCommand.Parse(input)!;
        Assert.Equal(kind, c.Kind);
        Assert.Equal(text, c.Text);
        Assert.Equal(target, c.Target);
    }

    [Theory]
    [InlineData("/f inc!", GroupChannel.Fellowship)]
    [InlineData("/a hello", GroupChannel.Allegiance)]
    [InlineData("/p hi patron", GroupChannel.Patron)]
    [InlineData("/v hi vassals", GroupChannel.Vassals)]
    public void Parses_group_channels(string input, GroupChannel channel)
    {
        var c = ChatCommand.Parse(input)!;
        Assert.Equal(ChatCommandKind.Group, c.Kind);
        Assert.Equal(channel, c.Channel);
    }

    [Theory]
    [InlineData("/general hi", TurbineRoom.General)]
    [InlineData("/trade WTS", TurbineRoom.Trade)]
    [InlineData("/lfg 2 for Colo", TurbineRoom.Lfg)]
    [InlineData("/roleplay *bows*", TurbineRoom.Roleplay)]
    public void Parses_rooms(string input, TurbineRoom room)
    {
        var c = ChatCommand.Parse(input)!;
        Assert.Equal(ChatCommandKind.Room, c.Kind);
        Assert.Equal(room, c.Room);
    }

    [Fact]
    public void Blank_input_parses_to_nothing() => Assert.Null(ChatCommand.Parse("   "));

    [Fact]
    public void Categories_follow_channel_then_type()
    {
        Assert.Equal(ChatCategory.Fellowship, ChatCategories.Of(new ChatLine(ChatMessageType.Channel, "Bob", "x", "Fellowship")));
        Assert.Equal(ChatCategory.Allegiance, ChatCategories.Of(new ChatLine(ChatMessageType.Channel, "Bob", "x", "Patron")));
        Assert.Equal(ChatCategory.Speech, ChatCategories.Of(new ChatLine(ChatMessageType.Speech, "Bob", "x")));
        Assert.Equal(ChatCategory.Tell, ChatCategories.Of(new ChatLine(ChatMessageType.OutgoingTell, "", "You tell Bob, \"x\"")));
        Assert.Equal(ChatCategory.Combat, ChatCategories.Of(new ChatLine(ChatMessageType.CombatSelf, "", "You hit")));
        Assert.Equal(ChatCategory.System, ChatCategories.Of(new ChatLine(ChatMessageType.System, "", "Welcome")));
    }
}

/// <summary>Allegiance and title events as ACE writes them.</summary>
public class LogoutCommandTests
{
    [Theory]
    [InlineData("/logout")]
    [InlineData("/camp")]
    [InlineData("/charsel")]
    [InlineData("/LOGOFF")]
    public void Logout_commands_parse(string input) => Assert.Equal(ChatCommandKind.Logout, ChatCommand.Parse(input)!.Kind);
}

public class AllegianceAndTitleTests
{
    private const uint Me = 0x50000001, Monarch = 0x50000010, Patron = 0x50000011, VassalA = 0x50000020, VassalB = 0x50000021;

    private static GameMessage Event(uint type, Action<PacketWriter> body)
    {
        var w = new PacketWriter();
        w.Write(Me).Write(7u).Write(type);
        body(w);
        return new GameMessage(Opcode.GameEvent, w.ToArray());
    }

    private static void Member(PacketWriter w, uint guid, string name, uint level, ushort rank, bool online, uint xp = 2500)
    {
        w.Write(guid).Write(100u).Write(xp).Write(0x0Cu | (online ? 1u : 0u));
        w.Write((byte)2).Write((byte)1).Write(rank).Write(level);
        w.Write((ushort)120).Write((ushort)140);
        w.Write(0u).Write(0u);
        w.WriteString16L(name);
    }

    /// <summary>ACE's AllegianceUpdate for a player with a patron (not the monarch) and two vassals.</summary>
    private static GameMessage Update(string name = "The Silver Thorn", uint bramsXp = 2500) => Event(Allegiance.UpdateEvent, w =>
    {
        w.Write(4u).Write(212u).Write(9u);           // rank, members, followers
        w.Write((ushort)5).Write((ushort)0x000B);    // records: monarch, patron, me, two vassals
        w.Write((ushort)0).Write((ushort)256);       // officers
        w.Write(0);                                  // officer titles
        w.Write(0u).Write(0u).Write(0u).Write(0u);
        w.WriteString16L("").WriteString16L("");
        w.Write(77u);
        w.Write(0u); for (int i = 0; i < 7; i++) w.Write(0f);
        w.WriteString16L(name);
        w.Write(0u).Write(0u).Write(0);
        Member(w, Monarch, "Aldren Vale", 275, 9, true);
        w.Write(Monarch); Member(w, Patron, "Kessa", 186, 6, false);
        w.Write(Patron); Member(w, Me, "Lyssa", 87, 4, true);
        w.Write(Me); Member(w, VassalA, "Bram", 41, 2, true, bramsXp);
        w.Write(Me); Member(w, VassalB, "Ilsa", 63, 3, false);
    });

    [Fact]
    public void Allegiance_update_finds_monarch_patron_and_vassals()
    {
        var social = new SocialState { PlayerGuid = Me };
        Allegiance? seen = null;
        social.AllegianceChanged += a => seen = a;
        Assert.True(social.TryHandle(Update(), out _));

        var a = social.Allegiance;
        Assert.Same(a, seen);
        Assert.Equal("The Silver Thorn", a.Name);
        Assert.Equal(4u, a.Rank);
        Assert.Equal(212u, a.TotalMembers);
        Assert.Equal("Aldren Vale", a.Monarch!.Name);
        Assert.Equal(275u, a.Monarch.Level);
        Assert.True(a.Monarch.Online);
        Assert.Equal("Kessa", a.Patron!.Name);
        Assert.False(a.Patron.Online);
        Assert.Equal(Me, a.Self!.Guid);
        Assert.False(a.IsMonarch);
        Assert.Equal(new[] { "Bram", "Ilsa" }, a.Vassals.Select(v => v.Name));
    }

    [Fact]
    public void Allegiance_named_after_the_monarch_has_no_name_and_no_records_means_none()
    {
        var social = new SocialState { PlayerGuid = Me };
        social.TryHandle(Update(), out _);
        Assert.True(social.Allegiance.HasName);
        social.TryHandle(Update(name: "Aldren Vale"), out _); // what ACE sends when no name is set
        Assert.False(social.Allegiance.HasName);
        social.TryHandle(Update(name: ""), out _);
        Assert.False(social.Allegiance.HasName);

        var none = Event(Allegiance.UpdateEvent, w =>
        {
            w.Write(0u).Write(0u).Write(0u).Write((ushort)0).Write((ushort)0x000B).Write((ushort)0).Write((ushort)256).Write(0);
            w.Write(0u).Write(0u).Write(0u).Write(0u).WriteString16L("").WriteString16L("").Write(0u);
            w.Write(0u); for (int i = 0; i < 7; i++) w.Write(0f);
            w.WriteString16L("").Write(0u).Write(0u).Write(0);
        });
        social.TryHandle(none, out _);
        Assert.False(social.Allegiance.IsMember);
    }

    [Fact]
    public void A_vassals_whole_experience_count_shows_where_the_update_is_at_its_limit()
    {
        static GameMessage Whole(uint guid, uint property, ulong value)
        {
            var w = new PacketWriter();
            w.Write((byte)0).Write(guid).Write(property).Write(value);
            return new GameMessage((Opcode)0x02D0, w.ToArray());
        }
        var social = new SocialState { PlayerGuid = Me };
        string Bram() => social.Allegiance.Vassals[0].PassedUp();

        social.TryHandle(Update(bramsXp: uint.MaxValue), out _);
        Assert.Equal($"{uint.MaxValue:N0}+", Bram()); // a stock server

        Assert.False(social.TryHandle(Whole(VassalA, 2, 5), out _)); // some other property
        Assert.True(social.TryHandle(Whole(VassalA, 9001, 98765432109), out _));
        social.TryHandle(Update(bramsXp: uint.MaxValue), out _);
        Assert.Equal($"{98765432109:N0}", Bram());
        Assert.Equal($"{2500:N0}", social.Allegiance.Vassals[1].PassedUp());

        social.TryHandle(Event(Allegiance.LoginNotificationEvent, w => w.Write(VassalA).Write(0u)), out _);
        Assert.Equal($"{98765432109:N0}", Bram());

        social.TryHandle(Update(bramsXp: 700), out _); // swore again: the count started over
        Assert.Equal("700", Bram());
    }

    [Fact]
    public void Logged_in_bit_counts_members_online()
    {
        var social = new SocialState { PlayerGuid = Me };
        social.TryHandle(Update(), out _);
        var a = social.Allegiance;
        Assert.Equal(5, a.Known.Count);
        Assert.Equal(3, a.OnlineCount); // monarch, me, Bram
        Assert.True(a.Vassals[0].Online);
        Assert.False(a.Vassals[1].Online);
    }

    [Fact]
    public void Login_notification_flips_a_member_and_says_who()
    {
        var social = new SocialState { PlayerGuid = Me };
        social.TryHandle(Update(), out _);
        int changes = 0;
        social.AllegianceChanged += _ => changes++;

        Assert.True(social.TryHandle(Event(Allegiance.LoginNotificationEvent, w => w.Write(VassalB).Write(1u)), out var line));
        Assert.True(social.Allegiance.Vassals.Single(v => v.Guid == VassalB).Online);
        Assert.Equal(4, social.Allegiance.OnlineCount);
        Assert.Equal("Your vassal Ilsa has logged on.", line!.Text);

        social.TryHandle(Event(Allegiance.LoginNotificationEvent, w => w.Write(Monarch).Write(0u)), out line);
        Assert.False(social.Allegiance.Monarch!.Online);
        Assert.Equal("Your monarch Aldren Vale has logged off.", line!.Text);

        // Someone further down the tree: not in the update, nothing to change or say.
        var before = social.Allegiance;
        Assert.True(social.TryHandle(Event(Allegiance.LoginNotificationEvent, w => w.Write(0x50000099u).Write(1u)), out line));
        Assert.Same(before, social.Allegiance);
        Assert.Null(line);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void Titles_list_then_update_adds_and_shows()
    {
        var social = new SocialState { PlayerGuid = Me };
        social.TryHandle(Event(TitleList.ListEvent, w => w.Write(1u).Write(34u).Write(3).Write(1u).Write(34u).Write(491u)), out _);
        Assert.Equal(34u, social.Titles.Display);
        Assert.Equal(new uint[] { 1, 34, 491 }, social.Titles.Owned);

        social.TryHandle(Event(TitleList.UpdateEvent, w => w.Write(800u).Write(1u)), out _);
        Assert.Equal(800u, social.Titles.Display);
        Assert.Contains(800u, social.Titles.Owned);

        social.TryHandle(Event(TitleList.UpdateEvent, w => w.Write(1u).Write(0u)), out _);
        Assert.Equal(800u, social.Titles.Display);
        Assert.Equal(4, social.Titles.Owned.Count);
    }

    [Fact]
    public void Set_title_sends_the_id()
    {
        var m = ClientMessages.SetTitle(42, 761);
        var r = m.Reader();
        Assert.Equal(42u, r.ReadUInt32());
        Assert.Equal((uint)GameActionType.TitleSet, r.ReadUInt32());
        Assert.Equal(761u, r.ReadUInt32());
    }

    [Fact]
    public void Title_keys_hash_like_the_client_and_fall_back_to_readable_names()
    {
        Assert.Equal(0x0173C653u, AcClient.Core.Dat.Strings.CharacterTitles.Hash("ID_CharacterTitle_Bearer_of_Darkness"));
        Assert.Equal("Bearer of Darkness", AcClient.Core.Dat.Strings.CharacterTitles.FromKey("ID_CharacterTitle_Bearer_of_Darkness"));
    }
}
