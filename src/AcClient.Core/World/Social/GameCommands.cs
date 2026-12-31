using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Social;

/// <summary>
/// The retail client's commands that become a game action for the server: @age, @lifestone,
/// @house, @allegiance, @consent and so on, with ACE's action ids and payloads. Commands the
/// client answers itself (@chat, @filter, @log ...) are <see cref="ChatCommandKind.Local"/>.
/// </summary>
public static class GameCommands
{
    // Game action ids (ACE's GameActionType).
    public const uint SetAfkMode = 0x000F, SetAfkMessage = 0x0010, QueryAllegianceName = 0x0030, ClearAllegianceName = 0x0031,
        SetAllegianceName = 0x0033, SetAllegianceOfficer = 0x003B, SetAllegianceOfficerTitle = 0x003C,
        ListAllegianceOfficerTitles = 0x003D, ClearAllegianceOfficerTitles = 0x003E, AllegianceLockAction = 0x003F,
        SetAllegianceApprovedVassal = 0x0040, AllegianceChatGag = 0x0041, ModifyAccountSquelch = 0x0059,
        TeleToLifestone = 0x0063, QueryAge = 0x01C2, QueryBirth = 0x01C4, ClearConsentList = 0x0216,
        DisplayConsentList = 0x0217, RemoveFromConsentList = 0x0218, AddPlayerPermission = 0x0219,
        RemovePlayerPermission = 0x021A, HouseQuery = 0x021E, AbandonHouse = 0x021F, AddPermanentGuest = 0x0245,
        RemovePermanentGuest = 0x0246, SetOpenHouseStatus = 0x0247, ChangeStoragePermission = 0x0249,
        BootHouseGuest = 0x024A, RemoveAllStoragePermission = 0x024C, RequestFullGuestList = 0x024D,
        SetMotd = 0x0254, QueryMotd = 0x0255, ClearMotd = 0x0256, RemoveAllPermanentGuests = 0x025E,
        BootEveryone = 0x025F, TeleToHouse = 0x0262, SetHooksVisibility = 0x0266,
        ModifyAllegianceGuestPermission = 0x0267, ModifyAllegianceStoragePermission = 0x0268,
        ListAvailableHouses = 0x0270, BreakAllegianceBoot = 0x0277, TeleToMansion = 0x0278, Suicide = 0x0279,
        AllegianceInfoRequest = 0x027B, TeleToMarketPlace = 0x028D, EnterPkLite = 0x028F,
        AllegianceChatBoot = 0x02A0, AddAllegianceBan = 0x02A1, RemoveAllegianceBan = 0x02A2,
        ListAllegianceBans = 0x02A3, RemoveAllegianceOfficer = 0x02A5, ListAllegianceOfficers = 0x02A6,
        ClearAllegianceOfficers = 0x02A7, RecallAllegianceHometown = 0x02AB,
        TeleToPklArena = 0x0026, TeleToPkArena = 0x0027;

    /// <summary>The server's answer to @age: a name ("" for the player), then the age in words.</summary>
    public const uint QueryAgeResponseEvent = 0x01C3;

    /// <summary>AllegianceLockAction: the lock's sub-commands.</summary>
    public const uint LockOff = 1, LockOn = 2, LockToggle = 3, LockCheck = 4, LockShowApproved = 5, LockClearApproved = 6;

    /// <summary>House types for @hslist, as ACE numbers them.</summary>
    public static readonly IReadOnlyDictionary<string, uint> HouseTypes = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
    {
        ["cottage"] = 1, ["villa"] = 2, ["mansion"] = 3, ["apartment"] = 4,
    };

    public static Func<uint, GameMessage> Action(uint id, Action<PacketWriter>? body = null) =>
        s => ClientMessages.GameAction(s, (GameActionType)id, body);

    private static Func<uint, GameMessage> Named(uint id, string name) => Action(id, w => w.WriteString16L(name));
    private static Func<uint, GameMessage> Flag(uint id, bool on) => Action(id, w => w.Write(on ? 1u : 0u));
    private static Func<uint, GameMessage> Number(uint id, uint value) => Action(id, w => w.Write(value));

    private static ChatCommand Send(Func<uint, GameMessage> message) => new(ChatCommandKind.Server) { Message = message };
    private static ChatCommand Usage(string usage) => new(ChatCommandKind.Usage, usage);
    private static ChatCommand Local(string what, string rest = "") => new(ChatCommandKind.Local, rest, what);

    private static (string Word, string Tail) Split(string text)
    {
        text = text.Trim();
        int space = text.IndexOf(' ');
        return space < 0 ? (text.ToLowerInvariant(), "") : (text[..space].ToLowerInvariant(), text[(space + 1)..].Trim());
    }

    /// <summary>A line to the whole allegiance (officers only, the server checks), whoever left its chat room.</summary>
    private static ChatCommand Broadcast(string text) => Send(s => ChatMessages.ChannelSend(s, GroupChannel.Allegiance, text));

    private static bool? OnOff(string word) => word switch { "on" => true, "off" => false, _ => null };

    /// <summary>The command for <paramref name="verb"/>, or null when it is not one of these.</summary>
    public static ChatCommand? Parse(string verb, string rest)
    {
        switch (verb)
        {
            case "age": return Send(Number(QueryAge, 0));
            case "birth": return Send(Number(QueryBirth, 0));
            case "lifestone" or "ls": return Send(Action(TeleToLifestone));
            case "marketplace" or "mp": return Send(Action(TeleToMarketPlace));
            case "pkarena": return Send(Action(TeleToPkArena));
            case "pklarena": return Send(Action(TeleToPklArena));
            // Both cost something: the client asks for the command a second time first.
            case "die": return Local("die");
            case "pklite": return Local("pklite");
            case "afk": return Afk(rest);
            case "consent": return Consent(rest);
            case "permit": return Permit(rest);
            case "corpse": return Local("corpse");
            case "house": return House(rest);
            case "hslist": return HsList(rest);
            case "allegiance": return Allegiance(rest);
            case "ab": return rest == "" ? Usage("Usage: @ab message") : Broadcast(rest);
            default: return null;
        }
    }

    private static ChatCommand Afk(string rest)
    {
        var (word, text) = Split(rest);
        return word switch
        {
            "" or "on" => Send(Flag(SetAfkMode, true)),
            "off" => Send(Flag(SetAfkMode, false)),
            // With no text the server goes back to its default message.
            "msg" or "message" => text.Length > 192 ? Usage("An AFK message can be at most 192 characters.") : Send(Named(SetAfkMessage, text)),
            _ => Usage("Usage: @afk [on|off|msg message]"),
        };
    }

    private static ChatCommand Consent(string rest)
    {
        var (word, name) = Split(rest);
        return word switch
        {
            "who" or "" => Send(Action(DisplayConsentList)),
            "clear" => Send(Action(ClearConsentList)),
            "remove" when name != "" => Send(Named(RemoveFromConsentList, name)),
            "on" or "off" => Local("consent", word), // a character option
            _ => Usage("Usage: @consent [on|off|who|clear|remove name]"),
        };
    }

    private static ChatCommand Permit(string rest)
    {
        var (word, name) = Split(rest);
        return (word, name) switch
        {
            ("add", not "") => Send(Named(AddPlayerPermission, name)),
            ("remove", not "") => Send(Named(RemovePlayerPermission, name)),
            _ => Usage("Usage: @permit add|remove name"),
        };
    }

    private static ChatCommand HsList(string rest) =>
        HouseTypes.TryGetValue(rest.Trim(), out uint type) ? Send(Number(ListAvailableHouses, type))
            : Usage("Usage: @hslist apartment|cottage|villa|mansion");

    private static ChatCommand House(string rest)
    {
        var (word, more) = Split(rest);
        var (sub, name) = Split(more);
        switch (word)
        {
            case "": return Send(Action(HouseQuery));
            case "recall": return Send(Action(TeleToHouse));
            case "mansion_recall" or "alleg_recall": return Send(Action(TeleToMansion));
            case "abandon": return Local("abandon");
            case "open": return Send(Flag(SetOpenHouseStatus, true));
            case "close": return Send(Flag(SetOpenHouseStatus, false));
            case "hooks" when OnOff(sub) is { } on: return Send(Flag(SetHooksVisibility, on));
            case "available": return HsList(more);
            case "boot" when more == "-all": return Send(Action(BootEveryone));
            case "boot" when more != "": return Send(Named(BootHouseGuest, more));
            case "guest":
                return (sub, name) switch
                {
                    ("add", not "") => Send(Named(AddPermanentGuest, name)),
                    ("remove", not "") => Send(Named(RemovePermanentGuest, name)),
                    ("add_allegiance", _) => Send(Flag(ModifyAllegianceGuestPermission, true)),
                    ("remove_allegiance", _) => Send(Flag(ModifyAllegianceGuestPermission, false)),
                    ("remove_all", _) => Send(Action(RemoveAllPermanentGuests)),
                    ("list" or "", _) => Send(Action(RequestFullGuestList)),
                    _ => Usage("Usage: @house guest add|remove name, add_allegiance, remove_allegiance, remove_all, list"),
                };
            case "storage":
                return (sub, name) switch
                {
                    ("add", not "") => Send(Action(ChangeStoragePermission, w => { w.WriteString16L(name); w.Write(1u); })),
                    ("remove", not "") => Send(Action(ChangeStoragePermission, w => { w.WriteString16L(name); w.Write(0u); })),
                    ("add_allegiance", _) => Send(Flag(ModifyAllegianceStoragePermission, true)),
                    ("remove_allegiance", _) => Send(Flag(ModifyAllegianceStoragePermission, false)),
                    ("remove_all", _) => Send(Action(RemoveAllStoragePermission)),
                    _ => Usage("Usage: @house storage add|remove name, add_allegiance, remove_allegiance, remove_all"),
                };
            default:
                return Usage("Usage: @house recall, mansion_recall, open, close, hooks on|off, boot name|-all, guest ..., storage ..., available type, abandon");
        }
    }

    private static ChatCommand Allegiance(string rest)
    {
        var (word, more) = Split(rest);
        var (sub, tail) = Split(more);
        switch (word)
        {
            case "hometown": return Send(Action(RecallAllegianceHometown));
            case "info" when more != "": return Send(Named(AllegianceInfoRequest, more));
            case "boot":
            {
                bool account = sub == "-account";
                string name = account ? tail : more;
                return name == "" ? Usage("Usage: @allegiance boot [-account] name")
                    : Send(Action(BreakAllegianceBoot, w => { w.WriteString16L(name); w.Write(account ? 1u : 0u); }));
            }
            case "ban":
                return (sub, tail) switch
                {
                    ("add", not "") => Send(Named(AddAllegianceBan, tail)),
                    ("remove", not "") => Send(Named(RemoveAllegianceBan, tail)),
                    ("list" or "", _) => Send(Action(ListAllegianceBans)),
                    _ => Usage("Usage: @allegiance ban add|remove name, or ban list"),
                };
            case "chat":
                switch (sub)
                {
                    case "on" or "off": return Local("allegchat", sub);
                    case "gag" when tail != "": return Send(Action(AllegianceChatGag, w => { w.WriteString16L(tail); w.Write(1u); }));
                    case "ungag" when tail != "": return Send(Action(AllegianceChatGag, w => { w.WriteString16L(tail); w.Write(0u); }));
                    case "kick" when tail != "":
                    {
                        int comma = tail.IndexOf(',');
                        string name = comma < 0 ? tail : tail[..comma].Trim();
                        string reason = comma < 0 ? "" : tail[(comma + 1)..].Trim();
                        return Send(Action(AllegianceChatBoot, w => { w.WriteString16L(name); w.WriteString16L(reason); }));
                    }
                    default: return Usage("Usage: @allegiance chat on|off, kick name[, reason], gag name, ungag name");
                }
            case "broadcast": return more == "" ? Usage("Usage: @allegiance broadcast message") : Broadcast(more);
            case "officer":
            {
                if (sub is "add" or "set")
                {
                    var (level, name) = Split(tail);
                    return uint.TryParse(level, out uint n) && name != ""
                        ? Send(Action(SetAllegianceOfficer, w => { w.WriteString16L(name); w.Write(n); }))
                        : Usage("Usage: @allegiance officer add level name");
                }
                return (sub, tail) switch
                {
                    ("remove", not "") => Send(Named(RemoveAllegianceOfficer, tail)),
                    ("clear", _) => Send(Action(ClearAllegianceOfficers)),
                    ("list" or "", _) => Send(Action(ListAllegianceOfficers)),
                    _ => Usage("Usage: @allegiance officer add|set level name, remove name, clear, list"),
                };
            }
            case "title":
            {
                if (sub == "set")
                {
                    var (level, title) = Split(tail);
                    return uint.TryParse(level, out uint n) && title != ""
                        ? Send(Action(SetAllegianceOfficerTitle, w => { w.Write(n); w.WriteString16L(title); }))
                        : Usage("Usage: @allegiance title set level title");
                }
                return sub switch
                {
                    "clear" => Send(Action(ClearAllegianceOfficerTitles)),
                    "list" or "" => Send(Action(ListAllegianceOfficerTitles)),
                    _ => Usage("Usage: @allegiance title set level title, clear, list"),
                };
            }
            case "name":
                return (sub, tail) switch
                {
                    ("set", not "") => Send(Named(SetAllegianceName, tail)),
                    ("clear", _) => Send(Action(ClearAllegianceName)),
                    ("", _) => Send(Action(QueryAllegianceName)),
                    _ => Usage("Usage: @allegiance name [set name|clear]"),
                };
            case "lock":
                switch (sub)
                {
                    case "on": return Send(Number(AllegianceLockAction, LockOn));
                    case "off": return Send(Number(AllegianceLockAction, LockOff));
                    case "toggle": return Send(Number(AllegianceLockAction, LockToggle));
                    case "check" or "": return Send(Number(AllegianceLockAction, LockCheck));
                    case "bypass" when tail == "": return Send(Number(AllegianceLockAction, LockShowApproved));
                    case "bypass" when tail.Equals("clear", StringComparison.OrdinalIgnoreCase): return Send(Number(AllegianceLockAction, LockClearApproved));
                    case "bypass": return Send(Named(SetAllegianceApprovedVassal, tail));
                    default: return Usage("Usage: @allegiance lock on|off|toggle|check, or lock bypass [name|clear]");
                }
            case "motd":
                return (sub, tail) switch
                {
                    ("set", not "") => Send(Named(SetMotd, tail)),
                    ("clear", _) => Send(Action(ClearMotd)),
                    ("", _) => Send(Action(QueryMotd)),
                    _ => Usage("Usage: @allegiance motd [set text|clear]"),
                };
            default:
                return Usage("Usage: @allegiance boot, ban, info, chat, broadcast, officer, title, name, lock, hometown, motd (@help allegiance)");
        }
    }

    /// <summary>
    /// The standard emotes (*wave*) with every name the original client took for them, spaces left
    /// out. YMCA's id has another class byte, but only the low 16 bits go over the wire.
    /// </summary>
    private static readonly (uint Motion, string Names)[] GestureNames =
    [
        (0x4300011B, "afk awayfromkeyboard away"),
        (0x13000088, "akimbo heroic super"),
        (0x43000149, "atease"),
        (0x420000F9, "atoyot"),
        (0x1300007A, "beckon beckons comehere come"),
        (0x1300007B, "bcingu bcinu beseeingyou"),
        (0x1300007C, "blowkiss kiss kisses"),
        (0x1300007D, "bowdeep bow bows"),
        (0x1300004C, "cheer happy joy whoohoo woohoo woo-hoo yay yeppie"),
        (0x1300007E, "applause claphands clap claps"),
        (0x430000ED, "clappinghands clapping"),
        (0x13000091, "cower cringe cringes flinch"),
        (0x430000EE, "crossarms"),
        (0x1300007F, "cries cry sad"),
        (0x4300011A, "curtsey curtsy"),
        (0x13000151, "dancestep"),
        (0x43000144, "crazydance dancecrazy dancelikeadrudge dance drudgedance"),
        (0x13000152, "musicalchair"),
        (0x43000148, "haveaseat offerseat"),
        (0x13000089, "biglaugh heartylaugh lol"),
        (0x13000135, "available helper"),
        (0x13000092, "kneel kneels"),
        (0x1300014F, "knock"),
        (0x13000080, "haha ha hahhah hah ha-ha hah-hah hehe hehheh heh he-he hehehe heh-heh laugh laughs roflmao"),
        (0x430000F6, "lean"),
        (0x4300011C, "meditate praykneel"),
        (0x13000082, "drink drinks mimedrink mimedrinking"),
        (0x13000081, "eat eats mimeeat mimeeating"),
        (0x130000CB, "mock pointandlaugh rofl"),
        (0x13000083, "k nod nods ok okay yes"),
        (0x1300014A, "nudgeleft"),
        (0x1300014B, "nudgeright"),
        (0x13000093, "grovel grovels plead pleads please"),
        (0x1300014E, "pointdown"),
        (0x43000143, "pointdownstate pointingdown pointsdown"),
        (0x1300014C, "pointleft"),
        (0x43000140, "gauche pointleftstate pointingleft pointsleft"),
        (0x1300014D, "pointright"),
        (0x43000141, "droit pointrightstate pointingright pointsright"),
        (0x13000084, "point points there"),
        (0x43000145, "opossum playdead playpossum possum"),
        (0x130000CA, "pray"),
        (0x43000146, "readabook readsomething read"),
        (0x1300008A, "salute salutes yessir"),
        (0x13000150, "lookout peer scanhorizon scan"),
        (0x1300008B, "huh? scratchhead scratcheshead"),
        (0x430000F4, "hmm hmmm hmmmm itchy scratchinghead scratching"),
        (0x13000079, "angry shakefist shakesfist"),
        (0x430000EA, "gettingangry shakingfist"),
        (0x13000085, "no nope shakehead shakeshead"),
        (0x13000094, "brrr cold shiver shivers shudder shudders"),
        (0x13000095, "goaway shoo shoos"),
        (0x13000086, "beatsme dunno gotme idon'tknow idunno idontknow shrug shrugs"),
        (0x4300013F, "getreallycomfortable sitback sitsback sittingback"),
        (0x4300013E, "crossleg crosslegs getcomfortable sitcrosslegged sitscrosslegged sittingcrosslegged"),
        (0x4300013D, "asseoir sitdown sit sitsdown sits sitting"),
        (0x13000096, "slouch slouches"),
        (0x1300008C, "doh! doh oops slaphead smackhead smackshead v8"),
        (0x43000118, "snowangel"),
        (0x13000097, "spit spits"),
        (0x13000098, "giveup surrender surrenders"),
        (0x43000142, "talktohand talktothehand"),
        (0x1300008D, "tapfoot tappingfoot tapsfoot wait"),
        (0x130000CC, "i'malittleteapot teapot"),
        (0x43000147, "think thinker"),
        (0x13000119, "blowhands blowinhands blowonhands warmhands warmuphands"),
        (0x13000087, "hello hi howdy wave wave1 waves"),
        (0x1300008E, "wavehigh wave2 waveshigh"),
        (0x1300008F, "wavelow wave3 waveslow"),
        (0x430000F1, "wavinghand waving"),
        (0x1300009A, "winded"),
        (0x13000099, "stop stops whoa woah"),
        (0x13000090, "stretch stretches tired yawn yawns"),
        (0x1200009B, "ymca"),
    ];

    /// <summary>Name → motion for every standard emote.</summary>
    public static readonly IReadOnlyDictionary<string, uint> Gestures = GestureNames
        .SelectMany(g => g.Names.Split(' ').Select(name => (name, g.Motion)))
        .ToDictionary(g => g.name, g => g.Motion, StringComparer.OrdinalIgnoreCase);

    /// <summary>Emotes that are only ever a pose (*sit*, *cross arms*): there is no other form of them.</summary>
    private static readonly uint[] PoseOnly =
    [
        0x430000EA, 0x430000ED, 0x430000EE, 0x430000F1, 0x430000F4, 0x430000F6, 0x420000F9, 0x43000118,
        0x4300011A, 0x4300011B, 0x4300011C, 0x4300013D, 0x4300013E, 0x4300013F, 0x43000140, 0x43000141,
        0x43000142, 0x43000143, 0x43000144, 0x43000145, 0x43000146, 0x43000147, 0x43000148, 0x43000149,
    ];

    /// <summary>
    /// The emotes that are poses kept until you move, with the pose's motion. These go to the server
    /// as what the character is doing (the forward command), not as a one-off action: ACE takes
    /// only the pose for them and throws the one-off form away.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, uint> HeldPoses = new Dictionary<uint, uint>(PoseOnly.Select(p => KeyValuePair.Create(p, p)))
    {
        [0x130000CA] = 0x430000EB, // pray
        [0x1300007D] = 0x430000EC, // bow
        [0x13000084] = 0x430000F0, // point
        [0x13000088] = 0x430000F2, // akimbo
        [0x1300008A] = 0x430000F3, // salute
        [0x1300008D] = 0x430000F5, // tap foot
        [0x13000092] = 0x430000F7, // kneel
        [0x13000093] = 0x430000F8, // plead
        [0x13000096] = 0x430000FA, // slouch
        [0x13000098] = 0x430000FB, // surrender
        [0x13000099] = 0x430000FC, // woah
        [0x1300009A] = 0x430000FD, // winded
        [Crouch] = Crouch,
        [Sit] = Sit,
        [LieDown] = LieDown,
    };

    /// <summary>
    /// The resting poses, on keys rather than among the emotes. The server restores health and
    /// stamina faster in them (crouching a little, lying down the most) and enemies hit harder.
    /// </summary>
    public const uint Crouch = 0x41000012, Sit = 0x41000013, LieDown = 0x41000014;

    public static bool IsResting(uint motion) => motion is Crouch or Sit or LieDown;

    /// <summary>The names the help shows, in its order.</summary>
    public const string GestureList =
        "ShakeFist, Beckon, BeSeeingYou, BlowKiss, BowDeep, ClapHands, Cry, Laugh, Nod, Point, Shrug, Wave, Akimbo, HeartyLaugh, "
        + "Salute, TapFoot, WaveHigh, WaveLow, Yawn, Stretch, Cringe, Kneel, Plead, Shiver, Shoo, Slouch, Spit, Surrender, Woah, "
        + "Winded, YMCA, Eat, Drink, Teapot, Pray, Mock, Cheer, Helper, Warm Hands, Scratch Head, Shake Head, Smack Head, "
        + "AFK, At Ease, ATOYOT, Cross Arms, Cross Legs, Curtsey, Dance, Dance Step, Have A Seat, Hmmm, Knock, Lean, Meditate, Musical Chair, "
        + "Nudge Left, Nudge Right, Play Dead, Point Down, Point Left, Point Right, Pointing Down, Pointing Left, Pointing Right, "
        + "Read, Scan Horizon, Sit, Sit Back, Snow Angel, Talk To The Hand, Think, Waving, Clapping, Shaking Fist";

    /// <summary>"*wave*" (spaces and case aside) → the wave motion; null for anything else.</summary>
    public static uint? Gesture(string text)
    {
        text = text.Trim();
        if (text.Length < 3 || text[0] != '*' || text[^1] != '*') return null;
        string name = text[1..^1].Replace(" ", "");
        return Gestures.TryGetValue(name, out uint motion) ? motion : null;
    }
}
