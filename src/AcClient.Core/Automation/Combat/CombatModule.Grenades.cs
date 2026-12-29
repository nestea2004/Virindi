using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Combat;

/// <summary>
/// Debuffing with thrown phials. A phial is a thrown weapon whose hit casts its spell, so one is wielded in the
/// missile weapon's place, thrown with one missile attack, and the usual weapon or wand comes back out.
/// The debuff counts only when the game says it landed: a throw that misses, is resisted or is never answered is
/// tried a few times, then that debuff is left to other sources for a while.
/// </summary>
public sealed partial class CombatModule
{
    /// <summary>Time to get the phial in hand and take the stance.</summary>
    public static readonly TimeSpan ThrowPrepare = TimeSpan.FromSeconds(12);
    /// <summary>How long a throw may go unanswered.</summary>
    public static readonly TimeSpan ThrowTimeout = TimeSpan.FromSeconds(6);
    /// <summary>How long after the throw is over its hit may still be reported (the phial is in the air).</summary>
    public static readonly TimeSpan ThrowFlight = TimeSpan.FromSeconds(1.5);
    /// <summary>Throws at one monster without the debuff landing before it is left to other sources.</summary>
    public const int ThrowTries = 3;
    public static readonly TimeSpan ThrowRest = TimeSpan.FromSeconds(60);

    private sealed record Throw(uint Item, string ItemName, SpellInfoRef Spell, CastKind Kind, uint Target, DamageElement Element, string Family, DateTime PrepareUntil)
    {
        public DateTime? SentAt { get; set; }
        public DateTime? DoneAt { get; set; }
        /// <summary>Null until the game says: it landed, or it did not.</summary>
        public bool? Landed { get; set; }
    }

    /// <summary>The parts of a spell a throw needs.</summary>
    private readonly record struct SpellInfoRef(uint Id, string Name);

    private Throw? _throw;
    private DateTime _throwOverAt;
    private readonly Dictionary<uint, DateTime> _grenadeUnavailable = [];
    private readonly Dictionary<(uint Target, string Family), (int Tries, DateTime Until)> _throwMisses = [];

    private GameInfoDb _db = GameInfoDb.Empty;
    private string? _dbFolder;

    /// <summary>VirindiTank's game database, read once from the user's folder when a setting first needs it.</summary>
    private GameInfoDb Database(BotContext ctx)
    {
        string folder = ctx.TryModule<MetaModule>()?.Settings.Folder ?? new MetaSettings().Folder;
        if (folder == _dbFolder) return _db;
        _dbFolder = folder;
        _db = GameInfoDb.Load(folder);
        if (_db.Error is { } error) ctx.Log(this, "Phials and special ammunition are off. " + error, BotLogLevel.Warning);
        return _db;
    }

    /// <summary>The phial being readied or thrown, if any.</summary>
    public string? Throwing => _throw?.ItemName;

    /// <summary>A phial must not be taken for the player's own bow or thrown weapon.</summary>
    private bool IsGrenade(BotContext ctx, WorldObject o) => Settings.UseGrenades && Database(ctx).Grenades.ContainsKey(o.Name);

    private static bool MeetsWield(BotContext ctx, int type, int stat, int value)
    {
        if (value <= 0) return true;
        // 1: the buffed skill; 2: the base skill. Anything else can't be checked here, so it isn't risked.
        return type is 1 or 2 && ctx.Host.VTankLootCharacter?.Skill(stat, buffed: type == 1) is int have && have >= value;
    }

    /// <summary>The phials that could put one of <paramref name="spells"/> on the target now.</summary>
    private IEnumerable<DebuffChoice> GrenadeChoices(BotContext ctx, IReadOnlyList<Dat.Spells.SpellInfo> spells, string family, CastKind kind, int level, WorldObject target)
    {
        if (!Settings.UseGrenades || Database(ctx).Grenades is not { Count: > 0 } known) yield break;
        if (_throwMisses.TryGetValue((target.Guid, family), out var missed) && missed.Until > ctx.Now) yield break;
        if (!Targets.CanBeReached(target, ctx.Host.Player, Settings.GrenadeRange)) yield break; // thrown: a wall stops it
        foreach (var item in ctx.Host.CombatCarried)
        {
            if (!known.TryGetValue(item.Name, out var g) || (item.Details.ValidLocations & EquipMask.MissileWeapon) == 0) continue;
            if (!CanTry(ctx, item) || _grenadeUnavailable.GetValueOrDefault(item.Guid) > ctx.Now || !MeetsWield(ctx, g.WieldType, g.WieldStat, g.WieldValue)) continue;
            if (spells.FirstOrDefault(s => s.Id == g.Spell && !s.IsBeneficial && s.IsWithin(level)) is { } spell)
                yield return new DebuffChoice(spell, kind, family, 0, g.Spellcraft) { Grenade = item.Guid };
        }
    }

    /// <summary>For a fighter or archer: throw a phial for the next debuff the target lacks. False when there is none to throw.</summary>
    private bool ThrowDebuff(BotContext ctx, WorldObject target)
    {
        if (!Settings.UseGrenades || Catalog(ctx) is not { } catalog) return false;
        var element = Settings.ForceDefaultDmg ? Settings.DefaultDamage : Targets.Element(target);
        if (NextDebuff(ctx, catalog, target, element, DebuffSources.Grenades) is not { } debuff) return false;
        StartThrow(ctx, target, debuff, element);
        return true;
    }

    private void StartThrow(BotContext ctx, WorldObject target, DebuffChoice debuff, DamageElement element)
    {
        if (Owned(ctx, debuff.Grenade) is not { } item) return;
        if (_attackPushed) { ctx.Host.CancelAttack(); _attackPushed = false; }
        _debuffWand = 0;
        _throw = new Throw(item.Guid, item.Name, new(debuff.Spell.Id, debuff.Spell.Name), debuff.Kind, target.Guid, element, debuff.Family, ctx.Now + ThrowPrepare);
        _assumeModeUntil = default; // the stance must really change: the server ignores a throw in another one
        _secureUntil = _throw.PrepareUntil + SecureTime;
        ctx.Log(this, $"{item.Name} at {target.Name}");
        ValidState(ctx);
    }

    /// <summary>The hands and stance for the throw under way; null when there is none (or it was given up).</summary>
    private bool? ThrowReady(BotContext ctx)
    {
        if (_throw is not { SentAt: null } t) return _throw is null ? null : true;
        if (Owned(ctx, t.Item) is not { } item || !CanTry(ctx, item) || ctx.Now > t.PrepareUntil)
        {
            _grenadeUnavailable[t.Item] = ctx.Now + ThrowRest;
            ctx.Log(this, $"Couldn't ready {t.ItemName}. Trying another source.", BotLogLevel.Warning);
            EndThrow(ctx);
            return null;
        }
        if (!IsWielded(ctx, item)) { RequestEquip(ctx, item); return false; }
        return StanceOk(ctx, CombatMode.Missile);
    }

    /// <summary>Throws, then waits for the game to say what came of it.</summary>
    private void RunThrow(BotContext ctx, WorldObject target)
    {
        if (_throw is not { } t) return;
        if (t.Target != target.Guid) { EndThrow(ctx); return; }
        if (t.SentAt is not { } sent)
        {
            if (!Targets.CanBeReached(target, ctx.Host.Player, Settings.GrenadeRange)) { EndThrow(ctx); return; } // it moved off: choose again
            t.SentAt = ctx.Now;
            _secureUntil = ctx.Now + ThrowTimeout + SecureTime;
            ctx.Host.Attack(target.Guid, Settings.AttackHeight, Math.Clamp(Settings.MissileAccuracy, 0f, 1f), true);
            return;
        }
        bool over = t.DoneAt is { } done && (t.Landed is not null || ctx.Now - done >= ThrowFlight);
        if (!over && ctx.Now - sent < ThrowTimeout) return;

        if (t.Landed != true)
        {
            var key = (t.Target, t.Family);
            int tries = _throwMisses.GetValueOrDefault(key).Tries + 1;
            bool rest = tries >= ThrowTries;
            _throwMisses[key] = rest ? (0, ctx.Now + ThrowRest) : (tries, default);
            if (rest) ctx.Log(this, $"{t.Spell.Name} didn't take in {tries} throws. Leaving it to other sources for {ThrowRest.TotalSeconds:0} s.", BotLogLevel.Warning);
            if (t.DoneAt is null) _grenadeUnavailable[t.Item] = ctx.Now + ThrowRest; // no answer at all
        }
        else _throwMisses.Remove((t.Target, t.Family));
        EndThrow(ctx);
        // Another phial for this monster goes straight after, without the wand or weapon in between.
        if (Catalog(ctx) is { } catalog && CurrentTargetValid(ctx, target) &&
            NextDebuff(ctx, catalog, target, t.Element, Targets.IsCaster ? DebuffSources.All : DebuffSources.Grenades) is { Grenade: not 0 } next)
            StartThrow(ctx, target, next, t.Element);
    }

    /// <summary>Stops the throw. The server would go on throwing by itself (auto-repeat attacks), so a sent one is cancelled.</summary>
    private void EndThrow(BotContext ctx)
    {
        if (_throw is not { } t) return;
        _throw = null;
        if (t.SentAt is not null) { ctx.Host.CancelAttack(); _throwOverAt = ctx.Now; }
        _assumeModeUntil = default;
        _phase = Phase.NextThink;
        _secureUntil = ctx.Now + SecureTime;
    }

    /// <summary>AttackDone while a phial is thrown, or the answer to cancelling it: not one of our weapon's attacks.</summary>
    private bool ThrowAttackDone(BotContext ctx)
    {
        if (_throw is { SentAt: not null } t) { t.DoneAt ??= ctx.Now; return true; }
        return _throw is not null || (!_attackPushed && ctx.Now - _throwOverAt < TimeSpan.FromSeconds(1));
    }

    /// <summary>A chat line about the throw under way. True when it was one.</summary>
    private bool ThrowChat(BotContext ctx, string text)
    {
        if (_throw is not { SentAt: not null } t || ctx.Host.Find(t.Target) is not { } target) return false;
        if (text.Contains("out of ammunition", StringComparison.OrdinalIgnoreCase)) return true; // the last phial, not the arrows
        if (text.StartsWith("Your missile attack hit the environment", StringComparison.OrdinalIgnoreCase))
        {
            t.Landed ??= false;
            return true;
        }
        if (text.StartsWith(target.Name + " resists your spell", StringComparison.OrdinalIgnoreCase))
        {
            if (t.Landed is null && t.Kind == CastKind.Yield) Targets.Info(t.Target).YieldTriesLeft--;
            t.Landed ??= false;
            return true;
        }
        if (!IsLanding(text, t.ItemName, t.Spell.Name, target.Name, allowYou: true)) return false;
        t.Landed = true;
        Mark(ctx, Targets.Info(t.Target), t.Kind, t.Element, t.Family);
        return true;
    }

    /// <summary>
    /// "Iron Phial of Imperil cast Imperil Other I on Drudge, refreshing Imperil Other I": <paramref name="source"/>'s
    /// spell took on a monster of that name ("You cast ..." too, if allowed). "But it is surpassed by" counts: a
    /// stronger one is already on it.
    /// </summary>
    internal static bool IsLanding(string text, string source, string spell, string target, bool allowYou)
    {
        const StringComparison Any = StringComparison.OrdinalIgnoreCase;
        if (text.StartsWith("The ", Any) && !source.StartsWith("The ", Any)) text = text[4..];
        string rest;
        if (allowYou && text.StartsWith("You ", Any)) rest = text[4..];
        else if (source.Length > 0 && text.StartsWith(source + " ", Any)) rest = text[(source.Length + 1)..];
        else return false;
        foreach (string verb in new[] { "cast ", "casts " })
        {
            string said = verb + spell + " on " + target;
            if (!rest.StartsWith(said, Any)) continue;
            string end = rest[said.Length..].TrimEnd('.', '!');
            return end.Length == 0 || end.StartsWith(", ");
        }
        return false;
    }

    // ------------------------------------------------------------------ weapons that debuff by themselves

    private DateTime _nextProcCheck;

    /// <summary>Asks for the held weapon's appraisal, which says what it casts when it hits.</summary>
    private void WatchWeapons(BotContext ctx)
    {
        if (!Settings.TrackWeaponDebuffs || ctx.Now < _nextProcCheck) return;
        _nextProcCheck = ctx.Now.AddSeconds(1);
        foreach (var item in HeldWeapons(ctx))
        {
            if (ctx.Host.BuffsAppraisal(item.Guid) is not null || _askedForCraft.GetValueOrDefault(item.Guid) > ctx.Now) continue;
            _askedForCraft[item.Guid] = ctx.Now.AddSeconds(30);
            ctx.Host.Appraise(item.Guid);
        }
    }

    private static IEnumerable<WorldObject> HeldWeapons(BotContext ctx) => Equipped(ctx).Select(e => e.Item).DistinctBy(o => o.Guid);

    /// <summary>
    /// The held weapon's own debuff landed on the target ("Cast on strike"): it counts as cast, unless it is weaker
    /// than what would be cast. The weapon's spell is only ever noticed here, never cast.
    /// </summary>
    private void WeaponChat(BotContext ctx, string text)
    {
        if (!Settings.TrackWeaponDebuffs || Target is not { } target || Catalog(ctx) is not { } catalog) return;
        foreach (var item in HeldWeapons(ctx))
        {
            if (ctx.Host.BuffsAppraisal(item.Guid)?.DataId(World.Appraisal.Prop.Did.ProcSpell) is not uint id || catalog.Get(id) is not { IsBeneficial: false } spell) continue;
            // "You cast ..." is our own spell when one of that name is on its way.
            if (!IsLanding(text, item.Name, spell.Name, target.Name, allowYou: _cast?.Spell.Name != spell.Name)) continue;
            // The line names the monster, not which one. A two-handed swing hits several: with a namesake beside it, it can't be told.
            if (SlotFor(item) == EquipMask.TwoHanded && ctx.Host.Objects.Any(o => o.Guid != target.Guid && o.Name == target.Name &&
                    Targeting.IsMonster(o, ctx.Host.PlayerGuid) && Targets.DistanceTo(ctx.Host.Player, o) <= CleaveReach)) return;
            if (KindOf(catalog, spell) is not { } what) return;
            var sources = Targets.IsCaster ? DebuffSources.All : DebuffSources.Grenades;
            bool surpassed = text.Contains("surpassed by", StringComparison.OrdinalIgnoreCase);
            if (!surpassed && Family(ctx, catalog, what.Family, what.Kind, Settings.VulnLevel, target, sources, quiet: true) is { } own && own.Spell.Level > spell.Level) return;
            Mark(ctx, Targets.Info(target.Guid), what.Kind, what.Element, what.Family);
            ctx.Log(this, $"{item.Name} put {spell.Name} on {target.Name}");
            return;
        }
    }

    private const double CleaveReach = 8;

    /// <summary>Which of the debuffs we keep track of a spell is; null when none.</summary>
    private (CastKind Kind, DamageElement Element, string Family)? KindOf(SpellCatalog catalog, Dat.Spells.SpellInfo spell)
    {
        bool In(string family) => catalog.Family(family).Any(s => s.Id == spell.Id);
        if (In("Imperil Other")) return (CastKind.Imperil, default, "Imperil Other");
        if (In("Magic Yield Other")) return (CastKind.Yield, default, "Magic Yield Other");
        foreach (var e in Enum.GetValues<DamageElement>())
            if (In(DamageElements.VulnFamily(e))) return (CastKind.Vuln, e, DamageElements.VulnFamily(e));
        foreach (string family in Settings.ExtraDebuffs.Select(f => f.Trim()).Where(f => f.Length > 0))
            if (In(family)) return (CastKind.Debuff, default, family);
        return null;
    }

    private static void Mark(BotContext ctx, TargetInfo info, CastKind kind, DamageElement element, string? family)
    {
        switch (kind)
        {
            case CastKind.Vuln: info.Vulns[element] = ctx.Now; break;
            case CastKind.Imperil: info.ImperiledAt = ctx.Now; break;
            case CastKind.Yield: info.YieldedAt = ctx.Now; break;
            case CastKind.Debuff when family is { } f: info.Debuffs[f.Trim()] = ctx.Now; break;
        }
    }

    // ------------------------------------------------------------------ special ammunition

    private (DateTime Until, DamageElement Element, string? Name) _special;

    /// <summary>
    /// With <see cref="CombatSettings.UseSpecialAmmo"/>: the best carried special ammunition of the target's element
    /// for the bow in hand, unless the arrows set are of that element and better. Null: the usual arrows.
    /// </summary>
    private string? SpecialAmmo()
    {
        if (Settings.UseSpecialAmmo == 0 || _ctx is not { } ctx || Target is not { } target || ctx.Macro.CombatType != CombatType.Archer) return null;
        var element = Targets.Element(target);
        if (_special.Until > ctx.Now && _special.Element == element) return _special.Name;
        string? found = Find();
        _special = (ctx.Now.AddSeconds(2), element, found);
        return found;

        string? Find()
        {
            if (WieldedAt(ctx, EquipMask.MissileWeapon) is not { } bow || bow.Details.AmmoType == 0) return null;
            var known = Database(ctx).Ammo;
            var best = ctx.Host.CombatCarried
                .Where(o => o.Details.AmmoType == bow.Details.AmmoType && o.Guid != bow.Guid && (IsWielded(ctx, o) || CanTry(ctx, o)))
                .Select(o => known.GetValueOrDefault(o.Name))
                .Where(a => a is not null && (a.Special & Settings.UseSpecialAmmo) != 0 && GameInfoDb.ElementOf(a.Element) == element &&
                            MeetsWield(ctx, 2, MissileWeapons, a.Skill) && MeetsWield(ctx, 2, a.Skill2, a.Skill2Value))
                .MaxBy(a => a!.Quality);
            if (best is null) return null;
            string usual = UsualArrows();
            return known.GetValueOrDefault(usual) is { } set && set.Quality >= best.Quality && GameInfoDb.ElementOf(set.Element) is { } e && e == element &&
                   ctx.Host.CombatCarried.Any(o => o.Name.Equals(usual, StringComparison.OrdinalIgnoreCase)) ? null : best.Name;
        }
    }

    /// <summary>Special ammunition is swapped in for a target; it is not the player's usual kind.</summary>
    private bool IsSpecialAmmo(BotContext ctx, WorldObject o) =>
        Settings.UseSpecialAmmo != 0 && Database(ctx).Ammo.GetValueOrDefault(o.Name) is { Special: not 0 };

    private const int MissileWeapons = 47;

    // ------------------------------------------------------------------ spell range

    private (DateTime Until, double Range) _spellRange;

    /// <summary>
    /// With <see cref="CombatSettings.SpellRangeFudge"/> set: how far the shortest of the spells to be cast reaches at
    /// the character's skill, less that margin. Otherwise unlimited (the ranges set decide).
    /// </summary>
    private double SpellRange()
    {
        if (Settings.SpellRangeFudge is not double fudge || _ctx is not { } ctx || Catalog(ctx) is not { } catalog) return double.MaxValue;
        if (_spellRange.Until > ctx.Now) return _spellRange.Range;
        var s = Settings;
        bool Knows(uint id) => CanCast(ctx, catalog, id);
        var spells = new List<Dat.Spells.SpellInfo?>();
        if (!s.NoWar) spells.Add(catalog.BestAttack(WarShape.Bolt, s.School == AttackSchool.Void ? DamageElement.Nether : s.DefaultDamage, s.WarLevel, Knows,
            s.School == AttackSchool.Void ? Dat.Spells.MagicSchool.Void : Dat.Spells.MagicSchool.War));
        if (s.Imperil) spells.Add(catalog.BestFamily("Imperil Other", s.VulnLevel, Knows));
        if (s.Vuln) spells.Add(catalog.BestFamily(DamageElements.VulnFamily(s.DefaultDamage), s.VulnLevel, Knows));
        if (s.Yield) spells.Add(catalog.BestFamily("Magic Yield Other", s.VulnLevel, Knows));
        double range = double.MaxValue;
        foreach (var spell in spells)
            if (spell is { BaseRange: > 0 } && ctx.Host.VTankLootCharacter?.Skill(SkillOf(spell.School), true) is int skill)
                range = Math.Min(range, Math.Min(MaxSpellRange, spell.BaseRange + skill * spell.RangePerSkill));
        if (range < double.MaxValue) range = Math.Max(1, range - fudge);
        _spellRange = (ctx.Now.AddSeconds(2), range);
        return range;
    }

    private const double MaxSpellRange = 75;

    private static int SkillOf(Dat.Spells.MagicSchool school) => school switch
    {
        Dat.Spells.MagicSchool.Creature => 31, Dat.Spells.MagicSchool.Item => 32, Dat.Spells.MagicSchool.Life => 33,
        Dat.Spells.MagicSchool.War => 34, Dat.Spells.MagicSchool.Void => 43, _ => 0
    };
}
