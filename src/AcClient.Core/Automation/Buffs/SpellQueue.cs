using System.Runtime.CompilerServices;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Buffs;

/// <summary>One spell to cast: what, on whom, and for which module.</summary>
public sealed record SpellRequest(SpellInfo Spell, uint? Target, string Source, string? TargetName = null)
{
    /// <summary>The caller's own marker (the buff it stands for), handed back when the cast ends.</summary>
    public object? Tag { get; init; }

    public string Describe() => TargetName is { Length: > 0 } t ? $"{Spell.Name} on {t}" : Spell.Name;
}

/// <summary>How a cast or a use ended.</summary>
public sealed record ActionResult(bool Success, CastFailure Failure, string Text);

/// <summary>
/// The casting and item-using half of the macro that the healing and buffing modules share
/// (LifeTank's clsSpells with its c_SpellQueue / c_PrioritySpellQueue, and clsService's item
/// uses): one action at a time, held under the engine's action lock until the server answers.
/// <para>
/// Buffing modules queue requests (<see cref="Enqueue"/>) and cast them in order with
/// <see cref="CastNext"/>; healing casts at once with <see cref="TryCast"/>. A cast first puts
/// the character in magic stance. The answer is the server's UseDone (0 = done) and the notices
/// before it ("You cast ...", "Your spell fizzled."); with no answer the action times out.
/// </para>
/// One per engine: <see cref="For"/>.
/// </summary>
public sealed class SpellQueue
{
    private static readonly ConditionalWeakTable<BotEngine, SpellQueue> All = new();

    /// <summary>Longest wait for a stance change before trying again.</summary>
    public static readonly TimeSpan StanceWait = TimeSpan.FromSeconds(1.5);
    /// <summary>Longest wait for an item use (a kit takes about three seconds) to be answered.</summary>
    public static readonly TimeSpan UseTimeout = TimeSpan.FromSeconds(6);

    private readonly BotContext _ctx;
    private readonly List<SpellRequest> _pending = new();
    private DateTime _deadline;
    private CastFailure _noticeFailure;
    private string _noticeText = "";
    private bool _noticeSuccess;
    private DateTime _lastStanceRequest = DateTime.MinValue;
    private string _itemSource = "";
    private DateTime _settleUntil, _otherCastUntil;

    /// <summary>
    /// After "You're too busy" the server is still doing something (and answers each refusal twice:
    /// a chat line and a use-done): sending the next spell at once would be refused too, and its
    /// stray answer would end the one after. So wait this long first.
    /// </summary>
    public static readonly TimeSpan BusySettle = TimeSpan.FromSeconds(1.2);
    /// <summary>After a cast that got no answer at all, the server may still be casting it.</summary>
    public static readonly TimeSpan NoAnswerSettle = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A cast that nobody waits for any more (its module was interrupted, or its bolt killed the target)
    /// is still going on the server, which refuses everything else until it ends: the next spell, but
    /// opening a corpse too. So hold the action lock until its answer, or <paramref name="until"/> at the latest.
    /// </summary>
    public void WaitForCast(DateTime until)
    {
        if (until <= _ctx.Now) return;
        if (until > _otherCastUntil) _otherCastUntil = until;
        _ctx.Wait(until - _ctx.Now);
    }

    /// <summary>True while waiting for the server to settle after a refusal or an unanswered cast.</summary>
    public bool Settling => _ctx.Now < _settleUntil || _ctx.Now < _otherCastUntil;

    private SpellQueue(BotContext ctx)
    {
        _ctx = ctx;
        SpellLimits.For(ctx.Host); // hears refusals from the first cast on
        ctx.Host.UseDone += OnUseDone;
        ctx.Host.Chat += OnChat;
    }

    /// <summary>The engine's queue, created (and hooked to the host's events) on first use.</summary>
    public static SpellQueue For(BotContext ctx) => All.GetValue(ctx.Engine, _ => new SpellQueue(ctx));

    /// <summary>Spells waiting, in order.</summary>
    public IReadOnlyList<SpellRequest> Pending => _pending;
    /// <summary>The spell sent and not yet answered.</summary>
    public SpellRequest? Current { get; private set; }
    /// <summary>The item used and not yet answered.</summary>
    public uint? CurrentItem { get; private set; }
    public bool Awaiting => Current is not null || CurrentItem is not null;

    /// <summary>The last action's outcome.</summary>
    public ActionResult? Last { get; private set; }

    /// <summary>A cast ended (success or not).</summary>
    public event Action<SpellRequest, ActionResult>? CastFinished;
    /// <summary>An item use ended.</summary>
    public event Action<uint, ActionResult>? UseFinished;

    public int Count(string source) => _pending.Count(r => r.Source == source);

    public void Enqueue(SpellRequest request) => _pending.Add(request);

    public void Clear(string source) => _pending.RemoveAll(r => r.Source == source);

    public SpellRequest? Peek(string source) => _pending.FirstOrDefault(r => r.Source == source);

    public bool Remove(SpellRequest request) => _pending.Remove(request);

    /// <summary>
    /// Casts the first pending request of <paramref name="source"/>; true when it was sent. It stays
    /// queued until it ends: then it is taken off whatever the outcome (the caller re-queues it if it
    /// wants another try).
    /// </summary>
    public bool CastNext(string source) => Peek(source) is { } next && TryCast(next);

    /// <summary>
    /// Sends <paramref name="request"/> now if nothing else is under way: false while busy, while
    /// the stance is changing to magic, or when the target cannot be found.
    /// </summary>
    public bool TryCast(SpellRequest request)
    {
        Update();
        if (Awaiting || _ctx.Busy || Settling) return false;
        var host = _ctx.Host;
        if (host.PlayerGuid is not { } me) return false;
        // A fighter or archer puts the wand in hand first; combat takes the weapon back up when it fights.
        if (_ctx.TryModule<Combat.CombatModule>() is { } combat && !combat.ReadyToCast(_ctx)) return false;
        if (!EnsureMagicStance()) return false;

        uint? target = request.Spell.IsUntargeted ? null : request.Target ?? me;
        Current = request;
        _noticeFailure = CastFailure.None;
        _noticeSuccess = false;
        _noticeText = "";
        var wait = TimeSpan.FromSeconds(Math.Max(CastTracker.MinimumTimeout, CastTracker.EstimateSeconds(request.Spell) + CastTracker.AnswerGrace));
        _deadline = _ctx.Now + wait;
        _ctx.Wait(wait);
        host.Cast(request.Spell.Id, target);
        return true;
    }

    /// <summary>
    /// Uses an item: on the player (<paramref name="onSelf"/>: a healing kit, a mana charge), on
    /// another object, or plainly (a potion). False while busy.
    /// </summary>
    public bool TryUse(uint item, bool onSelf = false, uint? target = null, string source = "")
    {
        Update();
        if (Awaiting || _ctx.Busy || Settling) return false;
        var host = _ctx.Host;
        if (host.PlayerGuid is not { } me) return false;
        CurrentItem = item;
        _itemSource = source;
        _deadline = _ctx.Now + UseTimeout;
        _ctx.Wait(UseTimeout);
        if (target is { } t) host.UseWithTarget(item, t);
        else if (onSelf) host.UseWithTarget(item, me);
        else host.Use(item);
        return true;
    }

    /// <summary>
    /// Asks for magic stance unless already in it; true when in it. While the change is under way
    /// the action lock is held briefly, so the next try comes after the server has answered.
    /// </summary>
    public bool EnsureMagicStance()
    {
        if (_ctx.Host.BuffsCombatMode == CombatMode.Magic) return true;
        if (_ctx.Now - _lastStanceRequest < StanceWait) return false;
        _lastStanceRequest = _ctx.Now;
        if (_ctx.Engine.State is MacroState.Healing or MacroState.Restam)
            _ctx.TryModule<HealingModule>()?.EnterRechargeStance(_ctx);
        _ctx.Host.SetCombatMode(CombatMode.Magic);
        _ctx.Wait(StanceWait);
        return false;
    }

    /// <summary>Gives up on an answer that is overdue. The modules call it every tick.</summary>
    public void Update()
    {
        if (!Awaiting || _ctx.Now < _deadline) return;
        if (Current is not null)
        {
            bool answered = _noticeSuccess || _noticeFailure != CastFailure.None;
            if (!answered) _settleUntil = _ctx.Now + NoAnswerSettle;
            FinishCast(_noticeSuccess && _noticeFailure == CastFailure.None, _noticeFailure != CastFailure.None ? _noticeFailure : _noticeSuccess ? CastFailure.None : CastFailure.Failed,
                _noticeText.Length > 0 ? _noticeText : "no answer");
        }
        else FinishUse(false, "no answer");
    }

    /// <summary>
    /// The module that sent the action under way lost control: its answer no longer matters to it,
    /// but the next action still waits for it (<see cref="WaitForCast"/>).
    /// </summary>
    public void Abandon(string source)
    {
        _pending.RemoveAll(r => r.Source == source);
        bool mine = (Current is { } c && c.Source == source) || (CurrentItem is not null && _itemSource == source);
        if (!mine) return;
        Current = null;
        CurrentItem = null;
        _ctx.Release();
        WaitForCast(_deadline);
    }

    /// <summary>Forgets what is under way (the macro stopped); the lock runs out by itself.</summary>
    public void Reset()
    {
        Current = null;
        CurrentItem = null;
        _otherCastUntil = default;
        _pending.Clear();
    }

    private void OnUseDone(uint error)
    {
        bool other = _ctx.Now < _otherCastUntil;
        _otherCastUntil = default;
        if (other && !Awaiting) _ctx.Release();
        if (Current is not null)
        {
            var codeFailure = CastTracker.FailureOf(error);
            var failure = _noticeFailure != CastFailure.None ? _noticeFailure : codeFailure;
            string text = _noticeText.Length > 0 ? _noticeText : error == 0 ? "" : World.Interaction.WeenieErrors.Describe(error) ?? $"error {error:X}";
            FinishCast(failure == CastFailure.None, failure, text);
        }
        else if (CurrentItem is not null)
        {
            FinishUse(error == 0, error == 0 ? "" : World.Interaction.WeenieErrors.Describe(error) ?? $"error {error:X}");
        }
    }

    private void OnChat(ChatLine line)
    {
        if (Current is not { } cast) return;
        if (line.Type is not (ChatMessageType.System or ChatMessageType.Magic or ChatMessageType.Spellcasting or ChatMessageType.Combat
            or ChatMessageType.CombatSelf or ChatMessageType.CombatEnemy or ChatMessageType.Broadcast)) return;
        string text = line.Text;
        var failure = CastTracker.FailureOf(text);
        if (failure != CastFailure.None)
        {
            if (_noticeFailure == CastFailure.None) { _noticeFailure = failure; _noticeText = text; }
            // "You're too busy" or an unprepared stance: nothing more is coming for this cast.
            if (failure is CastFailure.Busy or CastFailure.NotReady) FinishCast(false, failure, text);
            return;
        }
        if (CastTracker.IsSuccessNotice(text) && text.Contains(cast.Spell.Name, StringComparison.OrdinalIgnoreCase))
        {
            _noticeSuccess = true;
            if (_noticeText.Length == 0) _noticeText = text;
        }
    }

    private void FinishCast(bool success, CastFailure failure, string text)
    {
        if (Current is not { } cast) return;
        Current = null;
        _pending.Remove(cast);
        _ctx.Release();
        if (failure is CastFailure.Busy) _settleUntil = _ctx.Now + BusySettle;
        if (failure is CastFailure.MissingComponents) SpellLimits.For(_ctx.Host).ServerRefused();
        var result = new ActionResult(success, success ? CastFailure.None : failure == CastFailure.None ? CastFailure.Failed : failure, text);
        Last = result;
        CastFinished?.Invoke(cast, result);
    }

    private void FinishUse(bool success, string text)
    {
        if (CurrentItem is not { } item) return;
        CurrentItem = null;
        _ctx.Release();
        var result = new ActionResult(success, success ? CastFailure.None : CastFailure.Failed, text);
        Last = result;
        UseFinished?.Invoke(item, result);
    }
}
