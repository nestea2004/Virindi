using AcClient.Core.Messages;
using System.Globalization;
using AcClient.Core.Automation.MagTools.Macros;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Automation.Options;
using AcClient.Core.Automation.VTank.Expressions;
using AcClient.Core.World;
using AcClient.Core.World.Quests;

namespace AcClient.Core.Automation.VTank.Meta;

public sealed partial class MetaModule
{
    private readonly Dictionary<uint, uint> _buy = new();
    private uint? _vendor;
    private DateTime _nextQuestRefresh;
    private bool _questsAsked;

    private void ResetUtilityCommands()
    {
        _questsAsked = false;
        CancelPreparedClick();
        ClearBuyList();
        _gifts.Clear();
        _giftTries = 0;
        _passedOn.Clear();
    }

    private void CancelPreparedClick()
    {
        if (_ctx?.TryModule<AutoConfirmModule>() is { } dialogs) dialogs.PreparedYesNo = null;
    }

    private void PrepareClick(BotContext ctx, string rest)
    {
        CancelPreparedClick();
        var (answer, time) = Split(rest);
        if (answer is "cancel" or "stop") return;
        if (ctx.TryModule<AutoConfirmModule>() is not { } dialogs || !Listening ||
            answer is not ("yes" or "no") ||
            !int.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ||
            seconds is < 1 or > 30 || ctx.Host.PlayerGuid is not { } me)
        {
            Note("Use /ub prepclick yes|no <1-30 seconds> in a running meta with AutoConfirm loaded.", BotLogLevel.Warning);
            return;
        }
        var until = ctx.Now.AddSeconds(seconds);
        dialogs.PreparedYesNo = () => Listening && ctx.Host.PlayerGuid == me && ctx.Now < until ? answer == "yes" : null;
        Note($"Next Yes/No prompt: {answer} within {seconds}s.", BotLogLevel.Action);
    }

    private void RefreshQuests(BotContext ctx)
    {
        if (ctx.Host.PlayerGuid is null) return;
        _questsAsked = true;
        if ( ctx.Host.ExprQuests?.Refreshing == true || ctx.Now < _nextQuestRefresh) return;
        _nextQuestRefresh = ctx.Now.AddSeconds(8); // Same minimum gap as the in-game journal.
        ctx.Host.ExprQuests?.BeginRefresh(DateTimeOffset.Now);
        ctx.Host.Say(QuestLog.RefreshCommand);
    }

    /// <summary>Says UtilityBelt's line once the quest list asked for is in: metas wait for it before they look at their quests.</summary>
    private void StepQuests(BotContext ctx)
    {
        if (!_questsAsked || ctx.Host.ExprQuests?.Refreshing == true) return;
        _questsAsked = false;
        if (ctx.Host.ExprQuests?.ServerDisabled == true)
        {
            Note("This server has /myquests turned off, so the meta can't see your quests.", BotLogLevel.Warning);
            return;
        }
        const string done = "[UB] Quest data updated";
        if (Listening) _chat.Add(new ChatLine(ChatMessageType.System, "", done));
        ctx.Host.Notify(done);
    }

    /// <summary>"/ub portal &lt;name&gt;"; with no name ("/ub closestportal"), the nearest portal of all.</summary>
    private void UsePortal(BotContext ctx, string? name)
    {
        if ((ctx.Host.NavPosition ?? ctx.Host.Player?.Position) is { } pos &&
            ctx.Host.Objects.Where(o => o.IsInWorld && o.Guid != ctx.Host.PlayerGuid &&
                (name is null ? MetaObjectClass.Of(o) == MetaObjectClass.Portal
                    : MetaObjectClass.Of(o) is MetaObjectClass.Portal or MetaObjectClass.Npc && o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(o => NavGeometry.Distance2D(pos, o.Position!.Value)).FirstOrDefault() is { } target &&
            NavGeometry.Distance2D(pos, target.Position!.Value) <= VTankChatCommands.UseRange)
            ctx.Host.Use(target.Guid);
        else Note(name is null ? "No portal nearby." : $"No nearby portal named \"{name}\".", BotLogLevel.Warning);
    }

    private sealed record Gift(uint Item, string Name, int Amount, uint To, string Order);

    private readonly Queue<Gift> _gifts = new();
    private int _giftTries, _giftStack;
    /// <summary>Asked for with the macro stopped: then they are all handed over without it. Stopping the macro still ends a meta's own.</summary>
    private bool _giftsWhileStopped;
    private DateTime _giftSent;
    private static readonly TimeSpan GiftWait = TimeSpan.FromSeconds(1.5);
    private const int GiftTries = 3;

    /// <summary>
    /// "/ub give[p] [count] item to someone", as UtilityBelt: every item of that name without a count, p matching
    /// part of the item's name and P part of the receiver's. A count is of single items, however they are
    /// stacked. Handed over one at a time (<see cref="StepGifts"/>), as the server is busy with each for a moment.
    /// </summary>
    private void Give(BotContext ctx, string rest, string flags)
    {
        if (rest.Trim().ToLowerInvariant() is "stop" or "cancel" or "quit" or "abort") { _gifts.Clear(); _giftTries = 0; return; }
        int separator = rest.LastIndexOf(" to ", StringComparison.OrdinalIgnoreCase);
        if (separator <= 0) { Note("Use /ub give [quantity] <item> to <NPC>.", BotLogLevel.Warning); return; }
        if (_gifts.Any(g => g.Order == rest)) return; // a rule that keeps firing: this one is still under way
        string name = rest[..separator].Trim(), npc = rest[(separator + 4)..].Trim();
        int left = int.MaxValue;
        var (first, tail) = Split(name);
        if (int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && tail.Trim().Length > 0)
        {
            name = tail.Trim();
            if (count < 0) { Note("Give skipped: invalid quantity.", BotLogLevel.Warning); return; }
            if (count > 0) left = count;
        }
        if (name.Length == 0 || npc.Length == 0 || (ctx.Host.NavPosition ?? ctx.Host.Player?.Position) is not { } pos)
        { Note("Give skipped: no name or position.", BotLogLevel.Warning); return; }

        bool Matches(string actual, string wanted, char part) => flags.Contains(part)
            ? actual.Contains(wanted, StringComparison.OrdinalIgnoreCase) : actual.Equals(wanted, StringComparison.OrdinalIgnoreCase);
        var receiver = ctx.Host.Objects.Where(o => o.Guid != ctx.Host.PlayerGuid && o.IsInWorld &&
                MetaObjectClass.Of(o) == MetaObjectClass.Npc && Matches(o.Name, npc, 'P') &&
                o.Position is { } p && NavGeometry.Distance2D(pos, p) <= 15)
            .MinBy(o => NavGeometry.Distance2D(pos, o.Position!.Value));
        if (receiver is null) { Note($"Give skipped: no NPC named {npc} within 15 m.", BotLogLevel.Warning); return; }

        // What is worn or wielded is never given away.
        bool idle = _gifts.Count == 0;
        if (idle) _giftsWhileStopped = !ctx.Engine.Running;
        int given = 0;
        foreach (var item in CarriedItems.All(ctx.Host).Where(o => o.WielderId == 0 && o.ContainerId != 0 && Matches(o.Name, name, 'p')).ToList())
        {
            if (left == 0) break;
            if (_gifts.Any(g => g.Item == item.Guid)) continue;
            int amount = Math.Min(left, Math.Max(1, item.Details.StackSize ?? 1));
            _gifts.Enqueue(new Gift(item.Guid, item.Name, amount, receiver.Guid, rest));
            left -= amount;
            given += amount;
        }
        if (given == 0) { Note($"Give skipped: no {name} to give.", BotLogLevel.Warning); return; }
        Note($"Giving {given} {name} to {receiver.Name}.", BotLogLevel.Action);
        if (idle) SendGift(ctx);
    }

    /// <summary>Hands over the next gift once the last has left the pack; one the receiver won't take is passed over after a few tries.</summary>
    private void StepGifts(BotContext ctx)
    {
        if (!_gifts.TryPeek(out var gift)) return;
        if (ctx.Host.NavTeleporting) { _gifts.Clear(); _giftTries = 0; return; }
        if (_giftTries > 0)
        {
            bool gone = Carried(ctx, gift.Item) is not { } item || Math.Max(1, item.Details.StackSize ?? 1) < _giftStack;
            if (!gone && ctx.Now - _giftSent < GiftWait) return;
            if (gone || _giftTries >= GiftTries)
            {
                if (!gone) Note($"Couldn't give {gift.Name}: passed over.", BotLogLevel.Warning);
                _gifts.Dequeue();
                _giftTries = 0;
                if (_gifts.Count == 0) return;
            }
        }
        SendGift(ctx);
    }

    private static WorldObject? Carried(BotContext ctx, uint item) =>
        CarriedItems.All(ctx.Host).FirstOrDefault(o => o.Guid == item && o.WielderId == 0);

    private void SendGift(BotContext ctx)
    {
        while (_gifts.TryPeek(out var gift))
        {
            if (Carried(ctx, gift.Item) is not { } item || ctx.Host.Find(gift.To) is null)
            {
                _gifts.Dequeue(); // it, or whoever it was for, is no longer there
                _giftTries = 0;
                continue;
            }
            _giftStack = Math.Max(1, item.Details.StackSize ?? 1);
            _giftTries++;
            _giftSent = ctx.Now;
            ctx.Host.Give(gift.To, gift.Item, Math.Min(gift.Amount, _giftStack));
            return;
        }
    }

    private bool _broadcasting;
    private readonly List<(DateTime At, string Command)> _passedOn = new();

    /// <summary>The player's other clients on this PC, when the game has linked them.</summary>
    public IClientLink? Link { get; set; }

    /// <summary>"/ub bc [delay ms] command": done here at once, then on each other client, each that much later than the one before.</summary>
    private void Broadcast(BotContext ctx, string rest)
    {
        string command = rest.Trim();
        var (first, tail) = Split(command);
        if (uint.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out uint delay)) command = tail;
        // A chat line without a slash would be said aloud. One broadcast can't start another.
        if (_broadcasting || !command.StartsWith('/') || Split(command) is ("/ub" or "/utilitybelt", var inner) && Split(inner).Verb == "bc")
        {
            Note("Use /ub bc [delay] /command, without another bc inside.", BotLogLevel.Warning);
            return;
        }
        int others = Link?.Send(command, TimeSpan.FromMilliseconds(delay)) ?? 0;
        if (others == 0) Warn("bc", "/ub bc: no other Virindi client is running on this PC.");
        else Note($"Passed on to {others} other client(s): {command}", BotLogLevel.Action);
        RunBroadcast(ctx, command);
    }

    private void RunBroadcast(BotContext ctx, string command)
    {
        _broadcasting = true;
        try { Command(ctx, command); }
        finally { _broadcasting = false; }
    }

    /// <summary>Does what other clients passed on, once its delay is over. Never passed on again: <see cref="_broadcasting"/> refuses a bc inside.</summary>
    private void StepBroadcasts(BotContext ctx)
    {
        if (Link is not { } link) return;
        if (link.TakeProblem() is { } problem) Note("/ub bc: " + problem, BotLogLevel.Warning);
        while (link.TryReceive(out string command, out var wait))
            if (Settings.TakeBroadcasts && ctx.Host.PlayerGuid is not null) _passedOn.Add((ctx.Now + wait, command));
        if (_passedOn.Count == 0) return;
        if (!Settings.TakeBroadcasts || ctx.Host.PlayerGuid is null) { _passedOn.Clear(); return; }
        foreach (var due in _passedOn.Where(p => p.At <= ctx.Now).ToList())
        {
            _passedOn.Remove(due);
            Note("From another client: " + due.Command, BotLogLevel.Action);
            RunBroadcast(ctx, due.Command);
        }
    }

    /// <summary>"/ub listpvars": the variables kept for this character, shown to the player only.</summary>
    private void ListKeptVariables(BotContext ctx)
    {
        if (Expressions is not MetaExpressionBridge bridge) { Note("No expression engine: no variables are kept.", BotLogLevel.Warning); return; }
        var kept = bridge.Engine.Variables.Persistent.Snapshot();
        Reply(ctx, kept.Count == 0 ? "No variables are kept for this character." : $"{kept.Count} kept variable(s):");
        foreach (var (name, value) in kept.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) Reply(ctx, $"{name} = {Text(value)}");
    }

    private void ClearBuyList()
    {
        _vendor = null;
        _buy.Clear();
    }

    private void Vendor(BotContext ctx, string rest)
    {
        var (verb, argument) = Split(rest);
        if (verb == "clearbuy") { ClearBuyList(); return; }
        if (ctx.Host.MagVendor is not { } shop) { ClearBuyList(); Note("No vendor open.", BotLogLevel.Warning); return; }
        if (_vendor != shop.Guid) ClearBuyList();
        if (verb is "buy" or "buyall" && argument.Length == 0)
        {
            if (_buy.Count > 0 && _buy.All(pair => shop.Items.Any(v => v.Item.Guid == pair.Key && (v.Stock < 0 || v.Stock >= pair.Value))))
                ctx.Host.MagVendorBuy(_buy.Select(pair => (pair.Value, pair.Key)).ToList());
            else Note("No valid queued purchases at this vendor.", BotLogLevel.Warning);
            ClearBuyList();
            return;
        }
        if (verb is "addbuy" or "addbuyp")
        {
            var (first, tail) = Split(argument);
            uint amount = 1;
            if (uint.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var count)) { argument = tail; amount = count; }
            var stock = shop.Items.Where(v => v.Item.Name.Equals(argument, StringComparison.OrdinalIgnoreCase)).ToList();
            if (verb == "addbuyp" && argument.Length > 0 && stock.Count == 0)
                stock = shop.Items.Where(v => v.Item.Name.Contains(argument, StringComparison.OrdinalIgnoreCase)).ToList();
            if (stock.Count == 1 && argument.Length > 0 && amount > 0)
            {
                uint id = stock[0].Item.Guid;
                long total = (long)_buy.GetValueOrDefault(id) + amount;
                if (total <= int.MaxValue && (stock[0].Stock < 0 || stock[0].Stock >= total))
                {
                    _vendor = shop.Guid;
                    _buy[id] = (uint)total;
                    Note($"Queued {amount} {stock[0].Item.Name}.", BotLogLevel.Action);
                    return;
                }
            }
        }
        ClearBuyList();
        Note($"Vendor request failed: {rest}. Cleared the meta buy list.", BotLogLevel.Warning);
    }
}
