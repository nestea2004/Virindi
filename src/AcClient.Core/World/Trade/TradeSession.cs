using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Messages;

namespace AcClient.Core.World.Trade;

/// <summary>
/// The secure trade window as the server describes it: who it is with, what each side has put
/// in, and who has accepted. Fed by <see cref="Apply"/> with the server's trade events; the
/// window and the inventory marks read it. Follows ACE's rules: adding an item clears both
/// acceptances, a reset empties both offers (and a finished trade resets), and the trade ends
/// when either side closes it.
/// </summary>
public sealed class TradeSession
{
    private readonly List<uint> _mine = new(), _theirs = new();

    /// <summary>The trade partner while a trade window is open; null otherwise.</summary>
    public uint? Partner { get; private set; }
    public bool IsOpen => Partner is not null;
    /// <summary>What this character has put in, in order.</summary>
    public IReadOnlyList<uint> Mine => _mine;
    /// <summary>What the partner has put in, in order.</summary>
    public IReadOnlyList<uint> Theirs => _theirs;
    public bool IAccepted { get; private set; }
    public bool TheyAccepted { get; private set; }
    /// <summary>The last item the server refused to add, and its error; null when none.</summary>
    public (uint Item, uint Reason)? LastFailure { get; private set; }

    /// <summary>Raised after any change.</summary>
    public event Action? Changed;
    /// <summary>Raised when a trade window opens (the partner's guid).</summary>
    public event Action<uint>? Opened;
    /// <summary>Raised when the trade window closes.</summary>
    public event Action? Closed;

    /// <summary>This character's item is in the trade.</summary>
    public bool IsOffered(uint item) => IsOpen && _mine.Contains(item);

    /// <summary>Applies one server event; <paramref name="me"/> is this character's guid.</summary>
    public void Apply(TradeEvent e, uint me)
    {
        switch (e.Kind)
        {
            case TradeEventKind.Registered:
                // initiator and partner: the other one is ours.
                uint partner = e.Who == me ? e.Item : e.Who;
                if (partner == 0 || partner == me) return;
                bool fresh = Partner != partner;
                Partner = partner;
                Clear();
                LastFailure = null;
                if (fresh) Opened?.Invoke(partner);
                break;
            case TradeEventKind.Opened:
                if (Partner is null && e.Who != 0 && e.Who != me) { Partner = e.Who; Clear(); Opened?.Invoke(e.Who); }
                break;
            case TradeEventKind.Closed:
                if (Partner is null) return;
                Partner = null;
                Clear();
                LastFailure = null;
                Closed?.Invoke();
                break;
            case TradeEventKind.ItemAdded:
                var to = e.Side == 2 ? _theirs : _mine;
                if (!to.Contains(e.Item)) to.Add(e.Item);
                IAccepted = TheyAccepted = false;
                break;
            case TradeEventKind.ItemRemoved:
                (e.Side == 2 ? _theirs : _mine).Remove(e.Item);
                IAccepted = TheyAccepted = false;
                break;
            case TradeEventKind.Accepted:
                if (e.Who == me) IAccepted = true; else TheyAccepted = true;
                break;
            case TradeEventKind.Declined:
                if (e.Who == me) IAccepted = false; else TheyAccepted = false;
                break;
            case TradeEventKind.Reset:
                Clear();
                break;
            case TradeEventKind.AcceptanceCleared:
                IAccepted = TheyAccepted = false;
                break;
            case TradeEventKind.Failed:
                LastFailure = (e.Item, e.Who);
                _mine.Remove(e.Item);
                break;
        }
        Changed?.Invoke();
    }

    private void Clear()
    {
        _mine.Clear();
        _theirs.Clear();
        IAccepted = TheyAccepted = false;
    }
}

/// <summary>The trade actions the client sends (ACE's GameActionType numbers and layouts).</summary>
public static class TradeMessages
{
    public const uint OpenAction = 0x01F6, CloseAction = 0x01F7, AddAction = 0x01F8, AcceptAction = 0x01FA, DeclineAction = 0x01FB, ResetAction = 0x0204;

    /// <summary>Asks <paramref name="partner"/> to trade (both must be out of combat mode; the server walks you over).</summary>
    public static GameMessage Open(uint sequence, uint partner) => Action(sequence, OpenAction, w => w.Write(partner));
    public static GameMessage Close(uint sequence) => Action(sequence, CloseAction);
    /// <summary>Puts an item in the trade (the slot is unused by the server).</summary>
    public static GameMessage Add(uint sequence, uint item) => Action(sequence, AddAction, w => w.Write(item).Write(0u));
    /// <summary>Accepts the offer. ACE reads the retail Trade structure and ignores it: partner, stamp, status, initiator, both accepts.</summary>
    public static GameMessage Accept(uint sequence, uint partner) =>
        Action(sequence, AcceptAction, w => w.Write(partner).Write(0.0).Write(0u).Write(0u).Write(0u).Write(0u));
    /// <summary>Takes back an acceptance.</summary>
    public static GameMessage Decline(uint sequence) => Action(sequence, DeclineAction);
    /// <summary>Empties both offers (the server tells the partner too).</summary>
    public static GameMessage Reset(uint sequence) => Action(sequence, ResetAction);

    private static GameMessage Action(uint sequence, uint type, Action<Net.PacketWriter>? body = null) =>
        ClientMessages.GameAction(sequence, (GameActionType)type, body);
}
