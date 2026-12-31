using System.Text.RegularExpressions;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Character;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Combat;

/// <summary>
/// Fighting (LifeTank's clsMacroCombat with the combat parts of clsMacro, clsMacroEquip and
/// clsMacroChangeCM): picks the best monster in range, equips the weapon, bow or wand and takes
/// the matching stance, then attacks — melee and missile with the set height and power, casters
/// with yield, imperil, vuln and other debuffs before war or void spells. Results come from the
/// host's events (AttackDone, UseDone, combat notices, health, removals and chat).
/// </summary>
public sealed partial class CombatModule : BotModule<CombatSettings>, Options.IMacroCommandHandler
{
    /// <summary>Seconds without progress before the fight is dropped (SECURE_TIMER).</summary>
    public static readonly TimeSpan SecureTime = TimeSpan.FromSeconds(5);
    /// <summary>How long to wait for a cast's UseDone.</summary>
    public static readonly TimeSpan CastTimeout = TimeSpan.FromSeconds(8);
    /// <summary>Melee/missile: re-send the attack if nothing came of it after this long.</summary>
    public static readonly TimeSpan AttackRetry = TimeSpan.FromSeconds(3);

    private const uint ErrTooTired = 0x003E, ErrAlreadyAttacking = 0x042A, ErrBusy = 0x001D;
    private const uint ErrNoComponents = 0x0400, ErrNoMana = 0x0401, ErrFizzle = 0x0402, ErrTargetMissing = 0x0403,
        ErrOutOfRange = 0x0406, ErrUnprepared = 0x040A;

    private enum Phase { NextThink, Attacking }

    /// <summary>What a cast was for (eActionType).</summary>
    public enum CastKind { War, Vuln, Imperil, Yield, Debuff }

    private sealed record PendingCast(SpellInfo Spell, CastKind Kind, uint Target, DamageElement Element, string? Family, DateTime SentAt)
    {
        public uint Wand { get; init; }
        public bool Resolved { get; set; }
    }

    private BotContext? _ctx;
    private Phase _phase = Phase.NextThink;
    private DateTime _secureUntil, _attackCheckAt, _nextAttackAt, _dangerUntil, _nextScan, _arrowRetryAt;
    private bool _scanFound, _attackPushed;
    private PendingCast? _cast;
    private string? _lostCritter;
    private string _lastAmmoName = "";
    private readonly HashSet<string> _warned = new();
    private readonly HashSet<(CombatType, uint)> _wrongTypeWarned = new();
    private IReadOnlyDictionary<uint, SpellInfo>? _catalogTable;
    private SpellCatalog? _catalog;

    public CombatModule()
    {
        Targets = new Targeting
        {
            Settings = () => Settings,
            CombatType = () => _ctx?.Macro.CombatType ?? CombatType.Melee,
            PlayerPosition = () => _ctx?.Host.NavPosition,
            InSight = o => !Settings.UseProjectileAwareness || (_ctx?.Host.InSight(o) ?? true),
            SpellRange = SpellRange,
        };
    }

    public override string Name => "Combat";
    public override MacroState State => MacroState.Combat;
    public override int Priority => 40;
    public override bool Enabled => Settings.Enabled;

    public Targeting Targets { get; }
    public DamageStats Stats { get; } = new();

    /// <summary>The monster being fought, if any.</summary>
    public WorldObject? Target { get; private set; }
    public string LastTargetName { get; private set; } = "";
    /// <summary>The archer ran out of ammunition and has none to reload (a fletcher can look at this).</summary>
    public bool NeedArrows { get; private set; }

    /// <summary>A line for the page: what combat is doing.</summary>
    public string Status =>
        Equipping is { } e ? "Equipping " + e.Name
        : _modeWanted is { } m ? "Changing to " + m + " mode"
        : Target is { } thrownAt && _throw is { } thrown ? $"Throwing {thrown.ItemName} at {thrownAt.Name}"
        : Target is { } t ? (_cast is { } c ? $"Casting {c.Spell.Name} on {t.Name}" : $"{(_phase == Phase.Attacking ? "Attacking" : "Engaging")} {t.Name}")
        : NeedArrows ? "Out of arrows" : "No target";

    public override void LoadSettings(BotProfile profile)
    {
        base.LoadSettings(profile);
        Targets.MonstersChanged();
    }

    /// <summary>The spell lookup over the host's spell table (null without dats).</summary>
    public SpellCatalog? Catalog(BotContext ctx)
    {
        var table = ctx.Host.CombatSpellTable;
        if (!ReferenceEquals(table, _catalogTable))
        {
            _catalogTable = table;
            _catalog = table is null ? null : new SpellCatalog(table);
        }
        return _catalog;
    }

    // ------------------------------------------------------------------ engine

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        var host = ctx.Host;
        ctx.Engine.StateChanged += () => { if (!ctx.Engine.Running) _wrongTypeWarned.Clear(); };
        host.HealthUpdated += (guid, health) => OnHealth(guid, health);
        host.ObjectRemoved += OnRemoved;
        host.ObjectAdded += OnAdded;
        host.CombatNotice += OnNotice;
        host.AttackDone += OnAttackDone;
        host.UseDone += OnUseDone;
        host.Chat += OnChat;
    }

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Macro.Mode != MacroMode.Normal || ctx.Host.Player is null) return false;
        if (NeedArrows && ctx.Macro.CombatType == CombatType.Archer && ctx.Now >= _arrowRetryAt) return true;
        if (Target is { } t && CurrentTargetValid(ctx, t)) return true;
        if (_lostCritter is not null && Settings.FindLostCritters) return true;
        if (ctx.Now >= _nextScan)
        {
            _nextScan = ctx.Now + TimeSpan.FromSeconds(0.5);
            _scanFound = Targets.AnyTarget(ctx.Host.Objects, ctx.Host.Player, ctx.Now);
        }
        return _scanFound;
    }

    public override void Begin(BotContext ctx)
    {
        _phase = Phase.NextThink;
        _attackPushed = false;
        if (Target is not null) _secureUntil = ctx.Now + SecureTime;
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (!Enabled || ctx.Macro.Mode != MacroMode.Normal) { StopCombat(ctx, "not hunting"); return BotStatus.Done; }
        if (ctx.Host.Player is null) return BotStatus.Done;

        // Sub-states first: a weapon swap or stance change in progress.
        if (Equipping is not null) { RunEquip(ctx); return BotStatus.Running; }
        if (_modeWanted is not null) { RunModeChange(ctx); return BotStatus.Running; }

        bool archer = ctx.Macro.CombatType == CombatType.Archer;
        if (NeedArrows && archer && ctx.Now >= _arrowRetryAt)
        {
            Why(ctx, "out of arrows: reloading");
            if (ctx.Busy) return BotStatus.Running;
            return ReloadArrows(ctx) ? BotStatus.Running : BotStatus.Done;
        }

        if (Target is null && !GoCombat(ctx)) return BotStatus.Done;

        // A melee fight must not drag us away from the sticky point (CheckStickyRange).
        if (ctx.Macro.CombatType == CombatType.Melee && ctx.TryModule<Nav.StickNavModule>() is { } sticky && sticky.OutOfRange(ctx, (float)Settings.MeleeRadius))
        {
            StopCombat(ctx, "sticky range exceeded");
            return BotStatus.Done;
        }

        if (_cast is { Wand: > 0 } waiting && ctx.Now - waiting.SentAt >= CastTimeout)
        {
            _wandUnavailable[waiting.Wand] = ctx.Now.AddSeconds(30);
            _cast = null;
            _phase = Phase.NextThink;
            _secureUntil = ctx.Now + SecureTime;
            ctx.Log(this, "Debuff wand timed out. Trying another source.", BotLogLevel.Warning);
        }
        if (ctx.Now > _secureUntil)
        {
            StopCombat(ctx, "no progress");
            return BotStatus.Done;
        }

        if (_approaching && (ctx.Busy || ctx.Host.NavPlayerControlling || ctx.Host.NavTeleporting))
            StopCombatMovement(ctx);
        if (ctx.Busy) { Why(ctx, "waiting: busy"); return BotStatus.Running; }
        if (!ValidState(ctx)) { StopCombatMovement(ctx); Why(ctx, $"getting ready: stance {ctx.Host.BuffsCombatMode}, weapon or ammunition"); return BotStatus.Running; }

        RunState(ctx);
        return Target is not null || GoCombat(ctx) ? BotStatus.Running : BotStatus.Done;
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        StopCombatMovement(ctx);
        EndThrow(ctx);
        if (interrupted && _attackPushed && Targets.IsMelee) ctx.Host.CancelAttack();
        _attackPushed = false;
        _phase = Phase.NextThink;
        DropCast(ctx);
        Equipping = null;
        _modeWanted = null;
    }

    public override void Background(BotContext ctx)
    {
        LearnLevels(ctx);
        if (_jiggle != 0 && (!Settings.DoJiggle || ctx.Now >= _jiggleUntil || ctx.Host.NavPlayerControlling))
            StopCombatMovement(ctx);
        // Remember the ammunition in use, to reload with the same.
        if (ctx.Macro.CombatType == CombatType.Archer && WieldedAmmo(ctx) is { } ammo && !IsSpecialAmmo(ctx, ammo)) _lastAmmoName = ammo.Name;
    }

    // ------------------------------------------------------------------ target

    private string _why = "";
    private DateTime _whyAt;

    /// <summary>Logs why combat is holding back, when the reason changes (or every 5 s while it stays).</summary>
    private void Why(BotContext ctx, string why)
    {
        if (why == _why && ctx.Now - _whyAt < TimeSpan.FromSeconds(5)) return;
        _why = why;
        _whyAt = ctx.Now;
        ctx.Log(this, why);
    }

    /// <summary>EngageCombat: fight <paramref name="target"/> from now on.</summary>
    public void Engage(BotContext ctx, WorldObject target, string why = "")
    {
        LastTargetName = Target?.Name ?? target.Name;
        Target = target;
        _secureUntil = ctx.Now + SecureTime;
        _phase = Phase.NextThink;
        _attackPushed = false;
        _scanFound = true;
        EndThrow(ctx);
        _requireAttackWand = false;
        _debuffWand = 0;
        Targets.Info(target.Guid).LastHealthAt = ctx.Now;
        _nextHealthQuery = ctx.Now.AddSeconds(2);
        ctx.Host.QueryHealth(target.Guid); // so its health (and death) is reported to us
        ctx.Log(this, why.Length > 0 ? $"{why}: attacking {target.Name}" : $"Attacking {target.Name}", BotLogLevel.Action);
    }

    /// <summary>StopCombat: let the target go (the next tick looks for another).</summary>
    public void StopCombat(BotContext ctx, string why = "")
    {
        StopCombatMovement(ctx);
        if (why.Length > 0 && Target is { } was) ctx.Log(this, $"Leaving {was.Name}: {why}");
        if (Target is { } t) LastTargetName = t.Name;
        EndThrow(ctx);
        _debuffWand = 0;
        Target = null;
        _phase = Phase.NextThink;
        _attackPushed = false;
        DropCast(ctx);
        _nextScan = default;
    }

    /// <summary>
    /// Lets go of a cast still under way. The bolt that killed the target left before the cast's
    /// recovery was over, and the server refuses everything until then: the next attack, a heal
    /// or a corpse has to wait for its answer.
    /// </summary>
    private void DropCast(BotContext ctx)
    {
        if (_cast is not { } going) return;
        _cast = null;
        ctx.Release();
        Buffs.SpellQueue.For(ctx).WaitForCast(going.SentAt + CastTimeout);
    }

    /// <summary>GoCombat: find the best target (or a lost critter) and engage it.</summary>
    private bool GoCombat(BotContext ctx)
    {
        var objects = ctx.Host.Objects;
        var player = ctx.Host.Player;
        WorldObject? target = null;
        if (!Settings.SwitchIfBetterTarget && ctx.Host.ExprSelected is uint selected &&
            ctx.Host.Find(selected) is { } locked && Targets.IsValidTarget(locked, player?.Guid, ctx.Now, mustBeInList: true) &&
            Targets.CanBeReached(locked, player)) target = locked;
        target ??= Targets.FindBestTarget(objects, player, ctx.Now);
        if (target is null && Settings.Vuln && Targets.IsCaster)
            target = Targets.FindNonDebuffedTarget(objects, player, ctx.Now, Settings.VulnRange);
        if (target is null && _lostCritter is { } name && Settings.FindLostCritters)
        {
            target = FindLostCritter(objects, player, name, ctx.Now);
            _lostCritter = null;
            if (target is not null) Targets.Info(target.Guid).Dangerous = true;
        }
        if (target is null) { _scanFound = false; return false; }
        Engage(ctx, target);
        return true;
    }

    /// <summary>
    /// FindLostCritter: something is hitting us but no target was found (out of the list, out of
    /// the search range): go after the nearest monster of that name.
    /// </summary>
    private WorldObject? FindLostCritter(IEnumerable<WorldObject> objects, WorldObject? player, string name, DateTime now) =>
        objects.Where(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && Targets.IsValidTarget(o, player?.Guid, now, ignoreBlacklist: true))
            .OrderBy(o => Targets.DistanceTo(player, o))
            .FirstOrDefault(o => Targets.DistanceTo(player, o) is var d && d <= 60 && Targets.WithinRuleRange(o, d));

    private bool CurrentTargetValid(BotContext ctx, WorldObject target) =>
        ctx.Host.Find(target.Guid) is { } live
        && Targets.IsValidTarget(live, ctx.Host.PlayerGuid, ctx.Now, ignoreBlacklist: Targets.Known(target.Guid)?.Dangerous == true)
        && Targets.WithinRuleRange(live, Targets.DistanceTo(ctx.Host.Player, live));

    // ------------------------------------------------------------------ combat state (clsMacroCombat.RunState)

    private void RunState(BotContext ctx)
    {
        if (Target is not { } target) return;
        if (!CurrentTargetValid(ctx, target)) { StopCombat(ctx, "invalid target"); return; }

        WatchWeapons(ctx);
        if (_throw is not null) { RunThrow(ctx, target); return; }
        if (Ghost(ctx, target)) return;
        if (_jiggle != 0) return;
        if (_phase == Phase.NextThink && Approach(ctx, target)) return;

        if (Targets.IsMelee)
        {
            if (_phase == Phase.NextThink && ThrowDebuff(ctx, target)) return;
            if (_phase == Phase.NextThink || (_attackPushed && ctx.Now >= _attackCheckAt)) FireAttack(ctx, target);
        }
        else if (_cast is null)
        {
            // Caster: next spell once the last cast is answered ("pounding the spell").
            FireMageAttack(ctx, target);
        }
    }

    /// <summary>FireAttackKey: one melee or missile attack on the target.</summary>
    private void FireAttack(BotContext ctx, WorldObject target)
    {
        if (ctx.Now < _nextAttackAt) return;
        bool archer = ctx.Macro.CombatType == CombatType.Archer;
        if (!Targets.CanBeReached(target, ctx.Host.Player)) return; // the secure timer drops it if it stays away
        if (archer && OutOfAmmo(ctx)) { OnOutOfArrow(ctx); return; }

        float power = archer ? Settings.MissileAccuracy : MeleePower(ctx, target);
        if (Settings.UseRecklessness && ctx.Host.MagSkillTraining(50) is SkillTraining.Trained or SkillTraining.Specialized)
            power = Math.Clamp(power, .11f, .89f);
        ctx.Host.Attack(target.Guid, Settings.AttackHeight, Math.Clamp(power, 0f, 1f), archer);
        _attackCheckAt = ctx.Now + AttackRetry;
        _nextAttackAt = ctx.Now + TimeSpan.FromSeconds(0.5);
        _attackPushed = true;
        _phase = Phase.Attacking;
        if (archer) Targets.Info(target.Guid).Misses++;
    }

    /// <summary>
    /// FireMageAttack: yield, imperil, vuln and any extra debuffs first (as set and as the monster
    /// list allows), then — unless "no war" — a war or void spell of the right element and shape.
    /// </summary>
    private void FireMageAttack(BotContext ctx, WorldObject target)
    {
        var s = Settings;
        var catalog = Catalog(ctx);
        if (catalog is null) { WarnOnce(ctx, "nospells", "No spell table: the caster cannot choose spells.");  return; }
        var info = Targets.Info(target.Guid);
        var player = ctx.Host.Player;
        var now = ctx.Now;
        double longRange = Math.Max(s.VulnRange, s.MageRadius);
        DamageElement element = s.ForceDefaultDmg ? s.DefaultDamage : Targets.Element(target);
        bool Knows(uint id) => CanCast(ctx, catalog, id);

        // A wall hides it: only a debuff that is not a projectile gets there, and only if that is wanted.
        bool blocked = s.AllowDebuffFallback && !Targets.InSight(target);
        var debuff = NextDebuff(ctx, catalog, target, element, blocked ? DebuffSources.ThroughWalls : DebuffSources.All);

        if (debuff is { } db)
        {
            if (!Targets.CanBeReached(target, player, longRange, out _, throughWalls: blocked)) { StopCombat(ctx, "out of debuff range"); return; }
            if (db.Grenade != 0) { StartThrow(ctx, target, db, element); return; }
            _debuffWand = db.Wand;
            if (_debuffWand != 0 && !ValidState(ctx)) return;
            Cast(ctx, db.Spell, db.Kind, target, element, db.Family, db.Wand);
            _debuffWand = 0;
            return;
        }

        if (_debuffWand != 0)
        {
            _debuffWand = 0;
            if (!ValidState(ctx)) return;
        }

        // All debuffed: debuff the others first, or leave it if we never shoot.
        if (s.DebuffFirst && Targets.FindNonDebuffedTarget(ctx.Host.Objects, player, now, longRange, s.DebuffByPriority ? Targets.Priority(target) : null) is { } other && other.Guid != target.Guid)
        {
            Engage(ctx, other, "Debuffing first");
            return;
        }
        if (s.NoWar)
        {
            info.WarChecked = true;
            StopCombat(ctx, "no war");
            return;
        }

        if (!Targets.CanBeReached(target, player, s.MageRadius, out double distance)) { StopCombat(ctx, "out of range"); return; }

        // If it is vulned to some other element than its own, hit it with that.
        if (!s.ForceDefaultDmg && Targets.CountVulns(info, now) > 0 && !Targets.IsVulnedTo(info, element, now))
            foreach (var e in DamageElements.Physical)
                if (Targets.IsVulnedTo(info, e, now) && catalog.BestAttack(WarShape.Bolt, e, s.WarLevel, Knows) is not null)
                {
                    element = e;
                    break;
                }

        var spell = ChooseAttack(ctx, catalog, target, element, distance)
                    ?? ChooseAttack(ctx, catalog, target, s.DefaultDamage, distance);
        if (spell is null)
        {
            WarnOnce(ctx, "nowar" + element, $"No {s.School} attack spell known for {element} (level {s.WarLevel} or under).");
            ctx.Wait(TimeSpan.FromSeconds(5));
            return;
        }
        if (!s.SwitchWandToDebuff && !_requireAttackWand)
        {
            _requireAttackWand = true;
            if (!ValidState(ctx)) return;
        }
        Cast(ctx, spell, CastKind.War, target, element, null);
    }

    /// <summary>SetupWarSpellForDamage: a bolt, or an arc (far targets), streak or ring (when surrounded) if set and known.</summary>
    private SpellInfo? ChooseAttack(BotContext ctx, SpellCatalog catalog, WorldObject target, DamageElement element, double distance)
    {
        var s = Settings;
        var school = s.School == AttackSchool.Void ? MagicSchool.Void : MagicSchool.War;
        if (school == MagicSchool.Void) element = DamageElement.Nether;
        bool Knows(uint id) => CanCast(ctx, catalog, id);
        SpellInfo? Best(WarShape shape) => catalog.BestAttack(shape, element, s.WarLevel, Knows, school);

        var rule = Targets.Entry(target.Name);
        var spell = Best(WarShape.Bolt);
        if ((rule?.Streak ?? s.UseStreaks) && Best(WarShape.Streak) is { } streak && (spell is null || streak.Level >= spell.Level)) spell = streak;
        if (s.UseArcs && Best(WarShape.Arc) is { } arc)
            if (spell is null || ((s.PreferArcs || distance >= s.ArcRange) && arc.Level >= spell.Level) || arc.Level > spell.Level) spell = arc;
        if ((rule?.Ring ?? s.UseRings) && Best(WarShape.Ring) is { } ring && Targets.RingWorthIt(ctx.Host.Objects, ctx.Host.Player)) spell = ring;
        return spell;
    }

    private void Cast(BotContext ctx, SpellInfo spell, CastKind kind, WorldObject target, DamageElement element, string? family, uint wand = 0)
    {
        _cast = new PendingCast(spell, kind, target.Guid, element, family, ctx.Now) { Wand = wand };
        if (wand == 0) ctx.Host.Cast(spell.Id, spell.IsUntargeted ? null : target.Guid);
        else ctx.Host.UseWithTarget(wand, target.Guid);
        ctx.Wait(CastTimeout);
        _secureUntil = ctx.Now + CastTimeout + SecureTime;
        _phase = Phase.Attacking;
        Targets.Info(target.Guid).Misses++;
        if (kind != CastKind.War) ctx.Log(this, $"{spell.Name} on {target.Name}");
    }

    /// <summary>
    /// OnLastAttackComplete: an attack or cast finished. Count arrows, blacklist a target that is
    /// never reached, switch to a dangerous or better target, or go on with this one.
    /// </summary>
    private void OnLastAttackComplete(BotContext ctx)
    {
        _attackPushed = false;
        _secureUntil = ctx.Now + SecureTime;
        bool archer = ctx.Macro.CombatType == CombatType.Archer;
        if (archer) Stats.ArrowsUsed++;
        if (Target is not { } target) return;

        bool blacklisting = archer ? Settings.EnableArcherBlacklist : Targets.IsCaster && Settings.EnableBlacklist;
        if (blacklisting && Targets.Info(target.Guid) is var info && Targets.CheckBlacklist(info, ctx.Now))
        {
            ctx.Log(this, $"Blacklisted: {target.Name}" + (info.BlacklistCount > Targeting.BlacklistMaxCount ? " for 10 minutes" : ""), BotLogLevel.Warning);
            StopCombat(ctx, "blacklisted");
            return;
        }

        if (EngagingDangerousTarget(ctx, target) || EngagingBetterTarget(ctx, target)) return;
        _phase = Phase.NextThink;
    }

    private bool EngagingDangerousTarget(BotContext ctx, WorldObject target)
    {
        if (!Settings.DangerZone || ctx.Now >= _dangerUntil || ctx.Host.Player is not { } player) return false;
        if (Targets.DistanceTo(player, target) <= Settings.DangerZoneRadius) return false;
        if (Targets.FindBestTarget(ctx.Host.Objects, player, ctx.Now, Settings.DangerZoneRadius) is not { } close || close.Guid == target.Guid) return false;
        if (Targets.Priority(close) < Targets.Priority(target)) return false; // never leave a tougher one for what is nearer
        Engage(ctx, close, "Danger zone");
        return true;
    }

    private bool EngagingBetterTarget(BotContext ctx, WorldObject target)
    {
        if (!Settings.SwitchIfBetterTarget) return false;
        if (Targets.BetterTarget(ctx.Host.Objects, ctx.Host.Player, target, ctx.Now) is not { } better) return false;
        Engage(ctx, better, $"Better target available, switching from {target.Name}");
        return true;
    }

    private void WarnOnce(BotContext ctx, string key, string text)
    {
        if (_warned.Add(key)) ctx.Log(this, text, BotLogLevel.Warning);
    }

    // ------------------------------------------------------------------ "/lt" commands

    public IEnumerable<string> CommandHelp =>
    [
        "dot : damage statistics (dot on / off / reset)",
        "target : what combat is doing",
    ];

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        switch (verb.ToLowerInvariant())
        {
            case "dot":
                string arg = args.Count > 0 ? args[0].ToLowerInvariant() : "";
                if (arg is "on" or "off") { Settings.TrackDamage = arg == "on"; reply("Damage tracking " + arg); return true; }
                if (arg == "reset") { Stats.Reset(); reply("Damage statistics reset"); return true; }
                if (!Settings.TrackDamage) reply("Damage tracking is off (/lt dot on)");
                reply($"Kills {Stats.Kills}, arrows {Stats.ArrowsUsed}");
                foreach (var l in Stats.Given.OrderByDescending(l => l.Hits).Take(5))
                    reply($"To {l.Name}: {l.Hits} hits {l.Min}/{l.Average}/{l.Max}, {l.Crits} crits, {l.MissPercent}% missed");
                foreach (var l in Stats.Taken.OrderByDescending(l => l.Hits).Take(5))
                    reply($"From {l.Name}: {l.Hits} hits {l.Min}/{l.Average}/{l.Max}, {l.MissPercent}% evaded");
                return true;
            case "target":
                reply(Status);
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ events

    private void OnHealth(uint guid, float health)
    {
        if (Targets.Known(guid) is not { } info) return;
        info.Health = health;
        info.Ghost = false;
        info.UnconfirmedSpells = 0;
        info.LastHealthAt = _ctx?.Now;
        if (health <= 0 && Target?.Guid == guid && _ctx is { } ctx) StopCombat(ctx, "dead");
    }

    private void OnRemoved(uint guid)
    {
        if (Target?.Guid == guid && _ctx is { } ctx) StopCombat(ctx, "gone");
        Targets.Forget(guid);
        foreach (var key in _throwMisses.Keys.Where(k => k.Target == guid).ToList()) _throwMisses.Remove(key);
    }

    /// <summary>InitMonster: a new monster not on the list is added to it, if set to.</summary>
    private void OnAdded(WorldObject o)
    {
        if (!Settings.AutoAddMonster || _ctx is not { } ctx || o.Name.Length == 0) return;
        if (!Targeting.IsMonster(o, ctx.Host.PlayerGuid) || Targets.Entry(o.Name) is not null) return;
        Settings.Monsters.Add(new MonsterEntry { Name = o.Name, Element = Settings.DefaultDamage });
        Targets.MonstersChanged();
        MonsterListChanged?.Invoke();
        ctx.Log(this, $"New monster detected: {o.Name}, added to the monster list.");
    }

    /// <summary>The monster list changed by itself (a monster was auto-added).</summary>
    public event Action? MonsterListChanged;

    /// <summary>The monster list was changed from outside its page (a command).</summary>
    public void ListEdited()
    {
        Targets.MonstersChanged();
        MonsterListChanged?.Invoke();
    }

    private void OnNotice(CombatNotice n)
    {
        if (_ctx is not { } ctx) return;
        bool track = Settings.TrackDamage;
        bool onTarget = Target is { } t && t.Name.Equals(n.Name, StringComparison.OrdinalIgnoreCase);
        switch (n.Kind)
        {
            case CombatNoticeKind.YouHit:
                if (track) Stats.Gave(n.Name, (int)n.Damage, n.Critical);
                if (onTarget) Reached(ctx);
                break;
            case CombatNoticeKind.TheyEvaded:
                if (track) Stats.TheyEvaded(n.Name);
                if (onTarget && _throw is { SentAt: not null } thrown) thrown.Landed ??= false;
                if (onTarget) Reached(ctx);
                break;
            case CombatNoticeKind.YouWereHit:
                if (track) Stats.Took(n.Name, (int)n.Damage, n.Critical);
                if (Settings.DangerZone) _dangerUntil = ctx.Now + TimeSpan.FromSeconds(3);
                if (Target is null) _lostCritter = n.Name;
                break;
            case CombatNoticeKind.YouEvaded:
                if (track) Stats.YouEvaded(n.Name);
                if (Target is null) _lostCritter = n.Name;
                break;
            case CombatNoticeKind.YouKilled:
                Stats.Kills++;
                _lostCritter = null;
                if (Target is { } dead && n.Name.Contains(dead.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Targets.Info(dead.Guid).Health = 0;
                    StopCombat(ctx, "killed");
                }
                break;
            case CombatNoticeKind.YouDied:
                StopCombat(ctx, "died");
                _lostCritter = null;
                break;
        }
    }

    /// <summary>Our attack reached the target: it is not unreachable, and the fight is going on.</summary>
    private void Reached(BotContext ctx)
    {
        if (Target is not { } t) return;
        if (_cast is { Kind: CastKind.War } cast && cast.Target == t.Guid) cast.Resolved = true;
        Targets.Info(t.Guid).UnconfirmedSpells = 0;
        Targets.Info(t.Guid).Misses = 0;
        Targets.Info(t.Guid).WallHits = 0;
        _secureUntil = ctx.Now + SecureTime;
        _attackCheckAt = ctx.Now + AttackRetry;
    }

    /// <summary>OnMeleeAttackComplete: AttackDone for a melee or missile attack.</summary>
    private void OnAttackDone(uint error)
    {
        if (_ctx is not { } ctx || ThrowAttackDone(ctx) || !Targets.IsMelee) return;
        if (error == ErrAlreadyAttacking) { _attackPushed = false; return; } // the server is still swinging
        if (error == ErrTooTired) { ctx.Log(this, "Too fatigued to attack", BotLogLevel.Warning); StopCombat(ctx, "tired"); return; }
        if (error == ErrBusy) { _attackPushed = false; _phase = Phase.NextThink; return; }
        if (ctx.Engine.Current != this) { _attackPushed = false; return; }
        OnLastAttackComplete(ctx);
    }

    /// <summary>UseDone: the cast we sent is over (0) or failed (a WeenieError).</summary>
    private void OnUseDone(uint error)
    {
        if (_ctx is not { } ctx || _cast is not { } cast) return;
        _cast = null;
        ctx.Release();
        _phase = Phase.NextThink;
        _secureUntil = ctx.Now + SecureTime;
        if (cast.Wand != 0 && error != 0 && error is not (ErrBusy or ErrOutOfRange or ErrTargetMissing or ErrUnprepared))
            _wandUnavailable[cast.Wand] = ctx.Now.AddSeconds(30);
        if (cast.Wand == 0 && cast.Kind != CastKind.War && error == ErrNoComponents)
            _missingComponents[cast.Spell.Id] = ctx.Now.AddSeconds(30);
        switch (error)
        {
            case 0:
                if (cast.Kind == CastKind.War && !cast.Resolved && Targets.Known(cast.Target) is { } uncertain &&
                    uncertain.LastHealthAt <= cast.SentAt) uncertain.UnconfirmedSpells++;
                if (Settings.DoJiggle && Target is not null && !ctx.Host.NavAirborne &&
                    !ctx.Host.NavPlayerControlling && !ctx.Host.NavTeleporting && ctx.Engine.Current == this)
                {
                    _jiggle = _side;
                    _side = -_side;
                    _jiggleUntil = ctx.Now.AddMilliseconds(140);
                    ctx.Host.NavStrafe(_jiggle);
                }
                if (!cast.Resolved && cast.Kind != CastKind.War) Landed(ctx, cast); // no resist came: it took
                OnLastAttackComplete(ctx);
                break;
            case ErrOutOfRange:
            case ErrTargetMissing:
                StopCombat(ctx, "cast failed");
                break;
            case ErrNoComponents:
                var lacking = Buffs.SpellLimits.For(ctx.Host).Missing(cast.Spell);
                ctx.Log(this, $"Missing components for {cast.Spell.Name}" + (lacking.Count > 0 ? ": " + string.Join(", ", lacking) : ""), BotLogLevel.Warning);
                // When what is missing is known, the next choice is a spell that can be cast: no need to wait.
                ctx.Wait(TimeSpan.FromSeconds(lacking.Count > 0 ? 0.5 : 5));
                break;
            case ErrNoMana:
                ctx.Wait(TimeSpan.FromSeconds(2));
                break;
            case ErrUnprepared:
                _assumeModeUntil = default;
                ctx.Wait(TimeSpan.FromSeconds(0.5));
                break;
            case ErrBusy:
                ctx.Wait(TimeSpan.FromSeconds(0.5));
                break;
            case ErrFizzle:
            default:
                break;
        }
    }

    /// <summary>MageVulnLanded / MageImperilLanded / MageYieldLanded.</summary>
    private void Landed(BotContext ctx, PendingCast cast)
    {
        cast.Resolved = true;
        var info = Targets.Info(cast.Target);
        info.UnconfirmedSpells = 0;
        info.Misses = 0;
        Mark(ctx, info, cast.Kind, cast.Element, cast.Family);
    }

    [GeneratedRegex(@"^(?:Critical hit!\s*)?You \w+ (?<name>.+?) for (?<damage>\d+) points? with (?<spell>.+?)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex SpellDamage();

    private static bool IsGameText(ChatMessageType type) => type is ChatMessageType.System or ChatMessageType.Magic or ChatMessageType.Spellcasting
        or ChatMessageType.Combat or ChatMessageType.CombatSelf or ChatMessageType.CombatEnemy or ChatMessageType.Broadcast;

    /// <summary>Arrows in a row into the environment before a target is passed over.</summary>
    public const int WallHitsToSkip = 2;
    /// <summary>How long it is then passed over.</summary>
    public static readonly TimeSpan BehindWallTime = TimeSpan.FromSeconds(10);

    private void OnChat(ChatLine line)
    {
        if (_ctx is not { } ctx || !IsGameText(line.Type) || line.Sender.Length > 0) return;
        string text = line.Text.Trim();
        if (ThrowChat(ctx, text)) return;
        WeaponChat(ctx, text);

        if (text.Contains("out of ammunition", StringComparison.OrdinalIgnoreCase) || text.Contains("out of ammo", StringComparison.OrdinalIgnoreCase))
        {
            OnOutOfArrow(ctx);
            return;
        }

        // An arrow hit a wall: twice in a row and this monster can't be shot from here; another one can.
        if (text.StartsWith("Your missile attack hit the environment", StringComparison.OrdinalIgnoreCase) && Target is { } walled)
        {
            var info = Targets.Info(walled.Guid);
            if (++info.WallHits >= WallHitsToSkip)
            {
                info.WallHits = 0;
                info.BehindWallUntil = ctx.Now + BehindWallTime;
                ctx.Log(this, $"{walled.Name} is behind a wall: shooting another for {BehindWallTime.TotalSeconds:0} s", BotLogLevel.Warning);
                StopCombat(ctx, "a wall is in the way");
            }
            return;
        }

        if (SpellDamage().Match(text) is { Success: true } m)
        {
            // Our spell did damage: the target can be reached.
            string name = m.Groups["name"].Value;
            if (Settings.TrackDamage) Stats.Gave(name, int.Parse(m.Groups["damage"].Value), text.StartsWith("Critical", StringComparison.OrdinalIgnoreCase));
            if (Target is { } t && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) Reached(ctx);
            return;
        }

        if (_cast is not { } cast) return;
        if (text.Contains("resists your spell", StringComparison.OrdinalIgnoreCase))
        {
            // MageSpellGotResisted
            cast.Resolved = true;
            var info = Targets.Info(cast.Target);
            info.Misses = 0;
            info.UnconfirmedSpells = 0;
            if (cast.Kind == CastKind.Yield) info.YieldTriesLeft--;
            if (Settings.TrackDamage && ctx.Host.Find(cast.Target) is { } o) Stats.TheyEvaded(o.Name);
            return;
        }
        if (cast.Kind != CastKind.War && text.StartsWith("You cast " + cast.Spell.Name, StringComparison.OrdinalIgnoreCase))
            Landed(ctx, cast);
    }
}
