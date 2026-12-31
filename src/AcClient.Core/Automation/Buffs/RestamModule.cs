using AcClient.Core.Dat.Spells;
using AcClient.Core.World;

namespace AcClient.Core.Automation.Buffs;

/// <summary>How the macro gets mana or stamina back (LifeTank's eRegenActions).</summary>
public enum RegenAction
{
    /// <summary>Revitalize Self for stamina; Stamina to Mana Self for mana (revitalizing first when stamina is short).</summary>
    Revitalize,
    /// <summary>Health to Mana Self for mana.</summary>
    HealthToMana,
    /// <summary>For mana: Drain Health Other on the nearest monster while health is short, then Health to Mana Self.</summary>
    DrainHealth,
    /// <summary>Drain Stamina Other on the nearest monster.</summary>
    DrainStamina,
    /// <summary>Drain Mana Other on the nearest monster.</summary>
    DrainMana,
}

/// <summary>The stamina and mana settings (LifeTank's sldStam, sldMana, chkUseStamSpell, chkUseStamPotion, lstStamItems).</summary>
public sealed class RestamSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Restore stamina at or under this percent (sldStam).</summary>
    public int MinStamThreshold { get; set; } = 50;
    /// <summary>Restore mana at or under this percent (sldMana).</summary>
    public int MinManaThreshold { get; set; } = 50;
    public int NoTargetStamThreshold { get; set; }
    public int NoTargetManaThreshold { get; set; }
    public List<string> StamKits { get; set; } = ["Stamina Kit"];
    public List<string> ManaKits { get; set; } = ["Mana Kit"];
    public List<string> ManaItems { get; set; } = ["Mana Elixir", "Mana Potion"];
    public bool UseStamSpell { get; set; } = true;
    public bool UseStamPotion { get; set; }
    /// <summary>Stamina potions, tried in order (lstStamItems).</summary>
    public List<string> StamItems { get; set; } = ["Stamina Elixir", "Stamina Potion"];
    /// <summary>Also restore mana (by spell) when it is low, whatever the combat type.</summary>
    public bool RegenMana { get; set; } = true;
    /// <summary>Highest level of the regeneration spells (chMacroSpellsLevel).</summary>
    public int MacroSpellsLevel { get; set; } = 8;
    public RegenAction ManaRegenAction { get; set; } = RegenAction.Revitalize;
    public RegenAction StamRegenAction { get; set; } = RegenAction.Revitalize;
    /// <summary>How far away a monster may be for the drain actions, in metres.</summary>
    public double DrainRange { get; set; } = 20;
}

/// <summary>
/// Restores stamina and mana (LifeTank's clsMacroRestam, Vitals.CastManaStamRegen and
/// clsMacro.GoRestam / RechargingManaStam): stamina potions when allowed, else spells. The spell
/// chosen follows <see cref="RegenAction"/>: by default Stamina to Mana Self when mana is low
/// and stamina can pay for it, Revitalize Self when stamina is low (quick emergency-level spells
/// when mana is nearly gone); or Health to Mana Self, or a drain on the nearest monster.
/// Stamina is topped up to 90%; mana until above its threshold.
/// </summary>
public sealed class RestamModule : BotModule<RestamSettings>
{
    public static readonly TimeSpan SecureTime = TimeSpan.FromSeconds(8);

    public override MacroState State => MacroState.Restam;
    public override int Priority => 90;
    public override bool Enabled => Settings.Enabled && (Settings.UseStamSpell || Settings.UseStamPotion || Settings.RegenMana);

    /// <summary>
    /// The monster for the drain actions; another module (combat) may set it. When it gives
    /// nothing, the nearest attackable creature in range is used.
    /// </summary>
    public Func<BotContext, uint?>? DrainTarget { get; set; }

    /// <summary>After this many failed casts in a row restam rests for <see cref="FailurePause"/>.</summary>
    public const int MaxFailures = 3;
    public static readonly TimeSpan FailurePause = TimeSpan.FromSeconds(30);

    private readonly RechargeSequence _recharge = new();
    private BotContext _ctx = null!;
    private bool _restoringStamina;
    private DateTime _lastProgress;
    private DateTime _nextItem;
    private int _failures;
    private DateTime _pausedUntil;

    /// <summary>
    /// After a regeneration spell lands, how long to wait for the server's new vital values before
    /// judging again; without it the old values make the same spell look needed a second time.
    /// </summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1.5);
    private DateTime _settleUntil;

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        _recharge.Attach(ctx, this);
        SpellQueue.For(ctx).CastFinished += (req, result) =>
        {
            if (req.Source != Name || AdvancedRecharge.Active(ctx)) return;
            _failures = result.Success ? 0 : _failures + 1;
            if (result.Success) _settleUntil = ctx.Now + SettleTime;
        };
    }

    public bool NeedStamina(IBotHost host, double? threshold = null) =>
        VitalsInfo.Known(host) && AdvancedRecharge.Below(VitalsInfo.Stamina(host), threshold ??
            AdvancedRecharge.Threshold(_ctx, Settings.MinStamThreshold, Settings.NoTargetStamThreshold), _ctx?.TryModule<HealingModule>()?.Bonus(_ctx) ?? 0);

    public bool NeedMana(IBotHost host) =>
        Settings.RegenMana && VitalsInfo.Known(host) && AdvancedRecharge.Below(VitalsInfo.Mana(host),
            AdvancedRecharge.Threshold(_ctx, Settings.MinManaThreshold, Settings.NoTargetManaThreshold), _ctx?.TryModule<HealingModule>()?.Bonus(_ctx) ?? 0);

    /// <summary>LifeTank's CanUseStamItem.</summary>
    public bool CanUseStamItem(IBotHost host) => Settings.UseStamPotion && Belongings.FindFromList(host, Settings.StamItems) is not null;

    public override void Background(BotContext ctx) => SpellQueue.For(ctx).Update();

    public override bool WantsControl(BotContext ctx)
    {
        var host = ctx.Host;
        if (ctx.Now < _pausedUntil || ctx.Now < _settleUntil) return false;
        if (AdvancedRecharge.Active(ctx)) return NeedStamina(host) || NeedMana(host);
        if (NeedStamina(host) && (CanUseStamItem(host) || (Settings.UseStamSpell && ChooseRegenSpell(ctx, peek: true) is not null))) return true;
        return NeedMana(host) && ChooseRegenSpell(ctx, peek: true) is not null;
    }

    public override void Begin(BotContext ctx)
    {
        _recharge.Begin(ctx);
        _restoringStamina = NeedStamina(ctx.Host);
        _lastProgress = ctx.Now;
        ctx.Log(this, $"Stamina {VitalsInfo.StaminaPercent(ctx.Host):0}%, mana {VitalsInfo.ManaPercent(ctx.Host):0}%: restoring");
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        if (interrupted) SpellQueue.For(ctx).Abandon(Name);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var host = ctx.Host;
        if (AdvancedRecharge.Active(ctx))
        {
            var result = _recharge.Tick(ctx, this, false, NeedStamina(host), NeedMana(host));
            if (result == BotStatus.Failed) _pausedUntil = ctx.Now + TimeSpan.FromSeconds(5);
            return result;
        }
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || queue.Settling || ctx.Busy || ctx.Now < _settleUntil)
        {
            _lastProgress = ctx.Now;
            return BotStatus.Running;
        }
        bool wantStamina = _restoringStamina && NeedStamina(host, VitalSpells.RestamFullPercent);
        bool wantMana = NeedMana(host);
        if (!wantStamina && !wantMana) return BotStatus.Done;
        if (_failures >= MaxFailures)
        {
            _failures = 0;
            _pausedUntil = ctx.Now + FailurePause;
            ctx.Log(this, $"Regeneration failed {MaxFailures} times ({SpellQueue.For(ctx).Last?.Text}): pausing", BotLogLevel.Warning);
            return BotStatus.Failed;
        }
        if (ctx.Now - _lastProgress > SecureTime)
        {
            ctx.Log(this, "Restam got nowhere: giving up for now", BotLogLevel.Warning);
            _pausedUntil = ctx.Now + TimeSpan.FromSeconds(5);
            return BotStatus.Failed;
        }

        // ChooseBestRestamMethod: a stamina potion if allowed and carried, else spells.
        if (wantStamina && !wantMana && CanUseStamItem(host))
        {
            if (ctx.Now < _nextItem) return BotStatus.Running;
            var potion = Belongings.FindFromList(host, Settings.StamItems)!;
            if (queue.TryUse(potion.Guid, source: Name))
            {
                _nextItem = ctx.Now + TimeSpan.FromSeconds(0.5);
                ctx.Log(this, "Drinking " + potion.Name, BotLogLevel.Action);
            }
            return BotStatus.Running;
        }
        if (!Settings.UseStamSpell && !wantMana)
        {
            ctx.Log(this, "Need stamina but no stamina items left and spells are off", BotLogLevel.Warning);
            return BotStatus.Failed;
        }

        var choice = ChooseRegenSpell(ctx, peek: false, stamina: wantStamina);
        if (choice is null)
        {
            ctx.Log(this, "No regeneration spell known", BotLogLevel.Warning);
            return BotStatus.Failed;
        }
        if (queue.TryCast(choice)) ctx.Log(this, "Casting " + choice.Describe(), BotLogLevel.Action);
        return BotStatus.Running;
    }

    /// <summary>
    /// LifeTank's CastManaStamRegen: the spell that restores what is short. Mana first (it is
    /// what spells run on), stamina after; null when nothing is needed or nothing is known.
    /// </summary>
    public SpellRequest? ChooseRegenSpell(BotContext ctx, bool peek, bool? stamina = null)
    {
        var host = ctx.Host;
        if (host.PlayerGuid is not { } me) return null;
        var catalog = SpellCatalog.For(host);
        var book = host.Spellbook;
        int level = Settings.MacroSpellsLevel;
        int emergency = ctx.TryModule<HealingModule>()?.Settings.EmergencySpellsLevel ?? 3;
        int healLevel = ctx.TryModule<HealingModule>()?.Settings.HealSpellsLevel ?? level;
        var mana = VitalsInfo.Mana(host);
        var stam = VitalsInfo.Stamina(host);
        bool lowStam = NeedStamina(host);

        var limits = SpellLimits.For(host);
        SpellRequest? Self(string family, int lvl) => catalog.Best(family, book, lvl, self: true, limits) is { } s ? new SpellRequest(s, me, Name) : null;
        SpellRequest? Drain(string family, int lvl)
        {
            if (catalog.Best(family, book, lvl, self: false, limits) is not { } s || FindDrainTarget(ctx) is not { } target) return null;
            return new SpellRequest(s, target.Guid, Name, target.Name);
        }

        if (NeedMana(host))
        {
            bool healthToSpare = !(ctx.TryModule<HealingModule>()?.NeedHealing(host) ?? false);
            SpellRequest? pick = Settings.ManaRegenAction switch
            {
                RegenAction.HealthToMana when healthToSpare => Self(VitalSpells.HealthToMana, healLevel),
                // Take health from a monster, and turn health into mana once there is some to spare.
                RegenAction.DrainHealth => (VitalsInfo.HealthPercent(host) < 90 ? Drain(VitalSpells.DrainHealth, level) : null)
                    ?? (healthToSpare ? Self(VitalSpells.HealthToMana, healLevel) : null),
                RegenAction.DrainMana => Drain(VitalSpells.DrainMana, level),
                _ => null,
            };
            if (pick is null)
            {
                if (mana.Current <= VitalSpells.EmergencyManaPoints)
                    pick = stam.Current >= VitalSpells.EmergencyStaminaPoints ? Self(VitalSpells.StaminaToMana, emergency) : Self(VitalSpells.RevitalizeSelf, emergency);
                else
                    pick = !lowStam ? Self(VitalSpells.StaminaToMana, level) : Self(VitalSpells.RevitalizeSelf, level);
            }
            if (pick is not null) return pick;
        }
        bool wantStamina = stamina ?? lowStam;
        if (wantStamina && Settings.UseStamSpell)
        {
            SpellRequest? pick = Settings.StamRegenAction switch
            {
                RegenAction.DrainStamina => Drain(VitalSpells.DrainStamina, level),
                _ => null,
            };
            return pick ?? Self(VitalSpells.RevitalizeSelf, level);
        }
        return null;
    }

    private WorldObject? FindDrainTarget(BotContext ctx)
    {
        var host = ctx.Host;
        if (DrainTarget?.Invoke(ctx) is { } g && host.Find(g) is { } given) return given;
        var me = host.Player;
        return host.Objects
            .Where(o => o.IsCreature && !o.IsPlayer && o.Guid != me?.Guid && (o.DescriptionFlags & World.Interaction.ObjectDescriptionFlags.Attackable) != 0)
            .Select(o => (o, d: Belongings.FromMe(host, o)))
            .Where(p => p.d <= Settings.DrainRange)
            .OrderBy(p => p.d)
            .Select(p => p.o)
            .FirstOrDefault();
    }
}
