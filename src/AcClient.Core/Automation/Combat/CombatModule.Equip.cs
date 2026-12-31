using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Combat;

/// <summary>
/// The combat module's equipment and stance (clsMacro.ValidState, RequestEquipItem,
/// RequestCombatStateChange, clsMacroEquip, clsMacroChangeCM) and arrows (ReloadArrows,
/// OnOutOfArrow).
/// </summary>
public sealed partial class CombatModule
{
    /// <summary>Give up on an equip after this long (SECURE_TIME).</summary>
    public static readonly TimeSpan EquipSecure = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan EquipRetry = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan EquipTransition = TimeSpan.FromSeconds(0.5);
    /// <summary>Give up on a stance change after this long; check it this often; settle this long after.</summary>
    public static readonly TimeSpan ModeSecure = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan ModeCheck = TimeSpan.FromSeconds(0.75);
    public static readonly TimeSpan ModeTransition = TimeSpan.FromSeconds(1);

    private bool _equipSent;
    private int _peaceRequests;
    private DateTime _nextPeaceRequest;
    private DateTime _equipSecureUntil, _equipRetryAt;
    private DateTime? _equipDoneAt;
    private readonly Dictionary<uint, DateTime> _equipFailed = new();

    private CombatMode? _modeWanted;
    private bool _modeSent;
    private DateTime _modeSecureUntil, _modeCheckAt, _assumeModeUntil;
    private DateTime? _modeDoneAt;

    /// <summary>The item being equipped, while an equip is in progress.</summary>
    public WorldObject? Equipping { get; private set; }

    // ------------------------------------------------------------------ what to hold

    private static bool IsWielded(BotContext ctx, WorldObject o) =>
        (o.WielderId != 0 && o.WielderId == ctx.Host.PlayerGuid) || ctx.Host.CombatIsEquipped(o.Guid);

    private static WorldObject? Owned(BotContext ctx, uint guid) =>
        guid == 0 ? null : ctx.Host.CombatCarried.FirstOrDefault(o => o.Guid == guid);

    private static WorldObject? WieldedAt(BotContext ctx, EquipMask slot) => ctx.Host.CombatEquippedAt(slot);

    public static WorldObject? WieldedAmmo(BotContext ctx) => WieldedAt(ctx, EquipMask.MissileAmmo);

    /// <summary>The slot to wield an item in: the first of its valid locations a combat item goes in.</summary>
    public static EquipMask SlotFor(WorldObject o)
    {
        var valid = o.Details.ValidLocations;
        foreach (var slot in new[] { EquipMask.MeleeWeapon, EquipMask.TwoHanded, EquipMask.MissileWeapon, EquipMask.Held, EquipMask.Shield, EquipMask.MissileAmmo })
            if ((valid & slot) != 0) return slot;
        if (valid != EquipMask.None) return valid;
        return (o.Type & ItemType.MeleeWeapon) != 0 ? EquipMask.MeleeWeapon
            : (o.Type & ItemType.MissileWeapon) != 0 ? EquipMask.MissileWeapon
            : EquipMask.Held;
    }

    /// <summary>The weapon, bow or wand for this fight: the one set for the target's element when switching, else the default.</summary>
    private WorldObject? WantedWeapon(BotContext ctx, uint defaultGuid)
    {
        if (Target is { } monster && Targets.Entry(monster.Name) is { PrimaryGuid: > 0 } rule &&
            Owned(ctx, rule.PrimaryGuid) is { } item && (item.Type & (ctx.Macro.CombatType switch
            {
                CombatType.Melee => ItemType.MeleeWeapon,
                CombatType.Archer => ItemType.MissileWeapon,
                _ => ItemType.Caster
            })) != 0 && SlotFor(item) != EquipMask.MissileAmmo) return item;
        if (Settings.AutoSwitch && Target is { } t && Settings.ElementWeapons.TryGetValue(Targets.Element(t), out uint g) && Owned(ctx, g) is { } special)
            return special;
        return Owned(ctx, defaultGuid);
    }

    /// <summary>The arrows to shoot: the ones set for the target's element when switching, else the default, else what was last nocked.</summary>
    public string WantedArrows() => SpecialAmmo() ?? UsualArrows();

    private string UsualArrows()
    {
        if (Settings.AutoSwitch && Target is { } t && Settings.ElementArrows.TryGetValue(Targets.Element(t), out var name) && !string.IsNullOrWhiteSpace(name))
            return name.Trim();
        return Settings.Arrows.Trim().Length > 0 ? Settings.Arrows.Trim() : _lastAmmoName;
    }

    /// <summary>CheckMacroItem: with no item set, the one in hand becomes the default.</summary>
    private uint Default(BotContext ctx, uint guid, EquipMask slot, string what, Action<uint> set, ItemType? type = null)
    {
        if (guid != 0 && Owned(ctx, guid) is not null) return guid;
        var held = WieldedAt(ctx, slot);
        if (held is null || IsGrenade(ctx, held) || (type is { } t && (held.Type & t) == 0)) return guid;
        set(held.Guid);
        ctx.Log(this, $"No {what} set: using your current {what} ({held.Name}). You can choose another on the Combat page.");
        return held.Guid;
    }

    /// <summary>
    /// ValidState: wield what this combat type fights with and take its stance. True when
    /// ready; false while an equip or stance change was started.
    /// </summary>
    private bool ValidState(BotContext ctx)
    {
        var s = Settings;
        if (ThrowReady(ctx) is bool ready) return ready;
        switch (ctx.Macro.CombatType)
        {
            case CombatType.Melee:
            {
                uint weapon = Default(ctx, s.WeaponGuid, EquipMask.MeleeWeapon | EquipMask.TwoHanded, "weapon", g => s.WeaponGuid = g);
                var want = WantedWeapon(ctx, weapon);
                if (want is not null && !IsWielded(ctx, want) && CanTry(ctx, want)) { RequestEquip(ctx, want); return false; }
                WarnWrongType(ctx, want);
                bool twoHanded = want is not null && SlotFor(want) == EquipMask.TwoHanded;
                var offhand = Target is { } t ? Owned(ctx, Targets.Entry(t.Name)?.SecondaryGuid ?? 0) : null;
                var secondary = offhand is not null && SlotFor(offhand) == EquipMask.Shield ? offhand : Owned(ctx, s.ShieldGuid);
                if (!twoHanded && secondary is { } shield && !IsWielded(ctx, shield) && CanTry(ctx, shield)) { RequestEquip(ctx, shield); return false; }
                return StanceOk(ctx, CombatMode.Melee);
            }
            case CombatType.Archer:
            {
                uint bow = Default(ctx, s.BowGuid, EquipMask.MissileWeapon, "bow", g => s.BowGuid = g);
                var want = WantedWeapon(ctx, bow);
                if (want is not null && !IsWielded(ctx, want) && CanTry(ctx, want)) { RequestEquip(ctx, want); return false; }
                WarnWrongType(ctx, want);
                if (s.Arrows.Length == 0 && WieldedAmmo(ctx) is { } nocked && !IsSpecialAmmo(ctx, nocked)) s.Arrows = nocked.Name;
                if (!ThrownWeapon(ctx))
                {
                    string arrows = WantedArrows();
                    var wielded = WieldedAmmo(ctx);
                    if (arrows.Length > 0 && (wielded is null || !wielded.Name.Equals(arrows, StringComparison.OrdinalIgnoreCase))
                        && FindAmmo(ctx, arrows) is { } stack && CanTry(ctx, stack))
                    {
                        RequestEquip(ctx, stack);
                        return false;
                    }
                }
                return StanceOk(ctx, CombatMode.Missile);
            }
            default:
            {
                uint wand = Default(ctx, s.WandGuid, EquipMask.Held, "wand", g => s.WandGuid = g, ItemType.Caster);
                // Keep the selected debuff implement through the asynchronous swap.
                if (_debuffWand != 0 && Owned(ctx, _debuffWand) is { } source && CanTry(ctx, source))
                {
                    if (!IsWielded(ctx, source)) { RequestEquip(ctx, source); return false; }
                    return StanceOk(ctx, CombatMode.Magic);
                }
                // With the switch off, retain the current wand for actual debuffs only.
                if (!s.SwitchWandToDebuff && Target is { } t && WieldedAt(ctx, EquipMask.Held) is { } held &&
                    (held.Type & ItemType.Caster) != 0 && !Targets.IsDebuffed(t, ctx.Now) && !_requireAttackWand)
                    return StanceOk(ctx, CombatMode.Magic);
                var want = WantedWeapon(ctx, wand);
                if (want is not null && !IsWielded(ctx, want) && CanTry(ctx, want)) { RequestEquip(ctx, want); return false; }
                WarnWrongType(ctx, want);
                return StanceOk(ctx, CombatMode.Magic);
            }
        }
    }

    /// <summary>
    /// Says so in chat when the weapon in hand is for another combat type and there is none to swap to
    /// (<paramref name="want"/> null): once for each weapon and type until the macro is started again.
    /// </summary>
    private void WarnWrongType(BotContext ctx, WorldObject? want)
    {
        if (want is not null) return;
        var held = WieldedAt(ctx, EquipMask.MeleeWeapon) ?? WieldedAt(ctx, EquipMask.TwoHanded) ?? WieldedAt(ctx, EquipMask.MissileWeapon) ?? WieldedAt(ctx, EquipMask.Held);
        if (held is null || IsGrenade(ctx, held)) return;
        CombatType fights;
        if ((held.Type & ItemType.Caster) != 0) fights = CombatType.Caster;
        else if ((held.Type & ItemType.MissileWeapon) != 0) fights = CombatType.Archer;
        else if ((held.Type & ItemType.MeleeWeapon) != 0) fights = CombatType.Melee;
        else return;
        var type = ctx.Macro.CombatType;
        if (fights == type || !_wrongTypeWarned.Add((type, held.Guid))) return;
        string text = $"The combat type is {type}, but you're holding {held.Name}. To fight with it, type /lt type {fights.ToString().ToLowerInvariant()}. Otherwise set a weapon on the Combat page.";
        ctx.Log(this, text, BotLogLevel.Warning);
        ctx.Host.Notify("LifeTank: " + text);
    }

    /// <summary>What is in the hands and the other combat slots, by slot, from the server's equipped list.</summary>
    private static IEnumerable<(EquipMask Location, WorldObject Item)> Equipped(BotContext ctx)
    {
        foreach (var slot in new[] { EquipMask.MeleeWeapon, EquipMask.TwoHanded, EquipMask.MissileWeapon, EquipMask.Held, EquipMask.Shield, EquipMask.MissileAmmo })
            if (ctx.Host.CombatEquippedAt(slot) is { } item) yield return (slot, item);
    }

    private bool CanTry(BotContext ctx, WorldObject item) => !_equipFailed.TryGetValue(item.Guid, out var until) || ctx.Now >= until;

    private bool StanceOk(BotContext ctx, CombatMode wanted)
    {
        if (CombatStances.ModeOf(ctx.Host.CombatStance) == wanted || ctx.Now < _assumeModeUntil) return true;
        RequestModeChange(ctx, wanted);
        return false;
    }

    // ------------------------------------------------------------------ casting between fights

    /// <summary>
    /// The wand to buff with: the Buffing wand set on the Combat page, else the Wand, else the first caster carried.
    /// Null when there is none (the spells are then cast with whatever is in hand).
    /// </summary>
    public WorldObject? CastingWand(BotContext ctx) =>
        Owned(ctx, Settings.BuffWandGuid) is { } buffing && (buffing.Type & ItemType.Caster) != 0 ? buffing
        : Owned(ctx, Settings.WandGuid) is { } set && (set.Type & ItemType.Caster) != 0 ? set
        : ctx.Host.CombatCarried.Where(o => (o.Type & ItemType.Caster) != 0).OrderBy(o => o.Guid).FirstOrDefault();

    /// <summary>
    /// For another module about to cast (rebuff, restam, healing): a fighter or archer puts the
    /// wand in hand first, and combat puts the weapon back when it next fights. True when ready;
    /// false while the swap is under way (call again next tick).
    /// </summary>
    public bool ReadyToCast(BotContext ctx)
    {
        if (Equipping is not null) { RunEquip(ctx); return false; }
        if (ctx.Macro.CombatType == CombatType.Caster) return true;
        if (CastingWand(ctx) is not { } wand || IsWielded(ctx, wand) || !CanTry(ctx, wand)) return true;
        // Remember the weapon in hand first, so combat can take it back up after the buffs.
        var s = Settings;
        if (ctx.Macro.CombatType == CombatType.Archer) Default(ctx, s.BowGuid, EquipMask.MissileWeapon, "bow", g => s.BowGuid = g);
        else Default(ctx, s.WeaponGuid, EquipMask.MeleeWeapon | EquipMask.TwoHanded, "weapon", g => s.WeaponGuid = g);
        RequestEquip(ctx, wand);
        return false;
    }

    // ------------------------------------------------------------------ equip (clsMacroEquip)

    public void RequestEquip(BotContext ctx, WorldObject item)
    {
        if (Equipping is not null || IsWielded(ctx, item)) return;
        Equipping = item;
        _equipSent = false;
        _peaceRequests = 0;
        _nextPeaceRequest = default;
        _equipDoneAt = null;
        _equipSecureUntil = ctx.Now + EquipSecure;
        ctx.Log(this, "Equipping " + item.Name);
        RunEquip(ctx);
    }

    private void RunEquip(BotContext ctx)
    {
        if (Equipping is not { } item) return;
        if (_equipDoneAt is { } done)
        {
            if (ctx.Now >= done) { Equipping = null; _equipDoneAt = null; }
            return;
        }
        if (ctx.Now > _equipSecureUntil)
        {
            ctx.Log(this, $"Couldn't equip {item.Name}.", BotLogLevel.Warning);
            _equipFailed[item.Guid] = ctx.Now + TimeSpan.FromSeconds(30);
            _equipDoneAt = ctx.Now + EquipTransition;
            return;
        }
        if (IsWielded(ctx, ctx.Host.Find(item.Guid) ?? item))
        {
            _equipDoneAt = ctx.Now + EquipTransition;
            return;
        }
        if (!_equipSent && Settings.DropToPeaceModeRetryCount > 0 &&
            CombatStances.ModeOf(ctx.Host.CombatStance) != CombatMode.NonCombat)
        {
            if (ctx.Now < _nextPeaceRequest) return;
            if (_peaceRequests < Settings.DropToPeaceModeRetryCount)
            {
                ctx.Host.SetCombatMode(CombatMode.NonCombat);
                _peaceRequests++;
                _nextPeaceRequest = ctx.Now.AddSeconds(.25);
                _equipSecureUntil = _nextPeaceRequest + EquipSecure;
                _secureUntil = _equipSecureUntil;
                _assumeModeUntil = default;
                return;
            }
            // A server may omit the stance update. Fall back to a normal, confirmed wield.
            ctx.Log(this, "Peace mode unconfirmed. Trying the equipment change.", BotLogLevel.Warning);
        }
        if (!_equipSent || ctx.Now >= _equipRetryAt)
        {
            // The server refuses a wield into an occupied slot ("You can't move Sceptre there"
            // with a bow in hand): what is in the way goes back in the main pack first.
            var slot = SlotFor(item);
            if (ctx.Host.PlayerGuid is { } me)
                foreach (var other in WieldConflicts.For(item.Guid, slot, Equipped(ctx)))
                    ctx.Host.MoveItem(other.Guid, me, 0);
            ctx.Host.Wield(item.Guid, slot);
            _equipSent = true;
            _equipRetryAt = ctx.Now + EquipRetry;
        }
    }

    // ------------------------------------------------------------------ stance (clsMacroChangeCM)

    public void RequestModeChange(BotContext ctx, CombatMode mode)
    {
        if (_modeWanted is not null) return;
        _modeWanted = mode;
        _modeSent = false;
        _modeDoneAt = null;
        _modeSecureUntil = ctx.Now + ModeSecure;
        RunModeChange(ctx);
    }

    private void RunModeChange(BotContext ctx)
    {
        if (_modeWanted is not { } mode) return;
        if (_modeDoneAt is { } done)
        {
            if (ctx.Now >= done) { _modeWanted = null; _modeDoneAt = null; }
            return;
        }
        if (ctx.Now > _modeSecureUntil)
        {
            // The stance never showed: go on as if it had (the server may not report ours), and look again later.
            ctx.Log(this, $"Couldn't confirm {mode} mode.", BotLogLevel.Warning);
            _assumeModeUntil = ctx.Now + TimeSpan.FromSeconds(30);
            _modeDoneAt = ctx.Now;
            return;
        }
        if (_modeSent && CombatStances.ModeOf(ctx.Host.CombatStance) == mode)
        {
            _modeDoneAt = ctx.Now + ModeTransition;
            return;
        }
        if (!_modeSent || ctx.Now >= _modeCheckAt)
        {
            ctx.Host.SetCombatMode(mode);
            _modeSent = true;
            _modeCheckAt = ctx.Now + ModeCheck;
        }
    }

    // ------------------------------------------------------------------ arrows

    /// <summary>Thrown weapons (darts, axes) are their own ammunition.</summary>
    private static bool ThrownWeapon(BotContext ctx) => WieldedAt(ctx, EquipMask.MissileWeapon) is { } w && w.Details.IsStackable;

    /// <summary>Nothing nocked: no ammunition wielded with a bow in hand (or the stance says so).</summary>
    private static bool OutOfAmmo(BotContext ctx) =>
        !ThrownWeapon(ctx) && WieldedAmmo(ctx) is null
        && (CombatStances.IsOutOfAmmo(ctx.Host.CombatStance) || WieldedAt(ctx, EquipMask.MissileWeapon) is not null);

    /// <summary>A carried, unwielded stack of ammunition named <paramref name="name"/> (any ammunition if the name is empty).</summary>
    private static WorldObject? FindAmmo(BotContext ctx, string name) =>
        ctx.Host.CombatCarried
            .Where(o => !IsWielded(ctx, o) && ((o.Details.ValidLocations & EquipMask.MissileAmmo) != 0 || o.Details.AmmoType != 0 && o.Details.IsStackable))
            .Where(o => name.Length == 0 || o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                        || (o.Details.PluralName is { } plural && plural.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(o => o.Details.StackSize ?? 1)
            .FirstOrDefault();

    /// <summary>OnOutOfArrow: stop shooting and reload when next in control.</summary>
    public void OnOutOfArrow(BotContext ctx)
    {
        if (ctx.Macro.CombatType != CombatType.Archer || NeedArrows) return;
        NeedArrows = true;
        _arrowRetryAt = ctx.Now;
        if (_attackPushed) ctx.Host.CancelAttack();
        _attackPushed = false;
        _phase = Phase.NextThink;
        ctx.Wait(TimeSpan.FromSeconds(1));
    }

    /// <summary>ReloadArrows: equip more of the same from the packs. False when there are none.</summary>
    private bool ReloadArrows(BotContext ctx)
    {
        string name = WantedArrows();
        var stack = FindAmmo(ctx, name) ?? (name.Length > 0 ? null : FindAmmo(ctx, ""));
        if (stack is not null)
        {
            ctx.Log(this, $"Out of arrows: reloading with {stack.Name} ({stack.Details.StackSize ?? 1}).");
            NeedArrows = false;
            _equipFailed.Remove(stack.Guid);
            RequestEquip(ctx, stack);
            return true;
        }

        string what = name.Length > 0 ? name : "arrows";
        _arrowRetryAt = ctx.Now + TimeSpan.FromSeconds(30);
        StopCombat(ctx, "out of arrows");
        if (Settings.StopOnNoArrows)
            Options.SafetyModule.StopFor(ctx, this, "Out of " + what);
        else WarnOnce(ctx, "noarrows" + what, $"No more {what} in inventory.");
        return false;
    }
}
