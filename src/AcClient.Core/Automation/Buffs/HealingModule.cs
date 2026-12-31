using AcClient.Core.Messages;

namespace AcClient.Core.Automation.Buffs;

/// <summary>How the character heals itself (LifeTank's eHealMethods).</summary>
public enum HealMethod { Spell, HealingKit, Emergency }

/// <summary>The healing settings (LifeTank's Macro tab: sldHealth, sldCritHealth, chkUseHealSpell, ...).</summary>
public sealed class HealingSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Heal at or under this percent of maximum health (sldHealth).</summary>
    public int RechargeBoostAmount { get; set; }
    public int RechargeBoostTimeSeconds { get; set; }
    public bool ClearLevelBoostFlagOnCast { get; set; }
    public int MinHealthThreshold { get; set; } = 50;
    public int NoTargetHealthThreshold { get; set; }
    public bool UseRechargeRules { get; set; }
    public List<RechargeRule> RechargeRules { get; set; } = [];
    public bool UseKitsInMagicMode { get; set; } = true;
    public int MinimumHealKitSuccessChance { get; set; }
    public double StaminaToHealthMultiplier { get; set; } = 0.5;
    public double ManaToHealthMultiplier { get; set; } = 1;
    /// <summary>At or under this percent, use emergency means first (sldCritHealth).</summary>
    public int CriticalHealthThreshold { get; set; } = 30;
    public bool UseHealSpell { get; set; } = true;
    public bool UseHealingKits { get; set; } = true;
    /// <summary>Drink emergency potions (elixirs) at critical health.</summary>
    public bool UseEmergItem { get; set; } = true;
    /// <summary>Leave combat stance to apply a kit (chkUsePeaceHeal).</summary>
    public bool UsePeaceHeal { get; set; } = true;
    /// <summary>Stop the macro when no healing kits are left (LifeTank logged out: chkLogoutOnKits).</summary>
    public bool StopOnNoKits { get; set; }
    /// <summary>Highest level of Heal Self to cast (chHealSpellsLevel).</summary>
    public int HealSpellsLevel { get; set; } = 8;
    /// <summary>Level of the quick emergency spells: stamina to health, stamina to mana, revitalize (chEmergencySpellsLevel).</summary>
    public int EmergencySpellsLevel { get; set; } = 3;
    /// <summary>Healing kits, tried in order (lstHealItems); a name matches exactly or as part of an item's name.</summary>
    public List<string> HealItems { get; set; } = ["Healing Kit"];
    /// <summary>Emergency items, tried in order (lstEmergItems).</summary>
    public List<string> EmergItems { get; set; } = ["Health Elixir", "Healing Elixir", "Health Potion"];
}

/// <summary>
/// Heals the character when its health falls under the threshold (LifeTank's clsMacroHealing and
/// clsMacro.GoHealing): Heal Self in magic stance; a healing kit otherwise (in peace stance if
/// asked); at critical health an emergency potion, or a quick Stamina to Health Self; with too
/// little mana for a heal, a quick Stamina to Mana Self first. Heals again until above the threshold.
/// </summary>
public sealed class HealingModule : BotModule<HealingSettings>
{
    /// <summary>A heal that gets nowhere for this long gives up (SECURE_TIME, longer to allow a kit's animation).</summary>
    public static readonly TimeSpan SecureTime = TimeSpan.FromSeconds(8);

    public override MacroState State => MacroState.Healing;
    public override int Priority => 100;
    public override bool Enabled => Settings.Enabled && !HealingDisabled;

    public HealMethod Method { get; private set; } = HealMethod.Spell;
    private readonly RechargeSequence _recharge = new();
    private BotContext _ctx = null!;
    private CombatMode _initialMode;
    private bool _haveEmergItems = true;
    private DateTime _lastProgress;
    private bool _healing;
    private int _spellFailures;
    private DateTime _pausedUntil;

    /// <summary>After a heal fails outright, how long before trying again.</summary>
    public static readonly TimeSpan FailurePause = TimeSpan.FromSeconds(3);

    /// <summary>All three ways are turned off (HealingDisabled).</summary>
    public bool HealingDisabled => !(Settings.UseHealSpell || Settings.UseHealingKits || Settings.UseEmergItem);

    private DateTime _boostUntil;
    internal void EnterRechargeStance(BotContext ctx)
    {
        _boostUntil = ctx.Now.AddSeconds(Math.Clamp(Settings.RechargeBoostTimeSeconds, 0, 300));
    }

    internal int Bonus(BotContext ctx) => ctx.Now < _boostUntil && ctx.Host.BuffsCombatMode == CombatMode.Magic
        ? Settings.RechargeBoostAmount : 0;

    public bool NeedHealing(IBotHost host) => VitalsInfo.Known(host) && AdvancedRecharge.Below(VitalsInfo.Health(host),
        AdvancedRecharge.Threshold(_ctx, Settings.MinHealthThreshold, Settings.NoTargetHealthThreshold), _ctx == null ? 0 : Bonus(_ctx));
    public bool Critical(IBotHost host) => VitalsInfo.AtOrBelow(VitalsInfo.Health(host), Settings.CriticalHealthThreshold);

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        _recharge.Attach(ctx, this);
        ctx.Engine.Loaded += () => _boostUntil = default;
        ctx.Engine.StateChanged += () => { if (!ctx.Engine.Running || ctx.Engine.Paused) _boostUntil = default; };
        var queue = SpellQueue.For(ctx);
        queue.CastFinished += (_, _) => { if (Settings.ClearLevelBoostFlagOnCast) _boostUntil = default; };
        queue.CastFinished += (req, result) =>
        {
            if (req.Source != Name || AdvancedRecharge.Active(ctx)) return;
            // Too busy: an earlier cast was still going. The heal goes out again after it; it hasn't failed.
            if (result.Failure != World.Combat.CastFailure.Busy) _spellFailures = result.Success ? 0 : _spellFailures + 1;
            OnHealingReady(ctx, result.Success);
        };
        queue.UseFinished += (_, result) => { if (_healing) OnHealingReady(ctx, result.Success); };
    }

    public override void Background(BotContext ctx) => SpellQueue.For(ctx).Update();

    public override bool WantsControl(BotContext ctx) => ctx.Now >= _pausedUntil && NeedHealing(ctx.Host);

    public override void Begin(BotContext ctx)
    {
        _recharge.Begin(ctx);
        _initialMode = ctx.Host.BuffsCombatMode;
        _haveEmergItems = true;
        _healing = false;
        _lastProgress = ctx.Now;
        _spellFailures = 0;
        if (AdvancedRecharge.Active(ctx))
        {
            ctx.Log(this, $"Health at {VitalsInfo.HealthPercent(ctx.Host):0}%: VTank recharge", BotLogLevel.Warning);
            return;
        }
        ChooseBestHealingMethod(ctx);
        ctx.Log(this, $"Health at {VitalsInfo.HealthPercent(ctx.Host):0}%: healing [{Method}]", BotLogLevel.Warning);
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        _healing = false;
        if (interrupted) SpellQueue.For(ctx).Abandon(Name);
        if (!interrupted && NeedHealing(ctx.Host)) _pausedUntil = ctx.Now + FailurePause;
    }

    /// <summary>LifeTank's ChooseBestHealingMethod: kits out of magic stance, the spell in it; emergency items at critical health.</summary>
    private void ChooseBestHealingMethod(BotContext ctx)
    {
        bool emergency = Critical(ctx.Host) && Settings.UseEmergItem && _haveEmergItems;
        if (_initialMode != CombatMode.Magic)
        {
            if (emergency) Method = HealMethod.Emergency;
            else if (Settings.UseHealingKits) Method = HealMethod.HealingKit;
            else if (Settings.UseHealSpell) Method = HealMethod.Spell;
            else Method = HealMethod.Emergency;
        }
        else
        {
            if (Settings.UseHealSpell) Method = HealMethod.Spell;
            else if (Settings.UseHealingKits) Method = emergency ? HealMethod.Emergency : HealMethod.HealingKit;
            else Method = HealMethod.Emergency;
        }
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var host = ctx.Host;
        if (AdvancedRecharge.Active(ctx)) return _recharge.Tick(ctx, this, NeedHealing(host));
        var queue = SpellQueue.For(ctx);
        // Settling: the attack or buff this heal broke in on is still being cast. Keep the turn until it is over.
        if (queue.Awaiting || queue.Settling || ctx.Busy)
        {
            _lastProgress = ctx.Now;
            return BotStatus.Running;
        }
        if (!NeedHealing(host)) return BotStatus.Done;
        if (Method == HealMethod.Spell && _spellFailures >= 2)
        {
            // Out of mana or components, or fizzling: the other ways, if there are any.
            _spellFailures = 0;
            ctx.Log(this, "Heal spell failing (" + queue.Last?.Text + "): trying kits or potions", BotLogLevel.Warning);
            return FallBackFromSpell(ctx);
        }
        if (ctx.Now - _lastProgress > SecureTime)
        {
            ctx.Log(this, "Healing got nowhere: giving up for now", BotLogLevel.Warning);
            return BotStatus.Failed;
        }

        switch (Method)
        {
            case HealMethod.HealingKit: return HealWithKit(ctx, queue);
            case HealMethod.Emergency: return HealWithEmergencyItem(ctx, queue);
            default: return HealWithSpell(ctx, queue);
        }
    }

    private BotStatus HealWithKit(BotContext ctx, SpellQueue queue)
    {
        var host = ctx.Host;
        var kit = Belongings.FindFromList(host, Settings.HealItems);
        if (kit is not null && !AdvancedRecharge.KitAllowed(host, kit, VitalsInfo.Health(host), Settings))
        {
            if (!Settings.UseHealSpell || _spellFailures > 0) return BotStatus.Failed;
            Method = HealMethod.Spell;
            return BotStatus.Running;
        }
        if (kit is null)
        {
            ctx.Log(this, "No healing kits left", BotLogLevel.Warning);
            if (Settings.StopOnNoKits)
            {
                Options.SafetyModule.StopFor(ctx, this, "Out of healing kits");
                return BotStatus.Failed;
            }
            // Fall back on the other ways, if any.
            if (Settings.UseHealSpell) { Method = HealMethod.Spell; return BotStatus.Running; }
            if (Settings.UseEmergItem && _haveEmergItems) { Method = HealMethod.Emergency; return BotStatus.Running; }
            return BotStatus.Failed;
        }
        if (Settings.UsePeaceHeal && host.BuffsCombatMode != CombatMode.NonCombat)
        {
            host.SetCombatMode(CombatMode.NonCombat);
            ctx.Wait(SpellQueue.StanceWait);
            return BotStatus.Running;
        }
        if (queue.TryUse(kit.Guid, onSelf: true, source: Name))
        {
            _healing = true;
            ctx.Log(this, "Applying " + kit.Name, BotLogLevel.Action);
        }
        return BotStatus.Running;
    }

    private BotStatus HealWithEmergencyItem(BotContext ctx, SpellQueue queue)
    {
        var item = Belongings.FindFromList(ctx.Host, Settings.EmergItems);
        if (item is null)
        {
            _haveEmergItems = false;
            ctx.Log(this, "Out of emergency items", BotLogLevel.Warning);
            if (Settings.UseHealingKits && Belongings.FindFromList(ctx.Host, Settings.HealItems) is not null) { Method = HealMethod.HealingKit; return BotStatus.Running; }
            if (Settings.UseHealSpell) { Method = HealMethod.Spell; return BotStatus.Running; }
            return BotStatus.Failed;
        }
        if (queue.TryUse(item.Guid, source: Name))
        {
            _healing = true;
            ctx.Log(this, "Using " + item.Name, BotLogLevel.Action);
        }
        return BotStatus.Running;
    }

    private BotStatus HealWithSpell(BotContext ctx, SpellQueue queue)
    {
        var host = ctx.Host;
        var catalog = SpellCatalog.For(host);

        if (VitalsInfo.Mana(host).Current <= VitalSpells.LowManaPoints)
        {
            // Not enough mana for a heal: turn stamina into mana first, quickly.
            if (Cast(ctx, queue, catalog, VitalSpells.StaminaToMana, Settings.EmergencySpellsLevel)) return BotStatus.Running;
            return FallBackFromSpell(ctx);
        }
        if (Critical(host))
        {
            if (VitalsInfo.Stamina(host).Current <= VitalSpells.LowStaminaPoints)
            {
                if (Settings.UseEmergItem && _haveEmergItems && Belongings.FindFromList(host, Settings.EmergItems) is not null)
                {
                    ctx.Log(this, "Stamina too low for an emergency stamina to health: drinking instead");
                    Method = HealMethod.Emergency;
                    return BotStatus.Running;
                }
            }
            else if (Cast(ctx, queue, catalog, VitalSpells.StaminaToHealth, Settings.EmergencySpellsLevel)) return BotStatus.Running;
        }
        if (!Settings.UseHealSpell) return FallBackFromSpell(ctx);
        if (Cast(ctx, queue, catalog, VitalSpells.HealSelf, Settings.HealSpellsLevel)) return BotStatus.Running;
        return FallBackFromSpell(ctx);
    }

    /// <summary>The spell way is impossible (no spell known, or turned off): kits, then potions.</summary>
    private BotStatus FallBackFromSpell(BotContext ctx)
    {
        if (ctx.Busy || SpellQueue.For(ctx).Awaiting) return BotStatus.Running; // the stance is changing
        if (Settings.UseHealingKits && Belongings.FindFromList(ctx.Host, Settings.HealItems) is not null) { Method = HealMethod.HealingKit; return BotStatus.Running; }
        if (Settings.UseEmergItem && _haveEmergItems) { Method = HealMethod.Emergency; return BotStatus.Running; }
        ctx.Log(this, "No way to heal: no heal spell known, no kits or potions", BotLogLevel.Warning);
        return BotStatus.Failed;
    }

    /// <summary>Casts the best known spell of a family; true when it was sent or the stance is changing for it.</summary>
    private bool Cast(BotContext ctx, SpellQueue queue, SpellCatalog catalog, string family, int level)
    {
        var spell = catalog.Best(family, ctx.Host.Spellbook, level, self: true, SpellLimits.For(ctx.Host));
        if (spell is null) return false;
        if (queue.TryCast(new SpellRequest(spell, ctx.Host.PlayerGuid, Name)))
        {
            _healing = true;
            ctx.Log(this, "Casting " + spell.Name, BotLogLevel.Action);
            return true;
        }
        // Waiting for magic stance, an earlier cast, or the wand to be in hand.
        return ctx.Busy || queue.Settling || ctx.TryModule<Combat.CombatModule>()?.Equipping is not null;
    }

    /// <summary>OnHealingReady: after each heal, choose again if more is needed.</summary>
    private void OnHealingReady(BotContext ctx, bool success)
    {
        _healing = false;
        _lastProgress = ctx.Now;
        if (ctx.Engine.Current != this) return;
        if (NeedHealing(ctx.Host))
        {
            _initialMode = ctx.Host.BuffsCombatMode;
            ChooseBestHealingMethod(ctx);
        }
    }
}
