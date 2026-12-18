using System.Text.RegularExpressions;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Automation.Options;
using AcClient.Core.Messages;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Buffs;

/// <summary>The self-buffing settings (LifeTank's Buffs tab).</summary>
public sealed class RebuffSettings
{
    /// <summary>Keep the buffs up (chkEnableBuffing).</summary>
    public bool EnableBuffing { get; set; } = true;
    /// <summary>The families to keep up, in casting order ("Strength Self", "Armor Self", "Blood Drinker Self", ...).</summary>
    public List<string> Buffs { get; set; } = new();
    /// <summary>Highest level to cast (chMaxBuffSpellLevel); the best known level at or under it is used.</summary>
    public int BuffsSpellsLevel { get; set; } = 8;
    /// <summary>Renew a buff when it has less than this many seconds left.</summary>
    public int RebuffSecondsLeft { get; set; } = 180;
    /// <summary>When the macro starts, renew every buff with less than <see cref="RebuffOnStartMinutes"/> left (chkRebuffOnStart).</summary>
    public bool RebuffOnStart { get; set; } = true;
    public int RebuffOnStartMinutes { get; set; } = 15;
    /// <summary>
    /// Minutes an item buff (cast on weapons and armour: its timer is on the item, not the player)
    /// is trusted to last before it is cast again (txtRebuffInterval). "The spell ... has expired"
    /// renews it at once.
    /// </summary>
    public int RebuffInterval { get; set; } = 45;
    /// <summary>Cast only a few buffs per turn, giving the rest of the macro a turn between (chkContinuousBuffing).</summary>
    public bool ContinuousBuffing { get; set; }
    /// <summary>Buffs per turn in continuous buffing (txtNumContinuousBuffs).</summary>
    public int NumContinuousBuffs { get; set; } = 1;
    /// <summary>Seconds between turns in continuous buffing.</summary>
    public int ContinuousPauseSeconds { get; set; } = 20;
    /// <summary>Cast the magic masteries, Focus and Willpower first, so the rest land (PreBuffCheck).</summary>
    public bool MasteriesFirst { get; set; } = true;
}

/// <summary>Where one buff of the list stands.</summary>
public sealed record BuffStatus(string Family, SpellInfo? Spell, double? Remaining, bool Due, string Note)
{
    public bool OnItems => Spell?.School == MagicSchool.Item;
}

/// <summary>
/// Keeps the character's buffs up (LifeTank's clsBuffer and clsMacro.GoRebuff / ForceRebuff /
/// OnRebuffComplete). For each family in the list it casts the highest level the character
/// knows, at most <see cref="RebuffSettings.BuffsSpellsLevel"/>, when the buff is missing, weaker
/// than that spell, or about to run out: the time left comes from the client's enchantment
/// registry. Buffs on items (weapon and armour spells) are timed from their last cast instead.
/// In Rebuff mode the macro stops once every buff is up.
/// </summary>
public sealed class RebuffModule : BotModule<RebuffSettings>, IRebuffTimer, IMacroCommandHandler
{
    /// <summary>Cast first, in this order, when <see cref="RebuffSettings.MasteriesFirst"/> (LifeTank's PreBuffCheck).</summary>
    public static readonly string[] Masteries =
    [
        "Creature Enchantment Mastery Self", "Willpower Self", "Focus Self", "Life Magic Mastery Self", "Item Enchantment Mastery Self",
    ];

    private static readonly Regex ItemExpired = new(@"^The spell (.+) on (.+) has expired\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public override MacroState State => MacroState.Rebuff;
    public override int Priority => 70;
    public override bool RunsWhenStopped => true;
    public override bool Enabled => (Settings.EnableBuffing || _forced.Count > 0) && Settings.Buffs.Count > 0;

    private readonly Dictionary<string, DateTime> _itemCastAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _itemExpired = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _forced = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The player asked for this rebuff (ForceRebuff): it goes ahead even among monsters.</summary>
    private bool _forcedByPlayer;
    private DateTime _fightCheckedAt;
    private bool _fighting;
    private readonly Dictionary<string, DateTime> _skipUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _failures = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _startedAt = DateTime.MinValue;
    private bool _wasRunning;
    private DateTime _pausedUntil;
    private int _castThisTurn;

    /// <summary>Buffs cast since the module took control, and how many it meant to cast (LifeTank's progBuffs).</summary>
    public int Progress { get; private set; }
    public int ToCast { get; private set; }

    /// <summary>When the macro was last started (the rebuff-on-start window is measured from it).</summary>
    public DateTime StartedAt => _startedAt;

    private BotContext? _ctx;

    /// <summary>Time until the first buff of the list comes due (zero when one is due); null with nothing to keep up.</summary>
    public TimeSpan? NextRebuffIn
    {
        get
        {
            if (_ctx is not { } ctx || !Settings.EnableBuffing || Settings.Buffs.Count == 0) return null;
            double? soonest = null;
            foreach (var s in Status(ctx))
            {
                if (s.Spell is null) continue;
                double wait = s.Due ? 0 : s.Remaining is { } r && !double.IsInfinity(r) ? Math.Max(0, r - Settings.RebuffSecondsLeft) : double.PositiveInfinity;
                if (soonest is null || wait < soonest) soonest = wait;
            }
            return soonest is { } w && !double.IsInfinity(w) ? TimeSpan.FromSeconds(w) : null;
        }
    }

    public IEnumerable<string> CommandHelp => ["rebuff : casts every buff of the list now", "buffstatus : lists the buffs and their time left"];

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        switch (verb.ToLowerInvariant())
        {
            case "rebuff":
            case "forcerebuff":
                ForceRebuff();
                reply("Forcing rebuff...");
                return true;
            case "buffstatus":
            case "buffs":
                var list = Status(ctx);
                if (list.Count == 0) reply("No buffs in the list");
                foreach (var s in list)
                    reply($"{s.Family}: {s.Spell?.Name ?? s.Note}" + (s.Spell is null ? "" : s.Remaining is { } r ? (double.IsInfinity(r) ? " (item)" : $" {MacroFormat.Time(TimeSpan.FromSeconds(r))} left") : " missing") + (s.Due ? ", due" : ""));
                return true;
        }
        return false;
    }

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        var queue = SpellQueue.For(ctx);
        queue.CastFinished += (req, result) => { if (req.Source == Name) OnCastFinished(ctx, req, result); };
        ctx.Host.Chat += line => OnChat(ctx, line);
    }

    public override void Background(BotContext ctx)
    {
        bool running = ctx.Engine.Running;
        if (running) SpellQueue.For(ctx).Update();
        if (running && !_wasRunning) OnMacroStart(ctx);
        _wasRunning = running;

        // Rebuff mode: once every buff is up, the cycle is complete (OnRebuffComplete).
        if (ctx.Macro.Mode == MacroMode.Rebuff && running && !ctx.Engine.Paused && ctx.Engine.Current is null
            && !SpellQueue.For(ctx).Awaiting && !ctx.Busy && !Due(ctx).Any())
        {
            ctx.Log(this, "Buff cycle completed", BotLogLevel.Action);
            ctx.Engine.Stop();
        }
    }

    private void OnMacroStart(BotContext ctx)
    {
        _startedAt = ctx.Now;
        _forcedByPlayer = false;
        _skipUntil.Clear();
        _failures.Clear();
        _pausedUntil = DateTime.MinValue;
        if (!Settings.RebuffOnStart)
        {
            // Item buffs cannot be seen: unless asked to buff at once, trust them for one interval.
            foreach (var family in Settings.Buffs) _itemCastAt.TryAdd(family, ctx.Now);
            return;
        }
        // Rebuff on start: renew whatever would run out soon, so the hunt starts fully buffed.
        foreach (var s in Status(ctx))
            if (s.Spell is not null && (s.Remaining is null || s.Remaining < Settings.RebuffOnStartMinutes * 60.0)) _forced.Add(s.Family);
    }

    /// <summary>LifeTank's ForceRebuff: cast every buff in the list once, whatever its time left.</summary>
    public void ForceRebuff()
    {
        _forced.Clear();
        _forced.UnionWith(Settings.Buffs);
        _forcedByPlayer = true;
        _pausedUntil = DateTime.MinValue;
    }

    public bool Forcing => _forced.Count > 0;

    /// <summary>The list in casting order (masteries first when asked).</summary>
    public IEnumerable<string> Ordered()
    {
        var list = Settings.Buffs.Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!Settings.MasteriesFirst) return list;
        int Rank(string f) { int i = Array.FindIndex(Masteries, m => m.Equals(f, StringComparison.OrdinalIgnoreCase)); return i < 0 ? Masteries.Length : i; }
        return list.Select((f, i) => (f, i)).OrderBy(p => Rank(p.f)).ThenBy(p => p.i).Select(p => p.f);
    }

    /// <summary>Every buff of the list with its spell, its time left and whether it is due now.</summary>
    public IReadOnlyList<BuffStatus> Status(BotContext ctx) => Ordered().Select(f => StatusOf(ctx, f)).ToList();

    public IEnumerable<BuffStatus> Due(BotContext ctx)
    {
        bool fighting = Fighting(ctx);
        return Status(ctx).Where(s => s.Due && (!fighting || Urgent(s)));
    }

    /// <summary>
    /// Whether monsters are in reach and combat would fight them. Then only buffs that are gone
    /// are cast; renewing ones that are running out, and the start-of-hunt rebuff, wait until the
    /// area is clear, so the macro does not stand casting while it is beaten on. A rebuff the
    /// player asked for goes ahead anyway.
    /// </summary>
    public bool Fighting(BotContext ctx)
    {
        if (_forcedByPlayer || ctx.Macro.Mode != MacroMode.Normal) return false;
        if (ctx.Now - _fightCheckedAt < TimeSpan.FromSeconds(0.5) && ctx.Now >= _fightCheckedAt) return _fighting;
        _fightCheckedAt = ctx.Now;
        _fighting = ctx.TryModule<Combat.CombatModule>() is { Enabled: true } combat && ctx.Host.Player is { } me
            && combat.Targets.AnyTarget(ctx.Host.Objects, me, ctx.Now);
        return _fighting;
    }

    /// <summary>A buff worth stopping a fight for: one that is not on at all (an item buff only when its expiry was seen).</summary>
    private bool Urgent(BuffStatus s) =>
        s.Spell is { } spell && (spell.School == MagicSchool.Item ? _itemExpired.Contains(s.Family) : s.Remaining is null);

    public BuffStatus StatusOf(BotContext ctx, string familyName)
    {
        var host = ctx.Host;
        var catalog = SpellCatalog.For(host);
        var family = catalog.Family(familyName, host.Spellbook, self: true)
            ?? (catalog.Family(familyName, host.Spellbook, self: false) is { OnWornItems: true } items ? items : null);
        if (family is null) return new BuffStatus(familyName, null, null, false, catalog.IsEmpty ? "no spell data" : "unknown spell");
        // Revitalize, heals and other instant spells never stay on: as "buffs" they would always be missing and cast forever.
        if (!family.IsEnchantment) return new BuffStatus(familyName, null, null, false, "instant spell, not a buff");
        var spell = family.Best(host.Spellbook, Settings.BuffsSpellsLevel);
        if (spell is null) return new BuffStatus(familyName, null, null, false, $"no level {Settings.BuffsSpellsLevel} or lower known");

        double? remaining = Remaining(ctx, spell);
        bool skipped = _skipUntil.TryGetValue(familyName, out var until) && ctx.Now < until;
        bool forced = _forced.Contains(familyName);
        double renewAt = Settings.RebuffSecondsLeft;
        bool due = !skipped && (forced || remaining is null || remaining < renewAt || (spell.School == MagicSchool.Item && _itemExpired.Contains(familyName)));
        string note = skipped ? "waiting after failures" : forced ? "renewing" : remaining is null ? "missing" : due ? "running out" : "";
        return new BuffStatus(familyName, spell, remaining, due, note);
    }

    /// <summary>
    /// Seconds left of <paramref name="spell"/>'s effect on the player: the longest-lasting
    /// enchantment of its category at least as strong (infinite for an item's spell), or null when
    /// there is none. Item-school spells are timed from their last cast.
    /// </summary>
    public double? Remaining(BotContext ctx, SpellInfo spell)
    {
        if (spell.School == MagicSchool.Item)
        {
            var family = SpellCatalog.For(ctx.Host).FamilyOf(spell.Id);
                if (family is null || !_itemCastAt.TryGetValue(family.Name, out var at)) return null;
            double left = Settings.RebuffInterval * 60.0 - (ctx.Now - at).TotalSeconds;
            return left > 0 ? left : null;
        }
        double? best = null;
        foreach (var e in ctx.Host.Enchantments.Snapshot())
        {
            if (e.Spell.IsCooldown || e.Spell.IsVitae) continue;
            bool same = e.Spell.SpellId == spell.Id || (spell.Category != 0 && e.Spell.Category == spell.Category && e.Spell.Power >= spell.Power);
            if (!same) continue;
            if (best is null || e.Remaining > best) best = e.Remaining;
        }
        return best;
    }

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Macro.Mode == MacroMode.Survive && _forced.Count == 0) return false;
        if (ctx.Now < _pausedUntil) return false;
        return Due(ctx).Any();
    }

    public override void Begin(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        queue.Clear(Name);
        Fill(ctx, queue);
        _castThisTurn = 0;
        Progress = 0;
        ToCast = queue.Count(Name);
        ctx.Log(this, $"Rebuffing: {ToCast} to cast");
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        var queue = SpellQueue.For(ctx);
        if (interrupted) queue.Abandon(Name);
        else queue.Clear(Name);
    }

    private void Fill(BotContext ctx, SpellQueue queue)
    {
        var me = ctx.Host.PlayerGuid;
        foreach (var s in Due(ctx))
            if (s.Spell is { } spell) queue.Enqueue(new SpellRequest(spell, me, Name) { Tag = s.Family });
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || ctx.Busy) return BotStatus.Running;
        if (Settings.ContinuousBuffing && _castThisTurn >= Math.Max(1, Settings.NumContinuousBuffs))
        {
            _pausedUntil = ctx.Now + TimeSpan.FromSeconds(Math.Max(1, Settings.ContinuousPauseSeconds));
            return BotStatus.Done;
        }
        while (queue.Peek(Name) is { } next)
        {
            // Still needed? (Someone else may have cast it, or it was upgraded meanwhile.)
            var status = StatusOf(ctx, (string)next.Tag!);
            if (!status.Due || status.Spell is null || (Fighting(ctx) && !Urgent(status))) { queue.Remove(next); continue; }
            if (status.Spell.Id != next.Spell.Id) { queue.Remove(next); queue.Enqueue(next with { Spell = status.Spell }); continue; }
            if (queue.TryCast(next)) ctx.Log(this, $"Casting {next.Spell.Name} ({Progress + 1}/{Math.Max(ToCast, Progress + 1)})", BotLogLevel.Action);
            return BotStatus.Running;
        }
        // The queue ran dry: anything that came due meanwhile (or failed and should be retried)?
        Fill(ctx, queue);
        if (queue.Count(Name) > 0)
        {
            ToCast = Math.Max(ToCast, Progress + queue.Count(Name));
            return BotStatus.Running;
        }
        // Among monsters the forced buffs that had to wait stay forced, for when the area is clear.
        if (!Fighting(ctx)) { _forced.Clear(); _forcedByPlayer = false; }
        return BotStatus.Done;
    }

    private void OnCastFinished(BotContext ctx, SpellRequest req, ActionResult result)
    {
        string family = req.Tag as string ?? req.Spell.Name;
        if (result.Success)
        {
            _failures.Remove(family);
            _forced.Remove(family);
            if (_forced.Count == 0) _forcedByPlayer = false;
            if (req.Spell.School == MagicSchool.Item)
            {
                _itemCastAt[family] = ctx.Now;
                _itemExpired.Remove(family);
            }
            Progress++;
            _castThisTurn++;
            return;
        }
        int failures = _failures[family] = _failures.GetValueOrDefault(family) + 1;
        TimeSpan? skip = result.Failure switch
        {
            CastFailure.MissingComponents => TimeSpan.FromMinutes(5),
            CastFailure.WrongPlace or CastFailure.TargetMissing or CastFailure.OutOfRange => TimeSpan.FromMinutes(1),
            _ when failures >= 4 => TimeSpan.FromMinutes(1),
            _ => null,
        };
        if (skip is { } s)
        {
            _skipUntil[family] = ctx.Now + s;
            _failures.Remove(family);
            ctx.Log(this, $"{req.Spell.Name}: {CastTracker.Caption(result.Failure)}; trying again in {s.TotalMinutes:0} min", BotLogLevel.Warning);
        }
    }

    /// <summary>"The spell Blood Drinker VI on Sword has expired." renews that item buff (CheckExpiredItemSpell).</summary>
    private void OnChat(BotContext ctx, ChatLine line)
    {
        if (line.Type is not (ChatMessageType.Magic or ChatMessageType.System or ChatMessageType.Spellcasting or ChatMessageType.Broadcast)) return;
        var m = ItemExpired.Match(line.Text.Trim());
        if (!m.Success) return;
        var catalog = SpellCatalog.For(ctx.Host);
        if (catalog.SpellNamed(m.Groups[1].Value) is not { } spell || catalog.FamilyOf(spell.Id) is not { } family) return;
        // The self version of the same family (the list holds the Self names).
        var self = catalog.Families.FirstOrDefault(f => f.Self && f.Category == family.Category && f.School == family.School && Settings.Buffs.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
        string name = self?.Name ?? family.Name;
        if (Settings.Buffs.Contains(name, StringComparer.OrdinalIgnoreCase)) _itemExpired.Add(name);
    }

    // ------------------------------------------------------------------ the lists the page offers

    /// <summary>
    /// Buff families the character can cast on itself: beneficial creature, life and item
    /// enchantments, including the item spells for worn armour and weapons (banes, Impenetrability).
    /// </summary>
    public static IEnumerable<SpellFamily> SelfBuffFamilies(IBotHost host) =>
        SpellCatalog.For(host).Families
            .Where(f => (f.Self || f.OnWornItems) && !f.Fellow && f.Beneficial && f.IsEnchantment && f.School is MagicSchool.Creature or MagicSchool.Life or MagicSchool.Item && f.Knows(host.Spellbook))
            .OrderBy(f => f.School).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Buff families the character can cast on others (for buddies).</summary>
    public static IEnumerable<SpellFamily> OtherBuffFamilies(IBotHost host) =>
        SpellCatalog.For(host).Families
            .Where(f => !f.Self && !f.Fellow && f.Beneficial && f.IsEnchantment && f.School is MagicSchool.Creature or MagicSchool.Life && f.Knows(host.Spellbook))
            .OrderBy(f => f.School).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase);
}
