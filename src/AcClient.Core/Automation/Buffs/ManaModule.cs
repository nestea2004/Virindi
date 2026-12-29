using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Buffs;

/// <summary>Mana stone and mana charge settings (LifeTank's chkUseManaCharge, chkUseManaStone, chkUseMassiveCharges, chkRechargeManaStones).</summary>
public sealed class ManaSettings
{
    public bool ManaChargesWhenOff { get; set; }
    public int ManaStoneLootCount { get; set; }
    public int ManaTankMinimumMana { get; set; }
    public List<string> ChargeNames { get; set; } = [];
    public List<string> StoneNames { get; set; } = [];
    /// <summary>Refill worn items when the game says one is low on mana (chkUseManaCharge).</summary>
    public bool UseManaCharge { get; set; } = true;
    /// <summary>
    /// Virindi's own: refill as soon as anything worn drops below this much of its mana, checked by
    /// appraising what you wear now and then, instead of waiting for the game's "low on mana"
    /// warning. 0: only on the warning.
    /// </summary>
    public int RefillBelowPercent { get; set; } = 25;
    /// <summary>Use charged mana stones for it, the emptiest first (chkUseManaStone).</summary>
    public bool UseManaStone { get; set; } = true;
    /// <summary>Also use Massive Mana Charges (chkUseMassiveCharges).</summary>
    public bool UseMassiveCharges { get; set; }
    /// <summary>Fill empty mana stones by draining the items listed below (chkRechargeManaStones). The drained item is destroyed.</summary>
    public bool RechargeManaStones { get; set; }
    /// <summary>Carried items that may be drained into empty stones, by name (LifeTank took them from its loot rules).</summary>
    public List<string> ManaDrainItems { get; set; } = new();
}

/// <summary>
/// Mana charges and mana stones (LifeTank's clsMacro.setLowManaCheck / goManaCharge /
/// UseManaCharge / doneManaCharge, goManaStoneRecharge / RechargeManaStone and
/// Vitals.findManaCharge). When a worn item is "low on mana" it uses a charged mana stone or a
/// mana charge on the character, which refills what it wears. With nothing else to do it can fill
/// empty stones from items set aside for draining.
/// </summary>
public sealed class ManaModule : BotModule<ManaSettings>
{
    /// <summary>LifeTank had no state of its own for this (ST_MANACHARGE); it is a kind of restoring.</summary>
    public override MacroState State => MacroState.Restam;
    public override int Priority => 80;
    public override bool Enabled => Settings.UseManaCharge || Settings.RechargeManaStones;

    /// <summary>Allow 8 seconds for a mana charge (m_tmrManaChargeTimer).</summary>
    public static readonly TimeSpan ChargeTimeout = TimeSpan.FromSeconds(8);

    private readonly HashSet<uint> _offered = new();
    private readonly Dictionary<uint, DateTime> _appraisedAt = new();
    private DateTime _nextAppraise;
    private DateTime _turnEnds;
    private bool _used;
    private bool _recharging;

    /// <summary>A worn item said it is low on (or out of) mana and nothing has refilled it yet.</summary>
    public bool NeedManaCharge { get; private set; }

    public override void Attach(BotContext ctx)
    {
        ctx.Host.Chat += line =>
        {
            if (line.Type is not (ChatMessageType.Magic or ChatMessageType.Spellcasting or ChatMessageType.System)) return;
            string t = line.Text;
            if (t.Contains("low on mana", StringComparison.OrdinalIgnoreCase) || t.Contains("out of mana", StringComparison.OrdinalIgnoreCase))
                SetLowManaCheck();
        };
        SpellQueue.For(ctx).UseFinished += (item, result) =>
        {
            if (_offCharge == item)
            {
                _offCharge = null;
                if (result.Success) { NeedManaCharge = false; WornRefilled(ctx.Host); }
                else _refused[item] = ctx.Now + RefusedTime;
                return;
            }
            if (ctx.Engine.Current != this) return;
            _used = true;
            if (!result.Success) _refused[item] = ctx.Now + RefusedTime;
        };
    }

    /// <summary>setLowManaCheck.</summary>
    public void SetLowManaCheck()
    {
        if (Settings.UseManaCharge) NeedManaCharge = true;
    }

    /// <summary>Lets another module (looting) offer an item to be drained into an empty stone.</summary>
    public void OfferDrainItem(uint guid) => _offered.Add(guid);

    public override bool RunsWhenStopped => Settings.ManaChargesWhenOff;
    private DateTime _offCheck;
    private uint? _offCharge;

    public override void Background(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        queue.Update();
        // While stopped, only refill worn equipment. Never drain carried items or override Pause.
        if (ctx.Engine.Running || !Settings.ManaChargesWhenOff || !Settings.UseManaCharge ||
            ctx.Host.PlayerGuid == null || ctx.Busy || queue.Awaiting || ctx.Now < _offCheck) return;
        _offCheck = ctx.Now.AddSeconds(3);
        _now = ctx.Now;
        CheckWornMana(ctx);
        if (!NeedManaCharge) return;
        IdManaStones(ctx);
        if (FindManaCharge(ctx.Host) is not { } charge) return;
        _offCharge = charge.Guid;
        if (!queue.TryUse(charge.Guid, onSelf: true, source: Name)) { _offCharge = null; return; }
        if (IsStone(charge)) MarkUsed(ctx.Host, charge.Guid);
        ctx.Log(this, "Refilling equipment with " + charge.Name, BotLogLevel.Action);
    }

    public bool WantsStone(IBotHost host, WorldObject item) =>
        Settings.ManaStoneLootCount > 0 && IsStone(item) && ListedStone(item) &&
        Belongings.Items(host).Count(o => IsStone(o) && ListedStone(o)) < Settings.ManaStoneLootCount;

    private bool ListedStone(WorldObject o) => Settings.StoneNames.Count == 0 ||
        Settings.StoneNames.Contains(o.Name, StringComparer.OrdinalIgnoreCase);


    // Stones used since their last appraisal: what is known of their mana is out of date.
    private readonly Dictionary<uint, ItemAppraisal?> _stale = new();

    /// <summary>How often worn items are checked, and how long a reading of one stays good.</summary>
    public static readonly TimeSpan WornCheckEvery = TimeSpan.FromSeconds(60), WornReadingLasts = TimeSpan.FromMinutes(5);
    private DateTime _nextWornCheck;
    private readonly Dictionary<uint, DateTime> _wornReadAt = new();

    /// <summary>
    /// Every <see cref="WornCheckEvery"/>, appraises one worn magical item whose mana reading is
    /// missing or old (one a check, so it stays quiet), and asks for a refill when any worn item
    /// is below <see cref="ManaSettings.RefillBelowPercent"/>.
    /// </summary>
    private void CheckWornMana(BotContext ctx)
    {
        if (!Settings.UseManaCharge || Settings.RefillBelowPercent <= 0 || NeedManaCharge || ctx.Now < _nextWornCheck) return;
        _nextWornCheck = ctx.Now + WornCheckEvery;
        var host = ctx.Host;
        var worn = Belongings.Items(host).Where(o => Belongings.IsWorn(host, o) && Magical(host, o)).ToList();
        foreach (var item in worn)
        {
            var appraisal = host.BuffsAppraisal(item.Guid);
            if (ManaOf(host, item) is not int now || appraisal?.Int(Prop.Int.ItemMaxMana) is not int max || max <= 0) continue;
            if (now * 100 < max * Settings.RefillBelowPercent)
            {
                ctx.Log(this, $"{item.Name} is down to {now * 100 / max}% of its mana", BotLogLevel.Info);
                SetLowManaCheck();
                return;
            }
        }
        // Unknown ones first (one every few seconds until all are read), then the oldest reading.
        bool Recent(WorldObject o) => _wornReadAt.TryGetValue(o.Guid, out var at) && ctx.Now - at <= WornReadingLasts;
        var unknown = worn.FirstOrDefault(o => ManaOf(host, o) is null && !(_wornReadAt.TryGetValue(o.Guid, out var at) && ctx.Now - at < TimeSpan.FromSeconds(30)));
        var next = unknown ?? worn.Where(o => !Recent(o)).OrderBy(o => _wornReadAt.GetValueOrDefault(o.Guid)).FirstOrDefault();
        if (next is null) return;
        _wornReadAt[next.Guid] = ctx.Now;
        host.Appraise(next.Guid);
        if (unknown is not null) _nextWornCheck = ctx.Now + TimeSpan.FromSeconds(3);
    }

    /// <summary>Worn things that use mana: known from an appraisal, else from the magical glow.</summary>
    private static bool Magical(IBotHost host, WorldObject o) =>
        host.BuffsAppraisal(o.Guid)?.Int(Prop.Int.ItemMaxMana) is int max ? max > 0 : (o.Details.UiEffects & UiEffects.Magical) != 0;

    /// <summary>After a refill what is known of the worn items' mana is out of date: read each again.</summary>
    private void WornRefilled(IBotHost host)
    {
        foreach (var o in Belongings.Items(host).Where(o => Belongings.IsWorn(host, o)))
        {
            _stale[o.Guid] = host.BuffsAppraisal(o.Guid);
            _wornReadAt.Remove(o.Guid);
        }
        _nextWornCheck = _now + TimeSpan.FromSeconds(5);
    }

    private int? ManaOf(IBotHost host, WorldObject item)
    {
        var appraisal = host.BuffsAppraisal(item.Guid);
        if (_stale.TryGetValue(item.Guid, out var old))
        {
            if (ReferenceEquals(old, appraisal)) return null;
            _stale.Remove(item.Guid);
        }
        return appraisal?.Int(Prop.Int.ItemCurMana);
    }

    private void MarkUsed(IBotHost host, uint stone)
    {
        _stale[stone] = host.BuffsAppraisal(stone);
        _appraisedAt.Remove(stone);
    }

    /// <summary>
    /// A mana stone for refilling items. Not an Aetheria Mana Stone: that one reveals an Aetheria's
    /// sigil ("You can't use the Aetheria Mana Stone on Aetheria because the sigil is already visible").
    /// </summary>
    private static bool IsStone(WorldObject o) => (o.Type & ItemType.ManaStone) != 0 && o.Name.Contains("Stone", StringComparison.OrdinalIgnoreCase)
        && !o.Name.Contains("Aetheria", StringComparison.OrdinalIgnoreCase);

    /// <summary>A stone or charge the server refused: left alone for <see cref="RefusedTime"/> instead of tried over and over.</summary>
    private readonly Dictionary<uint, DateTime> _refused = new();
    private static readonly TimeSpan RefusedTime = TimeSpan.FromMinutes(10);
    private DateTime _now;

    private bool Refused(WorldObject o) => _refused.TryGetValue(o.Guid, out var until) && until > _now;

    /// <summary>Appraises carried mana stones whose mana is not known yet, one a second (idManaStones).</summary>
    private void IdManaStones(BotContext ctx)
    {
        if (ctx.Now < _nextAppraise) return;
        var host = ctx.Host;
        var unknown = Belongings.Items(host).FirstOrDefault(o => IsStone(o) && ManaOf(host, o) is null
            && (!_appraisedAt.TryGetValue(o.Guid, out var at) || ctx.Now - at > TimeSpan.FromSeconds(30)));
        if (unknown is null) return;
        _appraisedAt[unknown.Guid] = ctx.Now;
        _nextAppraise = ctx.Now + TimeSpan.FromSeconds(1);
        host.Appraise(unknown.Guid);
    }

    /// <summary>findManaCharge: the emptiest charged stone, else a mana charge (no massive ones unless allowed).</summary>
    public WorldObject? FindManaCharge(IBotHost host)
    {
        var items = Belongings.Items(host).Where(o => !Belongings.IsWorn(host, o)).ToList();
        if (Settings.UseManaStone)
        {
            var stone = items.Where(o => IsStone(o) && ListedStone(o) && !Refused(o) && ManaOf(host, o) is > 1).OrderBy(o => ManaOf(host, o)).FirstOrDefault();
            if (stone is not null) return stone;
        }
        return items.FirstOrDefault(o => !Refused(o) && o.Name.EndsWith("Mana Charge", StringComparison.OrdinalIgnoreCase)
            && (Settings.ChargeNames.Count > 0 ? Settings.ChargeNames.Contains(o.Name, StringComparer.OrdinalIgnoreCase)
                : Settings.UseMassiveCharges || !o.Name.Contains("Massive", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>getEmptyManaStone: a carried stone known to hold no mana.</summary>
    public WorldObject? FindEmptyStone(IBotHost host) =>
        Belongings.Items(host).FirstOrDefault(o => !Belongings.IsWorn(host, o) && IsStone(o) && ManaOf(host, o) == 0);

    /// <summary>getHighManaItem: an item offered or named for draining, carried and not worn.</summary>
    public WorldObject? FindDrainItem(IBotHost host)
    {
        _offered.RemoveWhere(g => host.Find(g) is not { } o || !Belongings.IsMine(host, o));
        bool CanDrain(WorldObject o) => !Belongings.IsWorn(host, o) && !IsStone(o) &&
            (Settings.ManaTankMinimumMana <= 0 || ManaOf(host, o) >= Settings.ManaTankMinimumMana);
        var offered = _offered.Select(host.Find).FirstOrDefault(o => o is not null && CanDrain(o));
        if (offered is not null) return offered;
        if (Settings.ManaDrainItems.Count == 0) return null;
        return Belongings.Items(host).FirstOrDefault(o => CanDrain(o) &&
            Settings.ManaDrainItems.Contains(o.Name, StringComparer.OrdinalIgnoreCase));
    }

    public override bool WantsControl(BotContext ctx)
    {
        var host = ctx.Host;
        _now = ctx.Now;
        CheckWornMana(ctx);
        if (NeedManaCharge || Settings.RechargeManaStones) IdManaStones(ctx);
        if (NeedManaCharge)
        {
            if (FindManaCharge(host) is not null) return true;
            // Nothing to refill with (yet: stones may still be being appraised).
            if (!Belongings.Items(host).Any(o => IsStone(o) && ManaOf(host, o) is null))
            {
                ctx.Log(this, "Could not find any mana charges", BotLogLevel.Warning);
                NeedManaCharge = false;
                _nextWornCheck = ctx.Now + TimeSpan.FromMinutes(5); // don't warn again every minute
            }
            return false;
        }
        return Settings.RechargeManaStones && ctx.Engine.Current is null && FindEmptyStone(host) is not null && FindDrainItem(host) is not null;
    }

    public override void Begin(BotContext ctx)
    {
        _turnEnds = ctx.Now + ChargeTimeout;
        _used = false;
        _recharging = !NeedManaCharge;
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        if (interrupted) SpellQueue.For(ctx).Abandon(Name);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var host = ctx.Host;
        _now = ctx.Now;
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || ctx.Busy) return BotStatus.Running;
        if (_used)
        {
            // doneManaCharge
            if (!_recharging) { NeedManaCharge = false; WornRefilled(host); }
            return BotStatus.Done;
        }
        if (ctx.Now >= _turnEnds)
        {
            ctx.Log(this, "Mana charge timed out", BotLogLevel.Warning);
            NeedManaCharge = false;
            return BotStatus.Failed;
        }
        if (!_recharging)
        {
            if (FindManaCharge(host) is not { } charge) { NeedManaCharge = false; return BotStatus.Done; }
            if (queue.TryUse(charge.Guid, onSelf: true, source: Name))
            {
                if (IsStone(charge)) MarkUsed(host, charge.Guid);
                ctx.Log(this, "Using " + charge.Name, BotLogLevel.Action);
            }
            return BotStatus.Running;
        }
        if (FindEmptyStone(host) is not { } stone || FindDrainItem(host) is not { } item) return BotStatus.Done;
        if (queue.TryUse(stone.Guid, target: item.Guid, source: Name))
        {
            _offered.Remove(item.Guid);
            MarkUsed(host, stone.Guid);
            ctx.Log(this, $"Draining {item.Name} into {stone.Name}", BotLogLevel.Action);
        }
        return BotStatus.Running;
    }
}
