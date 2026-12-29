using AcClient.Core.World;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.Combat;

/// <summary>
/// What the macro remembers about one monster (LifeTank kept these as acObject user data:
/// B_ENABLED, B_CAN_BE_VULNED, INT_MISSCOUNT, INT_BLIST_TIME, Imperiled, Vulns, ...).
/// </summary>
public sealed class TargetInfo
{
    public TargetInfo(uint guid) => Guid = guid;

    public uint Guid { get; }
    public DateTime? ImperiledAt { get; set; }
    public DateTime? YieldedAt { get; set; }
    public int YieldTriesLeft { get; set; } = 3;
    public Dictionary<DamageElement, DateTime> Vulns { get; } = new();
    /// <summary>Extra debuff families cast on it, and when.</summary>
    public Dictionary<string, DateTime> Debuffs { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Attacks since the last one that reached it (INT_MISSCOUNT).</summary>
    public int Misses { get; set; }
    /// <summary>Arrows in a row that hit the environment (a wall in the way).</summary>
    public int WallHits { get; set; }
    /// <summary>Not to be shot at until then: a wall is in the way. Holds even for a monster attacking us.</summary>
    public DateTime BehindWallUntil { get; set; }
    public DateTime BlacklistedUntil { get; set; }
    public int BlacklistCount { get; set; }
    /// <summary>It attacked us: ignore the monster list and blacklist for it (B_DANGEROUS).</summary>
    public bool Dangerous { get; set; }
    /// <summary>All its debuffs are on and "no war" is set: leave it (B_WAR_CHECK).</summary>
    public bool WarChecked { get; set; }
    public DateTime? LastHealthAt { get; set; }
    public int UnconfirmedSpells { get; set; }
    public bool Ghost { get; set; }
    public float Health { get; set; } = 1f;
    public bool Dead => Health <= 0f;
}

/// <summary>
/// Target choice (LifeTank's MacroTarget.bas): which monsters may be attacked, which can be
/// reached, and which one is best — priority from the monster list, then vulned first, then
/// nearest.
/// </summary>
public sealed class Targeting
{
    public const int BlacklistMaxCount = 3;
    public static readonly TimeSpan BlacklistTime = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan LongBlacklistTime = TimeSpan.FromSeconds(600);

    private readonly Dictionary<uint, TargetInfo> _info = new();
    public const string DefaultName = "<DEFAULT>";
    private readonly Dictionary<string, MonsterEntry> _monsters = new(StringComparer.OrdinalIgnoreCase);
    private (string Name, MonsterEntry Rule)[] _prefixes = [];

    public Func<CombatSettings> Settings { get; init; } = () => new CombatSettings();
    public Func<CombatType> CombatType { get; init; } = () => Automation.CombatType.Melee;
    /// <summary>Where the player is now (the predicted position, which the server's lags behind); null: the player object's.</summary>
    public Func<Position?> PlayerPosition { get; init; } = () => null;
    /// <summary>Nothing solid between the player and the target (see <see cref="IBotHost.InSight"/>).</summary>
    public Func<WorldObject, bool> InSight { get; init; } = _ => true;
    /// <summary>A caster's reach, whatever the ranges set (see <see cref="CombatSettings.SpellRangeFudge"/>).</summary>
    public Func<double> SpellRange { get; init; } = () => double.MaxValue;

    public bool IsMelee => CombatType() is Automation.CombatType.Melee or Automation.CombatType.Archer;
    public bool IsCaster => CombatType() == Automation.CombatType.Caster;

    /// <summary>Rebuilds the name index after the monster list changed.</summary>
    public void MonstersChanged()
    {
        _monsters.Clear();
        foreach (var m in Settings().Monsters)
            if (!string.IsNullOrWhiteSpace(m.Name)) _monsters.TryAdd(m.Name.Trim(), m);
        _prefixes = _monsters.Where(p => p.Value.Prefix && !p.Key.Equals(DefaultName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Key.Length).Select(p => (p.Key, p.Value)).ToArray();
    }

    public MonsterEntry? ExactEntry(string name) => _monsters.GetValueOrDefault(name.Trim());

    public MonsterEntry? Entry(string name)
    {
        name = name.Trim();
        if (_monsters.TryGetValue(name, out var exact)) return exact;
        foreach (var prefix in _prefixes)
            if (name.StartsWith(prefix.Name, StringComparison.OrdinalIgnoreCase)) return prefix.Rule;
        return _monsters.GetValueOrDefault(DefaultName);
    }

    public TargetInfo Info(uint guid) => _info.TryGetValue(guid, out var i) ? i : _info[guid] = new TargetInfo(guid);
    public TargetInfo? Known(uint guid) => _info.GetValueOrDefault(guid);
    public void Forget(uint guid) => _info.Remove(guid);
    public void Clear() => _info.Clear();

    public int Priority(WorldObject o) => Entry(o.Name)?.Priority ?? 0;

    /// <summary>The element to hit it with: its monster list entry, or the default damage.</summary>
    public DamageElement Element(WorldObject o) => Entry(o.Name) is { UseDefaultDamage: false } m ? m.Element : Settings().DefaultDamage;

    public bool CanVuln(WorldObject o) => Entry(o.Name)?.Vuln ?? true;
    public bool CanImperil(WorldObject o) => Entry(o.Name)?.Imperil ?? true;
    public bool CanYield(WorldObject o) => Entry(o.Name)?.Yield ?? true;

    // ------------------------------------------------------------------ classification

    /// <summary>A monster: an attackable creature in the world that is not a player or someone's pet.</summary>
    public static bool IsMonster(WorldObject o, uint? self) =>
        o.Guid != self && o.IsCreature && !o.IsPlayer && o.IsInWorld && o.Details.PetOwner == 0
        && (o.DescriptionFlags & ObjectDescriptionFlags.Attackable) != 0;

    /// <summary>Whether the list lets us attack it (MonsterEnabled): AttackAny, or listed and enabled.</summary>
    public bool MonsterEnabled(WorldObject o) => Entry(o.Name) is not { NeverAttack: true }
        && (Settings().AttackAny || Entry(o.Name)?.Enabled == true);

    /// <summary>IsValidTarget: alive, a monster, not blacklisted, allowed by the list, not done with ("no war").</summary>
    public bool IsValidTarget(WorldObject? o, uint? self, DateTime now, bool mustBeInList = false, bool ignoreBlacklist = false)
    {
        if (o is null || !IsMonster(o, self) || Entry(o.Name) is { NeverAttack: true }) return false;
        var info = Known(o.Guid);
        if (info is { Dead: true } or { Ghost: true }) return false;
        bool dangerous = info?.Dangerous == true;
        if (!ignoreBlacklist && !dangerous && info is not null && info.BlacklistedUntil > now) return false;
        if (info is not null && info.BehindWallUntil > now) return false;
        if (mustBeInList && !dangerous && !MonsterEnabled(o)) return false;
        if (Settings().NoWar && info?.WarChecked == true) return false;
        return true;
    }

    /// <summary>The search radius for the current combat type (TargetCanBeReached's default).</summary>
    public double AttackRange() => CombatType() switch
    {
        Automation.CombatType.Archer => Settings().ArcherRadius,
        Automation.CombatType.Melee => Settings().MeleeRadius,
        _ => Settings().MageRadius,
    };

    /// <summary>The scanner's radius: the attack range, or the vuln range for a caster who vulns from further.</summary>
    public double ScanRange()
    {
        double r = AttackRange();
        if (IsCaster && Settings().Vuln) r = Math.Max(r, Settings().VulnRange);
        return r;
    }

    public static double Distance(WorldObject a, WorldObject b) =>
        a.Position is { } pa && b.Position is { } pb ? System.Numerics.Vector3.Distance(pa.Global, pb.Global) : double.MaxValue;

    /// <summary>Metres from the player (at its predicted position when known) to <paramref name="target"/>.</summary>
    public double DistanceTo(WorldObject? player, WorldObject target) =>
        (PlayerPosition() ?? player?.Position) is { } p && target.Position is { } t ? System.Numerics.Vector3.Distance(p.Global, t.Global) : double.MaxValue;

    public bool WithinRuleRange(WorldObject target, double distance) =>
        distance >= Settings().AttackMinimumDistance && (Entry(target.Name) is not { Range: > 0 } rule || distance <= rule.Range);

    /// <summary>TargetCanBeReached: within <paramref name="range"/> (default: the attack range) and, if asked, on the same ground.</summary>
    public bool CanBeReached(WorldObject target, WorldObject? player, double range, out double distance, bool throughWalls = false)
    {
        distance = DistanceTo(player, target);
        if (range < 0) range = AttackRange();
        if (IsCaster) range = Math.Min(range, SpellRange());
        if (distance > range || !WithinRuleRange(target, distance)) return false;
        if (!throughWalls && !InSight(target)) return false; // seen through a wall: an arrow would hit the wall
        if (Settings().AttackGroundOnly && (PlayerPosition() ?? player?.Position) is { } pp && target.Position is { } tp && Math.Abs(tp.Global.Z - pp.Global.Z) > 1)
            return false;
        return true;
    }

    public bool CanBeReached(WorldObject target, WorldObject? player, double range = -1) => CanBeReached(target, player, range, out _);

    /// <summary>Vulned (or imperiled, for melee) — "AttackVulnedMobsFirst" prefers these.</summary>
    public bool IsVulned(uint guid, DateTime now)
    {
        if (Known(guid) is not { } info) return false;
        return CountVulns(info, now) > 0 || (IsMelee && Active(info.ImperiledAt, now));
    }

    private double DebuffLifetime => Math.Max(1, Settings().DebuffSeconds - Settings().DebuffPrecastSeconds);

    public bool Active(DateTime? castAt, DateTime now) => castAt is { } t && (now - t).TotalSeconds < DebuffLifetime;

    public int CountVulns(TargetInfo info, DateTime now) => info.Vulns.Values.Count(t => (now - t).TotalSeconds < DebuffLifetime);

    public bool IsVulnedTo(TargetInfo info, DamageElement e, DateTime now) =>
        info.Vulns.TryGetValue(e, out var t) && (now - t).TotalSeconds < DebuffLifetime;

    /// <summary>TargetDebuffed: every debuff we are set to cast and it may receive is on it.</summary>
    public bool IsDebuffed(WorldObject o, DateTime now)
    {
        var s = Settings();
        var info = Known(o.Guid);
        if (s.Imperil && CanImperil(o) && !Active(info?.ImperiledAt, now)) return false;
        if (s.Vuln && CanVuln(o) && (info is null || CountVulns(info, now) == 0)) return false;
        if (s.Yield && CanYield(o) && !Active(info?.YieldedAt, now)) return false;
        return true;
    }

    // ------------------------------------------------------------------ choice

    /// <summary>
    /// FindTargetInCol: the best valid target within <paramref name="radius"/> (-1: the attack
    /// range). Higher priority wins; with <paramref name="priorityToVulned"/> a vulned monster
    /// beats any that isn't; ties go to the nearest.
    /// </summary>
    public WorldObject? FindTarget(IEnumerable<WorldObject> objects, WorldObject? player, DateTime now, double radius = -1,
        bool mustBeInList = false, bool danger = false, bool priorityToVulned = false, bool nonDebuffedOnly = false, int? requiredPriority = null)
    {
        uint? self = player?.Guid;
        WorldObject? best = null;
        int bestPriority = 0;
        double bestRange = double.MaxValue;
        bool bestVulned = false;

        foreach (var o in objects)
        {
            if (!IsValidTarget(o, self, now, mustBeInList, danger)) continue;
            if (requiredPriority.HasValue && Priority(o) != requiredPriority.Value) continue;
            if (nonDebuffedOnly && IsDebuffed(o, now)) continue;

            bool vulned = priorityToVulned && IsVulned(o.Guid, now);
            // The first vulned one beats a best target that isn't, whatever their priorities.
            bool skipCompare = vulned && !bestVulned && best is not null;
            int priority = Priority(o);

            if (best is not null)
            {
                if (bestVulned && !vulned) continue;
                if (!skipCompare && priority < bestPriority) continue;
            }
            if (!CanBeReached(o, player, radius, out double range)) continue;
            if (best is not null && !skipCompare && priority == bestPriority && !Prefer(o, range, best, bestRange, player)) continue;

            best = o;
            bestRange = range;
            bestPriority = priority;
            bestVulned = vulned;
        }
        if (best is not null && danger) Info(best.Guid).Dangerous = true;
        return best;
    }

    private bool Prefer(WorldObject candidate, double range, WorldObject best, double bestRange, WorldObject? player)
    {
        var s = Settings();
        if (s.TargetSelectMethod == 1 ||
            (s.TargetSelectMethod == 3 && Math.Max(range, bestRange) > s.TargetSelectAngleRange) ||
            (PlayerPosition() ?? player?.Position) is not { } p ||
            candidate.Position is not { } a || best.Position is not { } b)
            return range <= bestRange;
        double turn = Math.Abs(Nav.NavGeometry.TurnBetween(p.Heading, Nav.NavGeometry.HeadingTo(p, a)));
        double previous = Math.Abs(Nav.NavGeometry.TurnBetween(p.Heading, Nav.NavGeometry.HeadingTo(p, b)));
        return turn < previous || (turn == previous && range <= bestRange);
    }

    /// <summary>FindBestTarget: non-debuffed first for a "debuff all first" caster, then the best target.</summary>
    public WorldObject? FindBestTarget(IEnumerable<WorldObject> objects, WorldObject? player, DateTime now, double radius = -1)
    {
        var list = objects as IReadOnlyCollection<WorldObject> ?? objects.ToList();
        var s = Settings();
        var best = FindTarget(list, player, now, radius, mustBeInList: !s.AttackAny,
            priorityToVulned: s.AttackVulnedFirst && !(s.DebuffFirst && s.DebuffByPriority));
        if (best is null || !s.DebuffFirst || !IsCaster) return best;
        return FindNonDebuffedTarget(list, player, now, radius, s.DebuffByPriority ? Priority(best) : null) ?? best;
    }

    public WorldObject? FindNonDebuffedTarget(IEnumerable<WorldObject> objects, WorldObject? player, DateTime now, double radius = -1, int? priority = null) =>
        FindTarget(objects, player, now, radius, mustBeInList: !Settings().AttackAny, nonDebuffedOnly: true, requiredPriority: priority);

    /// <summary>TargetScanner: is any valid target within the scan range?</summary>
    public bool AnyTarget(IEnumerable<WorldObject> objects, WorldObject? player, DateTime now)
    {
        double range = ScanRange();
        return objects.Any(o => IsValidTarget(o, player?.Guid, now, mustBeInList: true) && CanBeReached(o, player, range));
    }

    /// <summary>
    /// BetterTargetAvailable: a target of higher priority than <paramref name="current"/>, or of
    /// the same priority that is vulned while the current one is not.
    /// </summary>
    public WorldObject? BetterTarget(IEnumerable<WorldObject> objects, WorldObject? player, WorldObject current, DateTime now)
    {
        if (FindBestTarget(objects, player, now) is not { } other || other.Guid == current.Guid) return null;
        int p = Priority(other), cp = Priority(current);
        if (p > cp) return other;
        if (p == cp && !IsVulned(current.Guid, now) && IsVulned(other.Guid, now)) return other;
        return null;
    }

    /// <summary>FindRingSpellTarget: more than <see cref="CombatSettings.RingNum"/> monsters within the ring range.</summary>
    public bool RingWorthIt(IEnumerable<WorldObject> objects, WorldObject? player)
    {
        var s = Settings();
        int count = 0;
        foreach (var o in objects)
        {
            if (!IsMonster(o, player?.Guid) || Known(o.Guid) is { Dead: true }) continue;
            if (DistanceTo(player, o) > s.RingRange) continue;
            if (Entry(o.Name) is { NeverAttack: true } or { Ring: false }) return false;
            if (CanBeReached(o, player, s.RingRange)) count++;
        }
        return count > s.RingNum;
    }

    /// <summary>
    /// After an attack, OnLastAttackComplete's blacklist check: too many attacks that never
    /// reached it, and it is set aside for 30 seconds (10 minutes after three times).
    /// </summary>
    public bool CheckBlacklist(TargetInfo info, DateTime now)
    {
        if (info.Misses < Settings().BlacklistMonsterAttemptCount) return false;
        info.Misses = 0;
        info.BlacklistCount++;
        info.BlacklistedUntil = now + (info.BlacklistCount > BlacklistMaxCount ? LongBlacklistTime : TimeSpan.FromSeconds(Settings().BlacklistMonsterTimeoutSeconds));
        return true;
    }
}
