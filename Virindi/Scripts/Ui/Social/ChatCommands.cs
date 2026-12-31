using Godot;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Character;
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

    /// <summary>"*wave*": play a standard emote's motion (the player controller sends it).</summary>
    public Action<uint>? GestureRequested { get; set; }
    /// <summary>"@loc": where the player is, as text; null when not in the world.</summary>
    public Func<string?>? LocationText { get; set; }
    /// <summary>@fillcomps: puts the components to refill on the vendor's list; says what happened.</summary>
    public Func<string>? FillComponents { get; set; }

    /// <summary>"/bug what went wrong": writes a bug report; says where it is.</summary>
    public Func<string, string>? BugReport { get; set; }

    /// <summary>@objinfo: what the client knows about the selected object and what it drew for it.</summary>
    public Func<string?>? ObjectInfoText { get; set; }
    /// <summary>"@title text": rename the chat window's current tab.</summary>
    public event Action<string>? TitleRequested;

    /// <summary>"/lt ...": the LifeTank macro's commands (null when the macro isn't running in this client).</summary>
    public Action<string>? LifeTankCommand { get; set; }

    /// <summary>Who "/r" replies to: the sender of the last tell.</summary>
    public string? ReplyTarget { get; set; }
    /// <summary>Who "@retell" goes to: the last person told.</summary>
    public string? RetellTarget { get; private set; }
    private string? _lastMonarchCaller, _lastPatronCaller;

    // @chat off, @notell on, @filter, @leave: what the player chose not to see.
    private bool _speechOff, _tellsOff;
    private readonly HashSet<ChatMessageType> _filtered = new();
    /// <summary>Rooms left here only: those with a "listen" option are left on the server, which keeps it with the character.</summary>
    private readonly HashSet<string> _left = new(StringComparer.OrdinalIgnoreCase);
    private StreamWriter? _log;
    private string? _logName;
    private int _loadDepth;
    // @die, @pklite, @house abandon: the second asking within this long does it.
    private (string What, DateTime At)? _confirm;
    private static readonly TimeSpan ConfirmWindow = TimeSpan.FromSeconds(15);

    /// <summary>Call for every incoming line: remembers tell senders for "/r" (and callers for @mr / @pr), and logs.</summary>
    public void NoteIncoming(ChatLine line)
    {
        if (line.Sender != "" && (line.Channel == "Tell" || line.Type is ChatMessageType.Tell)) ReplyTarget = line.Sender;
        if (line.Sender != "" && line.Channel == "Monarch") _lastMonarchCaller = line.Sender;
        if (line.Sender != "" && line.Channel == "Patron") _lastPatronCaller = line.Sender;
    }

    /// <summary>Writes a shown line to the @log file, when one is open.</summary>
    public void Log(ChatLine line)
    {
        if (_log is null) return;
        try { _log.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] " + (line.Sender == "" ? line.Text : $"{line.Sender}: {line.Text}")); }
        catch (IOException) { CloseLog(); }
    }

    /// <summary>
    /// True for lines the player asked not to see: squelched senders, normal speech after
    /// "@chat off", tells after "@notell on", "@filter"ed types and channels they "@leave"d.
    /// </summary>
    public bool Hides(ChatLine line)
    {
        if (IsSquelched(line.Sender)) return true;
        if (_filtered.Contains(line.Type)) return true;
        if (_speechOff && line.Type == ChatMessageType.Speech && line.Channel == "") return true;
        if (_tellsOff && (line.Channel == "Tell" || line.Type == ChatMessageType.Tell)) return true;
        return line.Channel != "" && _left.Contains(line.Channel);
    }

    private bool HasLeft(string channel) => CharacterOptions.ListenOption(channel) is { } listen ? _client.Option(listen) == false : _left.Contains(channel);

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
                RetellTarget = c.Target;
                break;
            case ChatCommandKind.Reply:
                if (ReplyTarget is { } target) _client.Tell(target, c.Text);
                else Say("No one has sent you a tell to reply to.");
                break;

            case ChatCommandKind.Group when c.Channel == GroupChannel.Allegiance && HasLeft("Allegiance"):
                Say("You have left the allegiance channel: @allegiance chat on (or @join allegiance) to use it again.");
                break;
            case ChatCommandKind.Group when c.Channel == GroupChannel.Allegiance && social.Channels.Allegiance != 0:
                // With TurbineChat, allegiance chat is a room of its own.
                SendRoom(TurbineRoom.Allegiance, social.Channels.Allegiance, c.Text);
                break;
            case ChatCommandKind.Group:
                if (c.Channel == GroupChannel.Fellowship && social.Fellowship is null) { Say("You are not in a fellowship."); break; }
                _client.SendAction(s => ChatMessages.ChannelSend(s, c.Channel, c.Text));
                break;
            case ChatCommandKind.Room when HasLeft(RoomName(c.Room)):
                Say($"You have left the {RoomName(c.Room)} channel: @join {RoomName(c.Room).ToLowerInvariant()} to use it again.");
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

            case ChatCommandKind.FellowshipCreate: _client.SendAction(s => ChatMessages.FellowshipCreate(s, c.Target, _client.Option(CharacterOption.ShareFellowshipExperience) ?? true)); break;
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
            case ChatCommandKind.Server: _client.SendAction(c.Message!); break;
            case ChatCommandKind.Gesture:
                if (GestureRequested is null) Say("You can't do that here.");
                else GestureRequested(c.Motion);
                break;
            case ChatCommandKind.Local: RunLocal(c.Target, c.Text); break;
            default: Say(c.Text); break; // help, usage, unknown
        }
    }

    private static string RoomName(TurbineRoom room) => room switch
    {
        TurbineRoom.General => "General", TurbineRoom.Trade => "Trade", TurbineRoom.Lfg => "LFG",
        TurbineRoom.Roleplay => "Roleplay", TurbineRoom.Society => "Society", TurbineRoom.Olthoi => "Olthoi",
        _ => room.ToString(),
    };

    /// <summary>@join / @leave tags → the channel names chat lines carry.</summary>
    private static string? ChannelOf(string tag) => tag.Trim().TrimStart('@').ToLowerInvariant() switch
    {
        "general" or "gen" or "cg" => "General", "trade" or "ct" => "Trade", "lfg" or "clfg" => "LFG",
        "roleplay" or "crp" => "Roleplay", "society" or "soc" => "Society", "olthoi" or "o" => "Olthoi",
        "allegiance" or "a" or "guild" or "gu" => "Allegiance",
        _ => null,
    };

    private void RunLocal(string what, string rest)
    {
        var social = _client.Social;
        string word = rest.Split(' ', 2)[0].ToLowerInvariant();
        switch (what)
        {
            case "consent":
                if (_client.Option(CharacterOption.AcceptCorpseLooting) is null) { Say("You are not in the world."); break; }
                _client.SetOption(CharacterOption.AcceptCorpseLooting, word == "on");
                Say(word == "on" ? "You can now accept corpse looting permissions from other players."
                    : "You are no longer accepting corpse looting permissions from other players.");
                break;
            case "corpse":
                Say(_client.LastOutsideDeath is { } corpse
                    ? $"The last time you died outside, your corpse was located at ({AcClient.Core.World.Map.MapCoordinates.FromGlobal(corpse.Global)})."
                    : "We're sorry, but we have no record of your last outside corpse location.");
                break;
            case "retell":
                if (RetellTarget is { } again) _client.Tell(again, rest);
                else Say("You haven't sent anyone a tell yet.");
                break;
            case "mr":
                if (_lastMonarchCaller is { } m) _client.Tell(m, rest);
                else Say("No one has used @m to reach you.");
                break;
            case "pr":
                if (_lastPatronCaller is { } v) _client.Tell(v, rest);
                else Say("No vassal has used @p to reach you.");
                break;

            case "chat":
                if (word is "on" or "off") _speechOff = word == "off";
                else if (word == "") _speechOff = !_speechOff;
                else { Say("Usage: @chat on|off"); break; }
                Say(_speechOff ? "You no longer hear normal chat (tells still come through)." : "You hear normal chat again.");
                break;
            case "notell":
                if (word is "on" or "off") _tellsOff = word == "on";
                else if (word == "") _tellsOff = !_tellsOff;
                else { Say("Usage: @notell on|off"); break; }
                Say(_tellsOff ? "You no longer receive tells." : "You receive tells again.");
                break;
            case "filter" or "unfilter":
            {
                bool on = what == "filter";
                if (rest == "")
                {
                    Say(_filtered.Count == 0 ? "No message types are filtered." : "Filtered: " + string.Join(", ", _filtered.Select(t => "-" + t.ToString().ToLowerInvariant())));
                    break;
                }
                foreach (var arg in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (arg.Equals("-all", StringComparison.OrdinalIgnoreCase))
                    {
                        if (on) _filtered.UnionWith(Enum.GetValues<ChatMessageType>().Where(t => t is not (ChatMessageType.System or ChatMessageType.Help)));
                        else _filtered.Clear();
                    }
                    else if (MessageType(arg) is { } type) { if (on) _filtered.Add(type); else _filtered.Remove(type); }
                    else { Say($"\"{arg.TrimStart('-')}\" is not a message type. @messagetypes lists them."); return; }
                }
                Say(on ? "Filter set." : "Filter removed.");
                break;
            }
            case "messagetypes":
                Say("Message types: " + string.Join(", ", Enum.GetValues<ChatMessageType>().Select(t => "-" + t.ToString().ToLowerInvariant()).Distinct()));
                break;
            case "join" or "leave":
            {
                if (ChannelOf(rest) is not { } channel) { Say($"Usage: @{what} general|trade|lfg|roleplay|society|olthoi|allegiance"); break; }
                bool join = what == "join";
                if (CharacterOptions.ListenOption(channel) is { } listen)
                {
                    if (_client.Option(listen) is null) { Say("You are not in the world."); break; }
                    _client.SetOption(listen, join); // the server says "You have entered the ... channel."
                    if (channel == "Allegiance" ? !social.Allegiance.IsMember : channel == "Society" && social.Channels.Society == 0)
                        Say(join ? $"{channel} chat is on for when you join {(channel == "Society" ? "a society" : "an allegiance")}." : $"{channel} chat is off.");
                    break;
                }
                if (join) _left.Remove(channel); else _left.Add(channel);
                Say(what == "join" ? $"You can hear and speak on {channel} again." : $"You will no longer hear or speak on {channel}.");
                break;
            }
            case "allegchat": RunLocal(word == "on" ? "join" : "leave", "allegiance"); break;

            case "log":
                if (rest == "") { if (_log is null) Say("Usage: @log filename (and @log again to stop)."); else CloseLog(); break; }
                OpenLog(rest);
                break;
            case "loadfile": LoadFile(rest); break;
            case "objinfo": Say(ObjectInfoText?.Invoke() ?? "Select something first."); break;
            case "loc": Say(LocationText?.Invoke() is { } here ? "Your location is: " + here : "You are not in the world."); break;
            case "music": Say(Virindi.Audio.MusicPlayer.Instance?.Command(rest) ?? "The music player isn't running."); break;
            case "bug": Say(BugReport?.Invoke(rest.Trim()) ?? "You are not in the world."); break;
            case "fillcomps": Say(FillComponents?.Invoke() ?? "You are not in the world."); break;
            case "version":
                Say($"Virindi {ProjectSettings.GetSetting("application/config/version", "").AsString()} (Godot {Engine.GetVersionInfo()["string"]})".Replace("  ", " "));
                break;
            case "emotes": Say("Standard emotes, typed between asterisks (*wave*): " + GameCommands.GestureList); break;
            case "endurance":
                Say("Endurance: higher Endurance (with Strength) speeds health regeneration, lowers the stamina attacks cost and "
                    + "evading uses, and gives some natural resistance to drains, harms and the seven damage types. "
                    + "The character panel shows your levels.");
                break;
            // The original client's switches for these; Options has them too.
            case "lockui":
                GameSettings.Current.LockWindows = !GameSettings.Current.LockWindows;
                GameSettings.Current.Save();
                Say(GameSettings.Current.LockWindows ? "Windows are locked in place." : "Windows can be moved again.");
                break;
            case "day":
                GameSettings.Current.AlwaysDaylight = !GameSettings.Current.AlwaysDaylight;
                GameSettings.Current.Save();
                Say(GameSettings.Current.AlwaysDaylight ? "It is always daylight outdoors now." : "Day and night follow the server's clock again.");
                break;
            case "framerate":
                GameSettings.Current.ShowFps = !GameSettings.Current.ShowFps;
                GameSettings.Current.Save();
                Say(GameSettings.Current.ShowFps ? "The frame rate is shown." : "The frame rate is hidden.");
                break;
            case "saveui": Say(WindowPlaces.Save(rest)); break;
            case "loadui": Say(WindowPlaces.Load(rest)); break;
            case "saveautoui" or "loadautoui": Say("Each character's window places are remembered by themselves. @saveui name and @loadui name keep others."); break;
            case "title":
                if (rest == "") Say("Usage: @title name");
                else TitleRequested?.Invoke(rest);
                break;
            case "help": Say(Help(rest)); break;

            case "die": Confirm("die", "@die kills your character: you leave a corpse with some of your items and wake at your lifestone. Type @die again to do it.",
                () => _client.SendAction(GameCommands.Action(GameCommands.Suicide))); break;
            case "pklite": Confirm("pklite", "@pklite makes you a PK Lite: other PK Lites can attack you. Type @pklite again to do it.",
                () => _client.SendAction(GameCommands.Action(GameCommands.EnterPkLite))); break;
            case "abandon": Confirm("abandon", "@house abandon gives up your house for good. Type @house abandon again to do it.",
                () => _client.SendAction(GameCommands.Action(GameCommands.AbandonHouse))); break;

            case "squelch" or "unsquelch": Squelching(what == "squelch", rest); break;
            case "friends-online":
            {
                var online = social.Friends.Where(f => f.Online).Select(f => f.Name).ToList();
                Say(online.Count == 0 ? "None of your friends are online." : "Online: " + string.Join(", ", online));
                break;
            }
            case "friends-clear":
                foreach (var f in social.Friends.ToList()) _client.SendAction(s => ChatMessages.RemoveFriend(s, f.Guid));
                Say("Your friends list is cleared.");
                break;
            case "friends-old": Say("This server keeps no old-style friends list."); break;
            default: Say($"Unknown command @{what}."); break;
        }
    }

    private void Confirm(string what, string warning, Action doIt)
    {
        if (_confirm is { } c && c.What == what && DateTime.Now - c.At < ConfirmWindow)
        {
            _confirm = null;
            doIt();
            return;
        }
        _confirm = (what, DateTime.Now);
        Say(warning);
    }

    private static ChatMessageType? MessageType(string arg)
    {
        string name = arg.TrimStart('-');
        return Enum.TryParse<ChatMessageType>(name, ignoreCase: true, out var t) && !int.TryParse(name, out _) ? t : null;
    }

    /// <summary>@squelch / @unsquelch with no name (the list), or with -account, -message_type and -reply.</summary>
    private void Squelching(bool on, string rest)
    {
        var social = _client.Social;
        if (rest == "")
        {
            var all = _squelched.Concat(social.Squelched).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Say(all.Count == 0 ? "You have squelched no one." : "Squelched: " + string.Join(", ", all));
            return;
        }
        bool account = false;
        ChatMessageType type = ChatMessageType.AllChannels;
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        string? name = null;
        while (words.Count > 0 && words[0].StartsWith('-'))
        {
            string flag = words[0].ToLowerInvariant();
            words.RemoveAt(0);
            if (flag == "-account") account = true;
            else if (flag == "-reply") name = ReplyTarget ?? "";
            else if (MessageType(flag) is { } t) type = t;
            else { Say($"\"{flag.TrimStart('-')}\" is not a valid squelch category."); return; }
        }
        name ??= string.Join(' ', words);
        if (name == "") { Say(ReplyTarget is null && rest.Contains("-reply") ? "No one has sent you a tell." : $"Usage: @{(on ? "" : "un")}squelch [-account] [-message_type] name"); return; }
        if (account)
            _client.SendAction(s => ClientMessages.GameAction(s, (GameActionType)GameCommands.ModifyAccountSquelch, w => { w.Write(on ? 1u : 0u); w.WriteString16L(name); }));
        else
            _client.SendAction(s => ChatMessages.Squelch(s, on, 0, name, type));
        if (type == ChatMessageType.AllChannels) { if (on) _squelched.Add(name); else _squelched.Remove(name); }
        Say($"You {(on ? "squelch" : "unsquelch")} {name}{(account ? "'s account" : "")}{(type == ChatMessageType.AllChannels ? "" : $" ({type.ToString().ToLowerInvariant()})")}.");
    }

    /// <summary>A file name for @log / @loadfile: as given when absolute, else in Virindi's chat folder.</summary>
    private static string UserFile(string name) =>
        Path.IsPathRooted(name) ? name : Path.Combine(OS.GetUserDataDir(), "chat", name);

    private void OpenLog(string name)
    {
        CloseLog();
        try
        {
            string path = UserFile(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _log = new StreamWriter(path, append: true) { AutoFlush = true };
            _logName = path;
            Say($"Chat log {path} opened.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Say($"Can't open {name}: {e.Message}");
        }
    }

    private void CloseLog()
    {
        if (_log is null) return;
        try { _log.Dispose(); } catch (IOException) { }
        _log = null;
        Say($"Chat log {_logName} closed.");
    }

    private void LoadFile(string name)
    {
        if (name == "") { Say("Usage: @loadfile filename"); return; }
        if (_loadDepth >= 4) { Say("@loadfile files can't load each other that deeply."); return; }
        string path = UserFile(name);
        string[] lines;
        try { lines = File.ReadAllLines(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Say($"Can't read {path}: {e.Message}");
            return;
        }
        _loadDepth++;
        try { foreach (var line in lines) if (line.Trim() != "") TryHandle(line); }
        finally { _loadDepth--; }
    }

    private static string Help(string topic) => topic switch
    {
        "chatting" => "Chatting: @say (@s), @tell name, text (@t, @send, @whisper, @w), @reply (@r, @rp), @retell (@rt), @emote (@e, @em, ; or :), @afk on|off|msg text, @chat on|off, @notell on|off.",
        "channels" => "Channels: @f fellowship, @a allegiance (@guild, @gu), @p patron, @v vassals, @m monarch, @c co-vassals, @mr and @pr reply, "
            + "@general (@cg), @trade (@ct), @lfg (@clfg), @roleplay (@crp), @society (@soc), @olthoi (@o), @join and @leave tag.",
        "emote" or "emotes" => "Emotes: @emote text (@e, @em, ; text, : text) for text; *wave* and the other standard emotes (@emotes lists them) for actions.",
        "squelch" or "squelching" => "Squelch: @squelch [-account] [-message_type] name, @squelch -reply, @unsquelch the same, @squelch alone lists them, @messagetypes.",
        "text" => "Text: @clear, @title name, @filter -type|-all, @unfilter -type|-all, @log file, @loadfile file, @timestamps.",
        "status" => "Status: @age, @birth, @loc, @objinfo (the selected object), @version, @endurance.",
        "death" => "Death: @lifestone, @die, @corpse, @consent on|off|who|clear|remove name, @permit add|remove name.",
        "house" => "House: @house recall, mansion_recall, open, close, hooks on|off, boot name|-all, guest add|remove name, add_allegiance, "
            + "remove_allegiance, remove_all, list, storage add|remove name, add_allegiance, remove_allegiance, remove_all, abandon; @hslist type.",
        "allegiance" or "allegiances" or "motd" => "Allegiance: @allegiance boot [-account] name, ban add|remove name, ban list, info name, chat on|off|kick|gag|ungag name, "
            + "broadcast text (@ab), officer add level name|remove name|clear|list, title set level title|clear|list, name [set name|clear], "
            + "lock on|off|toggle|check|bypass [name|clear], hometown, motd [set text|clear].",
        "display" => "Display: @lockui locks the windows in place, @day keeps it daylight outdoors, @framerate shows the frame rate. Each again to undo; the Options window has them too. @saveui name keeps where your windows are, @loadui name puts them back.",
        "friends" => "Friends: @friends, @friends online, @friends add name, @friends remove name, @friends remove -all.",
        "travel" => "Travel: @lifestone, @marketplace, @house recall, @house mansion_recall, @allegiance hometown, @pkarena, @pklarena.",
        "commands" => "Commands: say s tell t send whisper w reply r rp retell rt emote e em emotes afk chat notell f a p v m c mr pr general trade lfg roleplay "
            + "society olthoi join leave friends squelch unsquelch messagetypes filter unfilter clear title log loadfile timestamps age birth loc "
            + "version endurance lifestone marketplace pkarena pklarena die corpse consent permit pklite house hslist allegiance ab fs lockui saveui loadui day framerate logout lt. "
            + "@help topic: chatting, channels, emote, squelch, text, status, death, display, house, allegiance, friends, travel.",
        _ => $"No help on \"{topic}\". Topics: chatting, channels, emote, squelch, text, status, death, display, house, allegiance, friends, travel, commands.",
    };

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
