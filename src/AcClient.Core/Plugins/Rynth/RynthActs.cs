using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Plugins.Rynth;

/// <summary>
/// What the calls that act in the game keep between frames: the action the server hasn't answered, the
/// movement being held, the trade, the last shop request, the answer ready for the server's next question.
/// The original client kept these itself. Game thread, but for <see cref="OnMessage"/> and the reads.
/// </summary>
internal sealed class RynthActs : IDisposable
{
    /// <summary>An answer that never comes is given up after this; the original client's hourglass could hang for good.</summary>
    private const long PatienceMs = 12_000, ShopPatienceMs = 10_000;
    private const uint WeenieError = 0x028A, WeenieErrorWithString = 0x028B, SaveFailed = 0x00A0, TradeComplete = 0x0529;

    private readonly RynthGame _game;
    private readonly ConcurrentQueue<GameMessage> _messages = new();
    private static long Now => Environment.TickCount64;

    public RynthActs(RynthGame game)
    {
        _game = game;
        var h = game.Host;
        h.UseDone += OnUseDone;
        h.PluginsMessage += OnMessage;
        h.ItemsTrade += OnTrade;
        h.ItemsConfirmation += OnQuestion;
        h.ItemsVendorOpened += OnShop;
        h.LootAppraised += OnAppraised;
        h.HealthUpdated += OnHealth;
    }

    public void Dispose()
    {
        var h = _game.Host;
        h.UseDone -= OnUseDone;
        h.PluginsMessage -= OnMessage;
        h.ItemsTrade -= OnTrade;
        h.ItemsConfirmation -= OnQuestion;
        h.ItemsVendorOpened -= OnShop;
        h.LootAppraised -= OnAppraised;
        h.HealthUpdated -= OnHealth;
        StopMoving();
    }

    // ---- waiting for the server

    private long _useSince, _castSince; // 0: nothing sent that isn't answered

    public void Sent(bool cast) { Volatile.Write(ref _useSince, Now); if (cast) Volatile.Write(ref _castSince, Now); }
    public void Forget() { Volatile.Write(ref _useSince, 0); Volatile.Write(ref _castSince, 0); }
    private static bool Waiting(ref long since) { long at = Volatile.Read(ref since); return at != 0 && Now - at < PatienceMs; }
    public bool Busy => Waiting(ref _useSince);
    public bool Casting => Waiting(ref _castSince);

    /// <summary>The server's answers so far, and the last one's error.</summary>
    public (int Count, uint Error) UseDone { get; private set; }
    public (int Count, uint Error, uint Event, uint Item) Refusal { get; private set; }

    private void OnUseDone(uint error) { Forget(); UseDone = (UseDone.Count + 1, error); }

    // ---- raw messages: the refusals, and what a plugin asked to see

    /// <summary>Whether any plugin asked for this message (opcode, and the event for a game event).</summary>
    public Func<uint, uint, bool>? Wanted { get; set; }
    public Action<uint, uint, byte[]>? Pass { get; set; }

    private static uint EventOf(GameMessage m) => m.Opcode == Opcode.GameEvent && m.Payload.Length >= 12 ? BitConverter.ToUInt32(m.Payload, 8) : 0;

    private void OnMessage(GameMessage m)
    {
        uint e = EventOf(m);
        if (e is WeenieError or WeenieErrorWithString or SaveFailed || Wanted?.Invoke((uint)m.Opcode, e) == true) _messages.Enqueue(m);
    }

    private void Read(GameMessage m)
    {
        uint e = EventOf(m);
        if (e is WeenieError or WeenieErrorWithString && m.Payload.Length >= 16)
        {
            uint error = BitConverter.ToUInt32(m.Payload, 12);
            Refusal = (Refusal.Count + 1, error, e, 0);
            if (error == TradeComplete) Trade = Trade with { Completed = Trade.Completed + 1, Sequence = Trade.Sequence + 1 };
        }
        else if (e == SaveFailed && m.Payload.Length >= 16)
            Refusal = (Refusal.Count + 1, m.Payload.Length >= 20 ? BitConverter.ToUInt32(m.Payload, 16) : 0, e, BitConverter.ToUInt32(m.Payload, 12));
        if (Wanted?.Invoke((uint)m.Opcode, e) == true) Pass?.Invoke((uint)m.Opcode, e, m.Payload);
    }

    // ---- when things were last heard of

    private readonly ConcurrentDictionary<uint, long> _appraisedAt = new();
    private readonly ConcurrentDictionary<uint, (float Ratio, long At)> _health = new();
    private void OnAppraised(ItemAppraisal a) => _appraisedAt[a.Guid] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private void OnHealth(uint id, float ratio) => _health[id] = (ratio, Now);
    public long AppraisedAt(uint id) => _appraisedAt.GetValueOrDefault(id);
    public (float Ratio, uint AgeMs)? Health(uint id) => _health.TryGetValue(id, out var h) ? (h.Ratio, (uint)(Now - h.At)) : null;

    // ---- selection: the calls post it, and an attack sent in the same breath means the new one

    private uint _selecting;
    public void Selecting(uint id) => _selecting = id;
    public uint Target => _selecting != 0 ? _selecting : _game.Host.MagSelected ?? 0;

    // ---- movement: what is held, turned into the client's own keys each frame

    private const uint TurnRight = 0x0D, TurnLeft = 0x0E, SideRight = 0x0F, SideLeft = 0x10, Forward = 0x05, Back = 0x06;
    private readonly HashSet<uint> _held = new();
    private bool _run, _moving, _steered;
    private float? _face;
    private long _jumpFrom, _jumpUntil;

    public bool AutoRun { set { _run = value; if (value) _face ??= _game.Host.NavPosition?.Heading; } }

    /// <summary>A motion key (0x6500000D turn right, 0x6500000F step right, 0x45000005 forward, ...); false: not one this client has.</summary>
    public bool Motion(uint motion, bool on)
    {
        uint key = motion & 0xFF;
        if ((motion & 0xFFFF00) != 0 || key is < Forward or > SideLeft or (> Back and < TurnRight)) return false;
        if (on) _held.Add(key); else _held.Remove(key);
        if (on && key is TurnRight or TurnLeft) _face = null;
        return true;
    }

    public void Face(float degrees) => _face = ((degrees % 360f) + 360f) % 360f * MathF.PI / 180f;

    public void StopMoving()
    {
        _held.Clear();
        _run = false;
        _face = null;
        _jumpUntil = 0;
        if (_moving) Release();
    }

    private void Release()
    {
        _moving = false;
        _game.Host.NavHold(0, 0);
        _game.Host.NavStrafe(0);
        Unsteer();
    }

    // Only when it was us steering: stopping also drops a jump just asked for.
    private void Unsteer() { if (_steered) _game.Host.Steering.Stop(); _steered = false; }

    public void JumpBegin() => _jumpFrom = Now;
    /// <summary>Lets go of a jump begun with <see cref="JumpBegin"/>: a second's hold is a full jump.</summary>
    public void JumpEnd()
    {
        _game.Host.NavJump(_jumpFrom == 0 ? 0.1f : Math.Clamp((Now - _jumpFrom) / 1000f, 0.05f, 1f));
        _jumpFrom = 0;
    }

    /// <summary>The same with these directions held as it leaves the ground.</summary>
    public void JumpEnd(bool forward, bool back, bool left, bool right)
    {
        _held.Clear();
        if (forward) _held.Add(Forward);
        if (back) _held.Add(Back);
        if (left) _held.Add(SideLeft);
        if (right) _held.Add(SideRight);
        Move();
        JumpEnd();
        _jumpUntil = Now + 150;
    }

    private int Axis(uint plus, uint minus) => (_held.Contains(plus) ? 1 : 0) - (_held.Contains(minus) ? 1 : 0);

    private void Move()
    {
        var h = _game.Host;
        int forward = _run ? 1 : Axis(Forward, Back), turn = Axis(TurnRight, TurnLeft), strafe = Axis(SideRight, SideLeft);
        if (_face is { } face && !_run && forward == 0 && h.NavPosition is { } at
            && MathF.Abs(MathF.IEEERemainder(face - at.Heading, 2 * MathF.PI)) < 0.06f) _face = null; // there
        if (forward == 0 && turn == 0 && strafe == 0 && _face is null) { if (_moving) Release(); return; }
        _moving = true;
        if (turn == 0 && _face is { } to) { h.Steering.Steer(to, forward > 0); _steered = true; h.NavHold(Math.Min(forward, 0), 0); }
        else { Unsteer(); h.NavHold(forward, turn); }
        h.NavStrafe(strafe);
    }

    // ---- the server's yes/no questions (craft chances and the like)

    private (uint Type, int Least, long Until)? _answer;
    public (int Count, uint Type, uint Context, int Percent, int Outcome, long At) Question { get; private set; }

    public int Arm(uint type, int least, int timeoutMs)
    {
        if (timeoutMs <= 0) { _answer = null; return 1; }
        if (type == 0 || least is < 0 or > 100 || timeoutMs > 120_000) return -3;
        _answer = (type, least, Now + timeoutMs);
        return 1;
    }

    private void OnQuestion(ConfirmationRequest q)
    {
        var said = Regex.Match(q.Text, @"(\d+) percent");
        int percent = said.Success ? Math.Min(100, int.Parse(said.Groups[1].Value)) : -1, outcome = 1; // shown to the player
        if (_answer is { } a && a.Type == q.Type && Now <= a.Until)
        {
            _answer = null;
            bool yes = a.Least == 0 || percent >= a.Least;
            _game.Host.ItemsConfirm(q, yes);
            outcome = yes ? 2 : 3;
        }
        Question = (Question.Count + 1, q.Type, q.Context, percent, outcome, Now);
    }

    // ---- trade

    public record struct TradeState(uint Partner, uint Initiator, bool Open, bool IAccept, bool TheyAccept, uint Generation, uint Sequence,
        uint LastEvent, uint Failures, uint FailedItem, uint FailedWhy, uint AcceptedBy, uint DeclinedBy, uint ResetBy, uint Completed, uint TheirAccepts);
    public TradeState Trade { get; private set; }
    private volatile uint[] _mine = [], _theirs = [];
    public uint[] Mine => _mine;
    public uint[] Theirs => _theirs;

    private void OnTrade(TradeEvent e)
    {
        var t = Trade;
        uint me = _game.Host.PlayerGuid ?? 0;
        t.Sequence++;
        switch (e.Kind)
        {
            case TradeEventKind.Registered:
                t = t with { Open = true, Initiator = e.Who, Partner = e.Who == me ? e.Item : e.Who, IAccept = false, TheyAccept = false, Generation = t.Generation + 1, LastEvent = ItemToolsMessages.RegisterTrade };
                _mine = _theirs = [];
                break;
            case TradeEventKind.Opened: t.LastEvent = ItemToolsMessages.OpenTrade; break;
            case TradeEventKind.Closed:
                t = t with { Open = false, Partner = 0, IAccept = false, TheyAccept = false, LastEvent = ItemToolsMessages.CloseTrade };
                _mine = _theirs = [];
                break;
            case TradeEventKind.ItemAdded:
                if (e.Side == 1) _mine = [.. _mine, e.Item]; else _theirs = [.. _theirs, e.Item];
                t = t with { IAccept = false, TheyAccept = false, LastEvent = ItemToolsMessages.AddToTrade };
                break;
            case TradeEventKind.ItemRemoved:
                _mine = _mine.Where(i => i != e.Item).ToArray();
                _theirs = _theirs.Where(i => i != e.Item).ToArray();
                t.LastEvent = ItemToolsMessages.RemoveFromTrade;
                break;
            case TradeEventKind.Accepted:
                if (e.Who == me) t.IAccept = true; else { t.TheyAccept = true; t.TheirAccepts++; }
                t = t with { AcceptedBy = e.Who, LastEvent = ItemToolsMessages.AcceptTrade };
                break;
            case TradeEventKind.Declined:
                if (e.Who == me) t.IAccept = false; else t.TheyAccept = false;
                t = t with { DeclinedBy = e.Who, LastEvent = ItemToolsMessages.DeclineTrade };
                break;
            case TradeEventKind.Reset:
                t = t with { ResetBy = e.Who, IAccept = false, TheyAccept = false, LastEvent = ItemToolsMessages.ResetTrade };
                _mine = _theirs = [];
                break;
            case TradeEventKind.Failed:
                t = t with { Failures = t.Failures + 1, FailedItem = e.Item, FailedWhy = e.Who, LastEvent = ItemToolsMessages.TradeFailure };
                break;
            case TradeEventKind.AcceptanceCleared: t = t with { IAccept = false, TheyAccept = false, LastEvent = ItemToolsMessages.ClearTradeAcceptance }; break;
        }
        Trade = t;
    }

    // ---- shops

    /// <summary>State: 2 sent, 3 done, 4 refused here. Result, once done: 1 the shop listed itself again, 3 no answer.</summary>
    public record struct ShopRequest(uint Id, int State, int Result, bool Buy, uint Vendor, int Count, int Estimate, string Message);
    public ShopRequest Shop { get; private set; }
    public uint ShopLists { get; private set; }
    private long _shopSince;

    public uint Order(bool buy, uint vendor, List<(uint Amount, uint Item)> items)
    {
        var shop = _game.Host.ItemsVendor;
        string? no = shop is null || (vendor != 0 && vendor != shop.Guid) ? "that shop isn't open"
            : items.Count == 0 ? "nothing to trade"
            : Shop.State == 2 ? "still waiting for the last one" : null;
        long price = 0;
        if (no is null)
            foreach (var (amount, id) in items)
            {
                var listed = shop!.Items.FirstOrDefault(i => i.Item.Guid == id);
                if (buy && listed is null) { no = $"0x{id:X8} isn't for sale here"; break; }
                if (!buy && !_game.Host.LootIsCarried(id)) { no = $"0x{id:X8} isn't carried"; break; }
                price += buy ? shop.BuyCost(listed!.Item, (int)amount) : (long)((_game.Host.Find(id)?.Details.Value ?? 0) * shop.BuyRate);
            }
        uint request = Shop.Id + 1;
        Shop = new ShopRequest(request, no is null ? 2 : 4, 0, buy, shop?.Guid ?? vendor, items.Count, (int)Math.Min(int.MaxValue, price), no ?? "sent");
        if (no is not null) return 0;
        _shopSince = Now;
        _game.Post(() => { if (buy) _game.Host.ItemsVendorBuy(shop!.Guid, items); else _game.Host.ItemsVendorSell(shop!.Guid, items); });
        return request;
    }

    private void OnShop(VendorInfo v)
    {
        ShopLists++;
        if (Shop.State == 2 && v.Guid == Shop.Vendor) Shop = Shop with { State = 3, Result = 1, Message = "done" };
    }

    // ---- the panel that salvages, for plugins that fill it a piece at a time

    public uint SalvageTool { get; set; }
    public List<uint> SalvageItems { get; } = new();

    /// <summary>Once a frame, before the plugins get their turn.</summary>
    public void Tick()
    {
        while (_messages.TryDequeue(out var m)) Read(m);
        if (_selecting != 0 && _game.Host.MagSelected == _selecting) _selecting = 0;
        if (Shop.State == 2 && Now - _shopSince > ShopPatienceMs) Shop = Shop with { State = 3, Result = 3, Message = "no answer" };
        if (_jumpUntil != 0 && Now > _jumpUntil) { _jumpUntil = 0; _held.Clear(); }
        if (_game.Held) { StopMoving(); return; } // LifeTank's turn: let go of the keys once, and leave its own alone
        Move();
    }
}
