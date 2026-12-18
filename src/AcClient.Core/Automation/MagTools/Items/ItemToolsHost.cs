using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.MagTools.Items
{

/// <summary>What happened in a trade window, as the server tells it.</summary>
public enum TradeEventKind { Registered, Opened, Closed, ItemAdded, ItemRemoved, Accepted, Declined, Reset, Failed, AcceptanceCleared }

/// <summary>
/// One trade event. <see cref="Who"/> is the character it is about (the partner for Registered,
/// whoever accepted for Accepted, the error for Failed); <see cref="Item"/> the item added, removed or refused, with
/// <see cref="Side"/> 1 for one's own side and 2 for the partner's.
/// </summary>
public readonly record struct TradeEvent(TradeEventKind Kind, uint Who = 0, uint Item = 0, uint Side = 0);

/// <summary>A yes/no question from the server (ACE's ConfirmationRequest): its type, context and text.</summary>
public readonly record struct ConfirmationRequest(uint Type, uint Context, string Text)
{
    /// <summary>The tinkering question ("You determine that you have a 33 percent chance to succeed.").</summary>
    public const uint Craft = 5;
}

/// <summary>Trade and confirmation messages: the game events and actions Mag-Tools' item tools need.</summary>
public static class ItemToolsMessages
{
    // Game events (server to client).
    public const uint RegisterTrade = 0x01FD, OpenTrade = 0x01FE, CloseTrade = 0x01FF, AddToTrade = 0x0200, RemoveFromTrade = 0x0201,
        AcceptTrade = 0x0202, DeclineTrade = 0x0203, ResetTrade = 0x0205, TradeFailure = 0x0207, ClearTradeAcceptance = 0x0208,
        ConfirmationRequestEvent = 0x0274;

    // Game actions (client to server).
    public const uint AddToTradeAction = 0x01F8, AcceptTradeAction = 0x01FA, ConfirmationResponseAction = 0x0275;

    /// <summary>Reads a trade event from a game event's payload (after the header); null for any other event.</summary>
    public static TradeEvent? ReadTrade(uint type, ref PacketReader r)
    {
        if (type is not (RegisterTrade or OpenTrade or CloseTrade or AddToTrade or RemoveFromTrade or AcceptTrade or DeclineTrade
            or ResetTrade or TradeFailure or ClearTradeAcceptance)) return null;
        // Up to two numbers follow: guids (and a side or a reason); missing ones read as 0.
        uint a = r.Remaining >= 4 ? r.ReadUInt32() : 0;
        uint b = r.Remaining >= 4 ? r.ReadUInt32() : 0;
        return type switch
        {
            // initiator, partner (then a timestamp): the partner of interest is whichever isn't us, sorted out by the caller.
            RegisterTrade => new TradeEvent(TradeEventKind.Registered, a, b),
            OpenTrade => new TradeEvent(TradeEventKind.Opened, a),
            CloseTrade => new TradeEvent(TradeEventKind.Closed),
            AddToTrade => new TradeEvent(TradeEventKind.ItemAdded, 0, a, b),
            RemoveFromTrade => new TradeEvent(TradeEventKind.ItemRemoved, 0, a, b),
            AcceptTrade => new TradeEvent(TradeEventKind.Accepted, a),
            DeclineTrade => new TradeEvent(TradeEventKind.Declined, a),
            ResetTrade => new TradeEvent(TradeEventKind.Reset, a),
            TradeFailure => new TradeEvent(TradeEventKind.Failed, b, a), // the item, and the error in Who
            _ => new TradeEvent(TradeEventKind.AcceptanceCleared),
        };
    }

    public static ConfirmationRequest ReadConfirmation(ref PacketReader r)
    {
        uint type = r.ReadUInt32(), context = r.ReadUInt32();
        return new ConfirmationRequest(type, context, r.Remaining >= 2 ? r.ReadString16L() : "");
    }
}

public static class ItemToolsHostInfo
{
    /// <summary>The main pack first, then each side pack in its slot order (Mag-Tools' pack numbers 0, 1, 2...).</summary>
    public static IReadOnlyList<uint> Packs(IBotHost host) =>
        host.PlayerGuid is { } me ? new[] { me }.Concat(host.ItemsSidePacks.Select(p => p.Guid)).ToList() : Array.Empty<uint>();
}
}

namespace AcClient.Core.Automation
{
using AcClient.Core.Automation.MagTools.Items;

/// <summary>The game as Mag-Tools' item tools (recharging, vendors, trades, packing, looting, tinkering) need it.</summary>
public partial interface IBotHost
{
    /// <summary>Trade window events (opened, an item added, the partner accepted, closed...).</summary>
    event Action<TradeEvent>? ItemsTrade;
    /// <summary>A yes/no question from the server (the tinkering chance among them).</summary>
    event Action<ConfirmationRequest>? ItemsConfirmation;
    /// <summary>A vendor's shop opened (ApproachVendor).</summary>
    event Action<VendorInfo>? ItemsVendorOpened;
    /// <summary>The open vendor's shop, or null.</summary>
    VendorInfo? ItemsVendor { get; }
    void ItemsVendorBuy(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items);
    void ItemsVendorSell(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items);
    void ItemsTradeAdd(uint item);
    void ItemsTradeAccept(uint partner);
    void ItemsConfirm(ConfirmationRequest request, bool yes);
    /// <summary>Moves <paramref name="amount"/> of one stack onto another of the same kind.</summary>
    void ItemsMerge(uint from, uint to, int amount);
    /// <summary>The side packs in the main pack, in slot order.</summary>
    IReadOnlyList<WorldObject> ItemsSidePacks { get; }
    /// <summary>Empty item slots in one pack (the player's guid: the main pack).</summary>
    int ItemsFreeSlots(uint container);
    /// <summary>Ground containers (corpses, chests) whose contents the server listed: the ones open.</summary>
    IReadOnlyList<WorldObject> ItemsOpenGroundContainers { get; }
}


public sealed partial class GameClientBotHost
{
    private Action<TradeEvent>? _itemsTrade;
    private Action<ConfirmationRequest>? _itemsConfirmation;
    private Action<VendorInfo>? _itemsVendorOpened;
    private bool _itemsHooked;

    private void HookItemTools()
    {
        if (_itemsHooked) return;
        _itemsHooked = true;
        Client.UnhandledMessage += m =>
        {
            if (m.Opcode != Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                var header = GameEventHeader.Read(ref r);
                uint type = (uint)header.Type;
                if (type == ItemToolsMessages.ConfirmationRequestEvent)
                {
                    var c = ItemToolsMessages.ReadConfirmation(ref r);
                    Post(() => _itemsConfirmation?.Invoke(c));
                }
                else if (ItemToolsMessages.ReadTrade(type, ref r) is { } t) Post(() => _itemsTrade?.Invoke(t));
            }
            catch (EndOfStreamException) { }
        };
        Client.VendorOpened += v => Post(() => _itemsVendorOpened?.Invoke(v));
    }

    public event Action<TradeEvent>? ItemsTrade { add { HookItemTools(); _itemsTrade += value; } remove => _itemsTrade -= value; }
    public event Action<ConfirmationRequest>? ItemsConfirmation { add { HookItemTools(); _itemsConfirmation += value; } remove => _itemsConfirmation -= value; }
    public event Action<VendorInfo>? ItemsVendorOpened { add { HookItemTools(); _itemsVendorOpened += value; } remove => _itemsVendorOpened -= value; }

    public VendorInfo? ItemsVendor => Client.Vendor;
    public void ItemsVendorBuy(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items) => Client.VendorBuy(vendor, items);
    public void ItemsVendorSell(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items) => Client.VendorSell(vendor, items);

    public void ItemsTradeAdd(uint item) =>
        Client.SendAction(seq => ClientMessages.GameAction(seq, (GameActionType)ItemToolsMessages.AddToTradeAction, w => w.Write(item).Write(0u)));

    /// <summary>Accepts the trade. ACE reads nothing after the action; the retail Trade structure is sent anyway (partner, sequence, status, flags).</summary>
    public void ItemsTradeAccept(uint partner) =>
        Client.SendAction(seq => ClientMessages.GameAction(seq, (GameActionType)ItemToolsMessages.AcceptTradeAction,
            w => w.Write(partner).Write(0u).Write(0u).Write(0u).Write(0u).Write(0u).Write(0u)));

    public void ItemsConfirm(ConfirmationRequest request, bool yes) =>
        Client.SendAction(seq => ClientMessages.GameAction(seq, (GameActionType)ItemToolsMessages.ConfirmationResponseAction,
            w => w.Write(request.Type).Write(request.Context).Write(yes ? 1u : 0u)));

    public void ItemsMerge(uint from, uint to, int amount) => Client.MergeStacks(from, to, amount);
    public IReadOnlyList<WorldObject> ItemsSidePacks => Client.Inventory.SidePacks;
    public int ItemsFreeSlots(uint container) => Client.Inventory.FreeSlots(container);
    public IReadOnlyList<WorldObject> ItemsOpenGroundContainers => Client.Inventory.OpenContainers;
}
}
