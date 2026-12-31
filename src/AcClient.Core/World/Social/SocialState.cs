using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Social;

/// <summary>
/// The player's social state: fellowship, friends, squelches, TurbineChat rooms and who last sent a
/// tell. <see cref="TryHandle"/> is fed the messages the rest of the client does not handle and
/// turns the social ones into state and chat lines. Network thread; the events carry immutable
/// snapshots so a UI can keep them.
/// </summary>
public sealed class SocialState
{
    private readonly Dictionary<uint, Friend> _friends = new();
    private readonly object _lock = new();
    private uint _turbineContext;
    private readonly Dictionary<uint, long> _wholeXp = new(); // network thread only

    public Fellowship? Fellowship { get; private set; }

    /// <summary>The player's allegiance (<see cref="Allegiance.None"/> until the server says).</summary>
    public Allegiance Allegiance { get; private set; } = Allegiance.None;

    /// <summary>Collected titles and the one shown.</summary>
    public TitleList Titles { get; private set; } = TitleList.None;

    public event Action<Allegiance>? AllegianceChanged;
    public event Action<TitleList>? TitlesChanged;
    public TurbineChannels Channels { get; private set; } = TurbineChannels.Default;

    /// <summary>The player's guid, so leaving or being dismissed can clear the fellowship.</summary>
    public uint PlayerGuid { get; set; }

    public IReadOnlyList<Friend> Friends
    {
        get { lock (_lock) return _friends.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList(); }
    }

    public IReadOnlyList<string> Squelched { get; private set; } = Array.Empty<string>();

    /// <summary>The fellowship changed; null when the player has none.</summary>
    public event Action<Fellowship?>? FellowshipChanged;
    public event Action<IReadOnlyList<Friend>>? FriendsChanged;
    public event Action<IReadOnlyList<string>>? SquelchesChanged;

    /// <summary>A context id for the next TurbineChat request (the server echoes it in its ack).</summary>
    public uint NextTurbineContext() => Interlocked.Increment(ref _turbineContext);

    /// <summary>
    /// Handles <paramref name="m"/> if it is a social message. <paramref name="line"/> is a chat
    /// line to show, if the message carries one. Returns false for anything else.
    /// </summary>
    public bool TryHandle(GameMessage m, out ChatLine? line)
    {
        line = null;
        try
        {
            switch ((uint)m.Opcode)
            {
                case ChatMessages.EmoteTextOpcode:
                case ChatMessages.SoulEmoteOpcode:
                    line = ChatMessages.ReadEmote(m);
                    return true;
                case (uint)Opcode.PlayerKilled:
                {
                    var r = m.Reader();
                    string text = r.ReadString16L();
                    uint victim = r.ReadUInt32(), killer = r.ReadUInt32();
                    // The player's own death and kills come as notices of their own.
                    if (text != "" && victim != PlayerGuid && killer != PlayerGuid) line = new ChatLine(ChatMessageType.Combat, "", text);
                    return true;
                }
                case (uint)Opcode.TurbineChat:
                    if (ChatMessages.ReadTurbineChat(m) is { } heard)
                    {
                        var room = heard.Type is TurbineRoom.None ? Channels.RoomOf(heard.Room) : heard.Type;
                        line = new ChatLine(ChatMessageType.Channel, heard.Sender, heard.Text, TurbineChannels.NameOf(room));
                    }
                    return true;
                case (uint)Opcode.PublicUpdatePropertyInt64:
                {
                    // A vassal's whole count, sent just before an AllegianceUpdate to a client that asked ("XP64").
                    var r = m.Reader();
                    r.ReadByte(); // sequence
                    uint guid = r.ReadUInt32();
                    if (r.ReadUInt32() != Character.CharacterStats.PropPassedUpXp) return false;
                    _wholeXp[guid] = (long)r.ReadUInt64();
                    return true;
                }
                case (uint)Opcode.GameEvent:
                    return TryHandleEvent(m, ref line);
                default:
                    return false;
            }
        }
        catch (EndOfStreamException)
        {
            return true; // ours, but cut short: drop it rather than show it as unhandled
        }
    }

    private bool TryHandleEvent(GameMessage m, ref ChatLine? line)
    {
        var r = m.Reader();
        var header = GameEventHeader.Read(ref r);
        switch ((uint)header.Type)
        {
            case ChatMessages.SetTurbineChatChannelsEvent:
                Channels = ChatMessages.ReadTurbineChannels(ref r);
                return true;

            case Allegiance.UpdateEvent:
                Allegiance = Allegiance.Read(ref r, PlayerGuid).WithWholeXp(_wholeXp);
                AllegianceChanged?.Invoke(Allegiance);
                return true;

            case Allegiance.LoginNotificationEvent:
            {
                uint guid = r.ReadUInt32();
                bool online = r.ReadUInt32() != 0;
                var who = Allegiance.Find(guid);
                Allegiance = Allegiance.WithOnline(guid, online);
                AllegianceChanged?.Invoke(Allegiance);
                // ACE sends no text with it: say who it was, as the retail client did.
                if (who is { Role: not "self" } w && w.Member.Name != "")
                    line = new ChatLine(ChatMessageType.Allegiance, "",
                        $"Your {w.Role} {w.Member.Name} has logged {(online ? "on" : "off")}.");
                return true;
            }

            case Allegiance.InfoResponseEvent:
                line = new ChatLine(ChatMessageType.Allegiance, "", Allegiance.ReadInfo(ref r).Describe());
                return true;

            case GameCommands.QueryAgeResponseEvent:
            {
                string who = r.ReadString16L(), age = r.ReadString16L(); // no name: the player's own
                line = new ChatLine(ChatMessageType.System, "", $"{(who == "" ? "You have" : who + " has")} played for {(age == "" ? "less than a second" : age)}.");
                return true;
            }

            case TitleList.ListEvent:
                Titles = TitleList.Read(ref r);
                TitlesChanged?.Invoke(Titles);
                return true;

            case TitleList.UpdateEvent:
                Titles = Titles.With(ref r);
                TitlesChanged?.Invoke(Titles);
                return true;

            case ChatMessages.FellowshipFullUpdateEvent:
                SetFellowship(ChatMessages.ReadFellowship(ref r));
                return true;

            case ChatMessages.FellowshipUpdateFellowEvent:
            {
                var (fellow, _) = ChatMessages.ReadUpdateFellow(ref r);
                if (Fellowship is { } current) SetFellowship(current.With(fellow));
                return true;
            }
            case ChatMessages.FellowshipDisbandEvent:
                SetFellowship(null);
                return true;

            case ChatMessages.FellowshipQuitEvent:
            case ChatMessages.FellowshipDismissEvent:
            {
                uint guid = r.ReadUInt32();
                if (Fellowship is not { } current) return true;
                if (guid == PlayerGuid) SetFellowship(null);
                else
                {
                    string who = current.Find(guid)?.Name ?? "Someone";
                    SetFellowship(current.Without(guid));
                    line = new ChatLine(ChatMessageType.Fellowship, "",
                        (uint)header.Type == ChatMessages.FellowshipQuitEvent ? $"{who} has left the fellowship." : $"{who} was dismissed from the fellowship.");
                }
                return true;
            }
            case ChatMessages.FriendsListUpdateEvent:
            {
                var (friends, update) = ChatMessages.ReadFriends(ref r);
                ApplyFriends(friends, update);
                return true;
            }
            case ChatMessages.SetSquelchDbEvent:
                Squelched = ChatMessages.ReadSquelchedNames(ref r);
                SquelchesChanged?.Invoke(Squelched);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Applies a friends update; also used by tests.</summary>
    public void ApplyFriends(IReadOnlyList<Friend> friends, FriendsUpdate update)
    {
        lock (_lock)
        {
            if (update == FriendsUpdate.FullList) _friends.Clear();
            foreach (var f in friends)
            {
                if (update == FriendsUpdate.Removed) _friends.Remove(f.Guid);
                else if (update == FriendsUpdate.StatusChanged && _friends.TryGetValue(f.Guid, out var known))
                    _friends[f.Guid] = known with { Online = f.Online, Name = f.Name == "" ? known.Name : f.Name };
                else _friends[f.Guid] = f;
            }
        }
        FriendsChanged?.Invoke(Friends);
    }

    public Friend? FindFriend(string name)
    {
        lock (_lock)
            return _friends.Values.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void SetFellowship(Fellowship? fellowship)
    {
        Fellowship = fellowship;
        FellowshipChanged?.Invoke(fellowship);
    }
}
