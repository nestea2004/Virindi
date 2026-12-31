using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Session;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Social;

/// <summary>
/// A development view of the chat and social frames with made-up traffic, no login needed. The
/// fellowship, friends and room lines are fed through <see cref="AcClient.Core.World.Social.SocialState"/>
/// as hand-built server payloads, so the parsers are exercised too. "editor" also opens the filter editor.
/// </summary>
public partial class SocialPreview : Control
{
    private const uint Me = 0x50000001, Bob = 0x50000002, Sue = 0x50000003, Ann = 0x50000004;
    private readonly bool _editor;
    private readonly string _page;
    private readonly GameClient _client = new();

    public SocialPreview(bool editor = false, string page = "Friends")
    {
        _editor = editor;
        _page = page;
    }

    public override void _Ready()
    {
        Theme = Palette.CreateTheme();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(new ColorRect { Color = new Color(0.22f, 0.30f, 0.26f), AnchorRight = 1, AnchorBottom = 1 });

        var player = new UnitFrame(270, Palette.Health, Palette.Stamina, Palette.Mana) { Position = new Vector2(16, 16) };
        AddChild(player);
        player.SetUnitName("Aerin");
        player.SetBadge("42");
        player.SetBar(0, new AcClient.Core.World.Vital(180, 200));
        player.SetBar(1, new AcClient.Core.World.Vital(250, 300));
        player.SetBar(2, new AcClient.Core.World.Vital(90, 160));

        var chat = new ChatFrame(_client, persist: false);
        chat.AnchorTop = chat.AnchorBottom = 1;
        chat.OffsetLeft = chat.OffsetRight = 16;
        chat.OffsetTop = chat.OffsetBottom = -16;
        chat.GrowVertical = GrowDirection.Begin;
        AddChild(chat);
        _client.Chat += chat.Append;

        var (_, friends) = SocialFrames.Attach(this, _client, chat, new Vector2(16, 16 + player.GetCombinedMinimumSize().Y + 8));

        Feed();
        foreach (var line in Lines()) chat.Append(line);
        chat.Commands.TryHandle("/frobnicate");
        chat.Commands.TryHandle("/tell Bob");
        friends.Open(Enum.TryParse<SocialWindow.Page>(_page.Replace("No", ""), true, out var p) ? p : SocialWindow.Page.Friends);
        friends.Position = new Vector2(700, 100);
        friends.ShowIgnored(["Spammer Steve", "Gold Seller"]);
        if (_page.Equals("NoFellowship", StringComparison.OrdinalIgnoreCase)) Callable.From(() => friends.ShowFellowship(null)).CallDeferred();
        var monarch = new AcClient.Core.World.Social.AllegianceMember(0x50000010, "Aerlinthe", 180, 9, 2, 1, 200, 220, true, 0, 0);
        var self = new AcClient.Core.World.Social.AllegianceMember(Me, "Aerin", 42, 3, 1, 1, 80, 90, true, 0, 0);
        friends.ShowAllegiance(new AcClient.Core.World.Social.Allegiance("Order of the Golden Drudge", 3, 412, 6,
            monarch, monarch, self,
            [new(Bob, "Bob the Bold", 38, 2, 1, 1, 40, 30, true, 0, 0), new(0x50000020, "Quiet Quinn", 22, 1, 2, 3, 10, 5, false, 0, 0)])
        {
            Motd = "Allegiance meeting at the Hall tonight. Bring your spare trade notes for the new members.",
            MotdSetBy = "Aerlinthe",
            Officers = new Dictionary<uint, uint> { [Me] = 2, [Bob] = 1, [0x50000099] = 3 },
            OfficerTitles = ["Herald"],
            HometownCell = 0xA9B40019,
        });
        // "--shot file.png": save a frame once the window has laid out, and quit.
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--shot") is >= 0 and var shot && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(2.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
        if (_editor) { chat.Commands.TryHandle("/timestamps"); chat.CallDeferred("ShowFilterEditor"); CallDeferred(MethodName.TickBoxes); }
    }

    private static IEnumerable<ChatLine> Lines() =>
    [
        new(ChatMessageType.System, "", "Welcome to Asheron's Call!"),
        new(ChatMessageType.Speech, "Bob", "Anyone heading to the Mana Barrier?"),
        new(ChatMessageType.Emote, "Sue", "waves to everyone."),
        new(ChatMessageType.Tell, "Ann", "Got your package, thanks!", "Tell"),
        new(ChatMessageType.Tell, "Me", "Buy more tapers.", "Tell") { ToSelf = true },
        new(ChatMessageType.OutgoingTell, "", "You tell Ann, \"Anytime.\""),
        new(ChatMessageType.Channel, "Bob", "Pulling the next room.", "Fellowship"),
        new(ChatMessageType.Channel, "You", "Ready.", "Fellowship"),
        new(ChatMessageType.Channel, "Monarch Aerlinthe", "Allegiance meeting at the Hall tonight.", "Allegiance"),
        new(ChatMessageType.CombatSelf, "", "You slash the Drudge Skulker for 24 points of damage!"),
        new(ChatMessageType.CombatEnemy, "", "The Drudge Skulker hits your arm for 6 points of damage."),
        new(ChatMessageType.Magic, "", "You cast Strength Self VI on yourself."),
    ];

    /// <summary>Hand-built server payloads through the social parser.</summary>
    private void Feed()
    {
        void Event(uint type, Action<PacketWriter> body)
        {
            var w = new PacketWriter();
            w.Write(Me).Write(1u).Write(type);
            body(w);
            if (_client.Social.TryHandle(new GameMessage(Opcode.GameEvent, w.ToArray()), out var line) && line is not null) Emit(line);
        }
        void Fellow(PacketWriter w, uint guid, string name, uint level, uint hp, uint maxHp, uint st, uint maxSt, uint mana, uint maxMana)
        {
            w.Write(guid).Write(0u).Write(0u).Write(level).Write(maxHp).Write(maxSt).Write(maxMana).Write(hp).Write(st).Write(mana).Write(0x10u);
            w.WriteString16L(name);
        }
        void Room(uint room, string sender, string text)
        {
            var body = new PacketWriter();
            body.Write(room).WriteUnicodeString(sender).WriteUnicodeString(text).Write(0x0Cu).Write(Bob).Write(0u).Write(room);
            var w = new PacketWriter();
            w.Write((uint)(32 + body.Length)).Write(1u).Write(1u).Write(1u).Write(0x000B00B5u).Write(1u).Write(0x000B00B5u).Write(0u);
            w.Write((uint)body.Length).Write(body.Span);
            if (_client.Social.TryHandle(new GameMessage(Opcode.TurbineChat, w.ToArray()), out var line) && line is not null) Emit(line);
        }

        _client.Social.PlayerGuid = Me;
        Event(ChatMessages.FellowshipFullUpdateEvent, w =>
        {
            w.Write((ushort)3).Write((ushort)16);
            Fellow(w, Me, "Aerin", 42, 180, 200, 250, 300, 90, 160);
            Fellow(w, Bob, "Bob the Bold", 38, 60, 190, 210, 260, 40, 120);
            Fellow(w, Sue, "Sue", 51, 230, 230, 120, 330, 300, 310);
            w.WriteString16L("Drudge Hunters");
            w.Write(Me).Write(1u).Write(1u).Write(1u).Write(0u);
            w.Write((ushort)0).Write((ushort)32).Write((ushort)0).Write((ushort)32);
        });
        // "BigFellowship": a full fellowship, scrolled down, whose next update must not move the list.
        void Big() => Event(ChatMessages.FellowshipFullUpdateEvent, w =>
        {
            w.Write((ushort)9).Write((ushort)16);
            for (uint i = 0; i < 9; i++) Fellow(w, Me + i, i == 0 ? "Aerin" : $"Fellow {i + 1}", 42 + i, 180 - i * 15, 200, 250, 300, 90, 160);
            w.WriteString16L("Drudge Hunters");
            w.Write(Me).Write(1u).Write(1u).Write(1u).Write(0u);
            w.Write((ushort)0).Write((ushort)32).Write((ushort)0).Write((ushort)32);
        });
        if (_page.Equals("BigFellowship", StringComparison.OrdinalIgnoreCase))
        {
            Big();
            GetTree().CreateTimer(0.6).Timeout += () => GetChildren().OfType<PartyFrame>().First().FindChildren("*", nameof(ScrollContainer), true, false).OfType<ScrollContainer>().First().ScrollVertical = 130;
            GetTree().CreateTimer(1.0).Timeout += Big;
        }
        Event(ChatMessages.FriendsListUpdateEvent, w =>
        {
            w.Write(3u);
            foreach (var (guid, name, online) in new[] { (Bob, "Bob the Bold", true), (Ann, "Ann", true), (0x50000009u, "Old Gerald", false) })
                w.Write(guid).Write(online ? 1u : 0u).Write(0u).WriteString16L(name).Write(0u).Write(0u);
            w.Write(0u);
        });
        Room(4, "Kira", "LF2M for Colosseum, need a healer.");
        Room(3, "Merchant Joe", "WTS Shadow armor, tell me offers.");
        Room(2, "Wanderer", "Is the portal to Ayan Baqur still bugged?");
    }

    /// <summary>Ticks two boxes in the open filter editor so the screenshot shows both states.</summary>
    private void TickBoxes()
    {
        var boxes = FindChildren("*", "CheckBox", true, false).OfType<CheckBox>().ToList();
        foreach (var box in boxes.Where(b => b.Text is "Trade" or "LFG")) box.ButtonPressed = true;
    }

    private readonly List<ChatLine> _pending = new();
    private void Emit(ChatLine line) => _pending.Add(line);

    public override void _Process(double delta)
    {
        // Room lines arrive via the client's Chat path in a real session; here they are replayed once.
        if (_pending.Count == 0) return;
        var chat = GetChildren().OfType<ChatFrame>().First();
        foreach (var line in _pending) chat.Append(line);
        _pending.Clear();
    }
}
