using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Social;
using Xunit;

namespace AcClient.Core.Tests.Social;

/// <summary>The retail client's @commands: how they parse, and the game actions they send (read as ACE reads them).</summary>
public class GameCommandTests
{
    private static ChatCommand P(string input) => ChatCommand.Parse(input)!;

    /// <summary>The action id and its body.</summary>
    private static (uint Id, byte[] Body) Sent(string input)
    {
        var c = P(input);
        Assert.Equal(ChatCommandKind.Server, c.Kind);
        var m = c.Message!(42);
        Assert.Equal(Opcode.GameAction, m.Opcode);
        var r = m.Reader();
        Assert.Equal(42u, r.ReadUInt32());
        return (r.ReadUInt32(), m.Payload[8..]);
    }

    [Theory]
    [InlineData("@lifestone", 0x0063u)]
    [InlineData("/ls", 0x0063u)]
    [InlineData("@marketplace", 0x028Du)]
    [InlineData("@mp", 0x028Du)]
    [InlineData("@pkarena", 0x0027u)]
    [InlineData("@pklarena", 0x0026u)]
    [InlineData("@house recall", 0x0262u)]
    [InlineData("@house mansion_recall", 0x0278u)]
    [InlineData("@house alleg_recall", 0x0278u)]
    [InlineData("@allegiance hometown", 0x02ABu)]
    [InlineData("@house", 0x021Eu)]
    [InlineData("@house boot -all", 0x025Fu)]
    [InlineData("@house guest remove_all", 0x025Eu)]
    [InlineData("@house guest list", 0x024Du)]
    [InlineData("@house storage remove_all", 0x024Cu)]
    [InlineData("@consent who", 0x0217u)]
    [InlineData("@consent clear", 0x0216u)]
    [InlineData("@allegiance ban list", 0x02A3u)]
    [InlineData("@allegiance officer list", 0x02A6u)]
    [InlineData("@allegiance officer clear", 0x02A7u)]
    [InlineData("@allegiance title", 0x003Du)]
    [InlineData("@allegiance title clear", 0x003Eu)]
    [InlineData("@allegiance name", 0x0030u)]
    [InlineData("@allegiance name clear", 0x0031u)]
    [InlineData("@allegiance motd", 0x0255u)]
    [InlineData("@allegiance motd clear", 0x0256u)]
    public void Commands_without_arguments_send_their_action(string input, uint id)
    {
        var (sent, bytes) = Sent(input);
        var body = new PacketReader(bytes);
        Assert.Equal(id, sent);
        Assert.Equal(0, body.Remaining);
    }

    [Theory]
    [InlineData("@ab To arms")]
    [InlineData("@allegiance broadcast To arms")]
    public void A_broadcast_goes_to_the_allegiance_channel(string input)
    {
        var (sent, bytes) = Sent(input);
        var body = new PacketReader(bytes);
        Assert.Equal((0x0147u, 0x02000000u, "To arms"), (sent, body.ReadUInt32(), body.ReadString16L()));
    }

    [Theory] // what the client does itself: never said aloud to the server
    [InlineData("@consent on", "consent", "on")]
    [InlineData("@consent off", "consent", "off")]
    [InlineData("@corpse", "corpse", "")]
    public void Consent_and_corpse_are_the_clients(string input, string what, string rest)
    {
        var c = ChatCommand.Parse(input)!;
        Assert.Equal((ChatCommandKind.Local, what, rest), (c.Kind, c.Target, c.Text));
    }

    [Theory]
    [InlineData("", "3d 2h", "You have played for 3d 2h.")]
    [InlineData("Bob", "1y", "Bob has played for 1y.")]
    public void The_answer_to_age_is_a_chat_line(string name, string age, string text)
    {
        var w = new PacketWriter();
        w.Write(1u).Write(1u).Write(GameCommands.QueryAgeResponseEvent).WriteString16L(name).WriteString16L(age);
        Assert.True(new SocialState().TryHandle(new GameMessage(Opcode.GameEvent, w.ToArray(), MessageQueue.Event), out var line));
        Assert.Equal(text, line!.Text);
    }

    [Theory]
    [InlineData(5u, 6u, true)]
    [InlineData(5u, 0u, true)]  // fell to their death
    [InlineData(1u, 6u, false)] // the player's own death and kills have lines of their own
    [InlineData(5u, 1u, false)]
    public void A_death_nearby_is_told_once(uint victim, uint killer, bool told)
    {
        var w = new PacketWriter();
        w.WriteString16L("Bob was killed by a Drudge!").Write(victim).Write(killer);
        Assert.True(new SocialState { PlayerGuid = 1 }.TryHandle(new GameMessage(Opcode.PlayerKilled, w.ToArray()), out var line));
        Assert.Equal(told ? "Bob was killed by a Drudge!" : null, line?.Text);
    }

    [Theory]
    [InlineData("@consent remove Bob", 0x0218u)]
    [InlineData("@permit add Bob", 0x0219u)]
    [InlineData("@permit remove Bob", 0x021Au)]
    [InlineData("@house boot Bob", 0x024Au)]
    [InlineData("@house guest add Bob", 0x0245u)]
    [InlineData("@house guest remove Bob", 0x0246u)]
    [InlineData("@allegiance info Bob", 0x027Bu)]
    [InlineData("@allegiance ban add Bob", 0x02A1u)]
    [InlineData("@allegiance ban remove Bob", 0x02A2u)]
    [InlineData("@allegiance officer remove Bob", 0x02A5u)]
    [InlineData("@allegiance lock bypass Bob", 0x0040u)]
    public void Commands_with_a_name_send_it(string input, uint id)
    {
        var (sent, bytes) = Sent(input);
        var body = new PacketReader(bytes);
        Assert.Equal(id, sent);
        Assert.Equal("Bob", body.ReadString16L());
        Assert.Equal(0, body.Remaining);
    }

    [Theory]
    [InlineData("@afk", 0x000Fu, 1u)]
    [InlineData("@afk on", 0x000Fu, 1u)]
    [InlineData("@afk off", 0x000Fu, 0u)]
    [InlineData("@house open", 0x0247u, 1u)]
    [InlineData("@house close", 0x0247u, 0u)]
    [InlineData("@house hooks on", 0x0266u, 1u)]
    [InlineData("@house hooks off", 0x0266u, 0u)]
    [InlineData("@house guest add_allegiance", 0x0267u, 1u)]
    [InlineData("@house guest remove_allegiance", 0x0267u, 0u)]
    [InlineData("@house storage add_allegiance", 0x0268u, 1u)]
    [InlineData("@house storage remove_allegiance", 0x0268u, 0u)]
    [InlineData("@hslist villa", 0x0270u, 2u)]
    [InlineData("@house available apartment", 0x0270u, 4u)]
    [InlineData("@allegiance lock on", 0x003Fu, 2u)]
    [InlineData("@allegiance lock off", 0x003Fu, 1u)]
    [InlineData("@allegiance lock toggle", 0x003Fu, 3u)]
    [InlineData("@allegiance lock", 0x003Fu, 4u)]
    [InlineData("@allegiance lock bypass", 0x003Fu, 5u)]
    [InlineData("@allegiance lock bypass clear", 0x003Fu, 6u)]
    [InlineData("@age", 0x01C2u, 0u)]
    [InlineData("@birth", 0x01C4u, 0u)]
    public void Commands_with_a_number_send_it(string input, uint id, uint value)
    {
        var (sent, bytes) = Sent(input);
        var body = new PacketReader(bytes);
        Assert.Equal(id, sent);
        Assert.Equal(value, body.ReadUInt32());
        Assert.Equal(0, body.Remaining);
    }

    [Fact]
    public void Two_part_payloads_go_in_the_order_ace_reads_them()
    {
        var (id, b) = Sent("@house storage add Bob");
        var r = new PacketReader(b);
        Assert.Equal(0x0249u, id);
        Assert.Equal("Bob", r.ReadString16L());
        Assert.Equal(1u, r.ReadUInt32());

        (id, b) = Sent("@allegiance boot -account Bob Smith");
        r = new PacketReader(b);
        Assert.Equal(0x0277u, id);
        Assert.Equal("Bob Smith", r.ReadString16L());
        Assert.Equal(1u, r.ReadUInt32());

        (id, b) = Sent("@allegiance officer add 2 Bob");
        r = new PacketReader(b);
        Assert.Equal(0x003Bu, id);
        Assert.Equal("Bob", r.ReadString16L()); // name, then level
        Assert.Equal(2u, r.ReadUInt32());

        (id, b) = Sent("@allegiance title set 2 Captain of the Guard");
        r = new PacketReader(b);
        Assert.Equal(0x003Cu, id);
        Assert.Equal(2u, r.ReadUInt32());       // level, then title
        Assert.Equal("Captain of the Guard", r.ReadString16L());

        (id, b) = Sent("@allegiance chat kick Bob, spamming");
        r = new PacketReader(b);
        Assert.Equal(0x02A0u, id);
        Assert.Equal("Bob", r.ReadString16L());
        Assert.Equal("spamming", r.ReadString16L());

        (id, b) = Sent("@allegiance chat gag Bob");
        r = new PacketReader(b);
        Assert.Equal(0x0041u, id);
        Assert.Equal("Bob", r.ReadString16L());
        Assert.Equal(1u, r.ReadUInt32());

        (id, b) = Sent("@afk msg Back in five");
        r = new PacketReader(b);
        Assert.Equal(0x0010u, id);
        Assert.Equal("Back in five", r.ReadString16L());

        (id, b) = Sent("@allegiance motd set Raid at eight");
        r = new PacketReader(b);
        Assert.Equal(0x0254u, id);
        Assert.Equal("Raid at eight", r.ReadString16L());
    }

    [Theory]
    [InlineData("@die", "die")]
    [InlineData("@pklite", "pklite")]
    [InlineData("@house abandon", "abandon")]
    [InlineData("@chat off", "chat")]
    [InlineData("@notell on", "notell")]
    [InlineData("@filter -combat", "filter")]
    [InlineData("@join trade", "join")]
    [InlineData("@log mychat.txt", "log")]
    [InlineData("@retell see you", "retell")]
    [InlineData("@rt see you", "retell")]
    [InlineData("@mr thanks", "mr")]
    [InlineData("@squelch", "squelch")]
    [InlineData("@squelch -account Bob", "squelch")]
    [InlineData("@friends online", "friends-online")]
    [InlineData("@friends remove -all", "friends-clear")]
    [InlineData("@allegiance chat off", "allegchat")]
    [InlineData("@help house", "help")]
    [InlineData("@emotes", "emotes")]
    public void Client_commands_are_local(string input, string what)
    {
        var c = P(input);
        Assert.Equal(ChatCommandKind.Local, c.Kind);
        Assert.Equal(what, c.Target);
    }

    [Theory]
    [InlineData("@reply hi", ChatCommandKind.Reply, "hi")]
    [InlineData("@rp hi", ChatCommandKind.Reply, "hi")]
    [InlineData("@guild hi", ChatCommandKind.Group, "hi")]
    [InlineData("@ct WTS", ChatCommandKind.Room, "WTS")]
    [InlineData("@crp hello", ChatCommandKind.Room, "hello")]
    [InlineData("; waves", ChatCommandKind.Emote, "waves")]
    [InlineData(":smiles", ChatCommandKind.Emote, "smiles")]
    [InlineData(":)", ChatCommandKind.Say, ":)")]
    [InlineData("@send Bob, hi", ChatCommandKind.Tell, "hi")]
    public void Retail_aliases(string input, ChatCommandKind kind, string text)
    {
        var c = P(input);
        Assert.Equal(kind, c.Kind);
        Assert.Equal(text, c.Text);
    }

    [Theory]
    [InlineData("@speaker on")]
    [InlineData("@deaths")]
    [InlineData("@render fog off")]
    [InlineData("@framerate")]
    public void Left_out_commands_say_so(string input) => Assert.Equal(ChatCommandKind.Unknown, P(input).Kind);

    [Theory]
    [InlineData("@house guest add")]
    [InlineData("@hslist castle")]
    [InlineData("@permit Bob")]
    [InlineData("@allegiance officer add two Bob")]
    [InlineData("@allegiance frobnicate")]
    public void Bad_arguments_give_the_usage(string input) => Assert.Equal(ChatCommandKind.Usage, P(input).Kind);

    [Theory]
    [InlineData("*wave*", 0x13000087u)]
    [InlineData("*Warm Hands*", 0x13000119u)]
    [InlineData("*bowdeep*", 0x1300007Du)]
    [InlineData("*ymca*", 0x1200009Bu)]
    public void Standard_emotes_are_gestures(string input, uint motion)
    {
        var c = P(input);
        Assert.Equal(ChatCommandKind.Gesture, c.Kind);
        Assert.Equal(motion, c.Motion);
    }

    [Fact]
    public void Text_between_asterisks_that_is_no_emote_is_speech() => Assert.Equal(ChatCommandKind.Say, P("*sneezes*").Kind);

    /// <summary>Read the way ACE's RawMotionState reads it: the count above bit 11, the list after the other fields.</summary>
    [Fact]
    public void A_gesture_rides_in_move_to_state_after_the_keys()
    {
        var raw = new RawMotionState { Actions = [new RawMotionAction(0x13000087, 5)] };
        var m = MovementMessages.MoveToState(42, raw, new Position(0xA9B40011, default, System.Numerics.Quaternion.Identity), default, contact: true);
        var r = m.Reader();
        r.ReadUInt32();
        Assert.Equal(0xF61Cu, r.ReadUInt32());
        uint packed = r.ReadUInt32();
        Assert.Equal(1u, packed >> 11);
        Assert.Equal(0x1u, packed & 0x7FF);          // the hold key only
        Assert.Equal((uint)HoldKey.None, r.ReadUInt32());
        Assert.Equal((ushort)0x0087, r.ReadUInt16());
        ushort stamp = r.ReadUInt16();
        Assert.Equal(5, stamp & 0x7FFF);
        Assert.Equal(1, stamp >> 15);                // the client's own action
        Assert.Equal(1f, r.ReadSingle());
    }
}
