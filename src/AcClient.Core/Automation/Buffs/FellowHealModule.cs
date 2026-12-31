using AcClient.Core.Automation.Options;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.Buffs;

/// <summary>The fellow-healing settings (LifeTank's chkHealFellow, chkStamFellow, sldFellowHealth, sldFellowStam, txtAssistRange).</summary>
public sealed class FellowHealSettings
{
    public bool HealFellow { get; set; }
    public bool StamFellow { get; set; }
    public bool ManaFellow { get; set; }
    public int FellowManaThreshold { get; set; }
    /// <summary>Heal with a carried Healer's Heart before Heal Other.</summary>
    public bool UseHealersHeart { get; set; }
    /// <summary>Jump right after using the heart, to cut its casting short.</summary>
    public bool JumpOutWandCasting { get; set; }
    public double? HealthRange { get; set; }
    public double? StamRange { get; set; }
    public double? ManaRange { get; set; }
    /// <summary>Heal a fellow at or under this percent of health (sldFellowHealth).</summary>
    public int FellowHealthThreshold { get; set; } = 30;
    /// <summary>Revitalize a fellow at or under this percent of stamina (sldFellowStam).</summary>
    public int FellowStamThreshold { get; set; } = 10;
    /// <summary>Only fellows this close, in metres (txtAssistRange).</summary>
    public double AssistRange { get; set; } = 20;
    /// <summary>Highest level of Heal Other / Revitalize Other (LifeTank used chHealSpellsLevel).</summary>
    public int SpellsLevel { get; set; } = 8;
}

/// <summary>
/// Heals and revitalizes fellowship members (LifeTank's clsMacro.TestFellowHeal / DoFellowHeal):
/// the first living fellow in range under the threshold gets Heal Other (or Revitalize Other).
/// Gives the turn back after ten seconds whatever happens (m_tmrFellowHeal).
/// </summary>
public sealed partial class FellowHealModule : BotModule<FellowHealSettings>, IFellowRequestHandler
{
    public static readonly TimeSpan TurnLength = TimeSpan.FromSeconds(10);

    public override MacroState State => MacroState.FellowHeal;
    public override int Priority => 85;
    public override bool Enabled => Settings.HealFellow || Settings.StamFellow || Settings.ManaFellow || _requests.Count > 0;

    /// <summary>How long a fellow's "heal" / "stam" tell is honoured.</summary>
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromSeconds(60);
    private readonly List<(uint Guid, bool Stamina, DateTime Until)> _requests = new();

    /// <summary>A fellow asked by tell for a heal or stamina: cast it once, whatever the thresholds.</summary>
    public bool Accept(BotContext ctx, FellowRequest request)
    {
        if (request.Kind is not (FellowRequestKind.Heal or FellowRequestKind.Stamina)) return false;
        bool stamina = request.Kind == FellowRequestKind.Stamina;
        string family = stamina ? VitalSpells.RevitalizeOther : VitalSpells.HealOther;
        if (SpellCatalog.For(ctx.Host).Best(family, ctx.Host.Spellbook, Settings.SpellsLevel, self: false, SpellLimits.For(ctx.Host)) is null) return false;
        _requests.RemoveAll(r => r.Guid == request.Guid && r.Stamina == stamina);
        _requests.Add((request.Guid, stamina, ctx.Now + RequestLifetime));
        return true;
    }

    private DateTime _turnEnds;
    private readonly Dictionary<uint, DateTime> _resting = new();

    public override void Background(BotContext ctx) => SpellQueue.For(ctx).Update();

    public override void Attach(BotContext ctx)
    {
        AttachHeart(ctx);
        SpellQueue.For(ctx).CastFinished += (req, result) =>
        {
            if (req.Source == Name && result.Success && req.Target is { } done && req.Tag is bool)
                _requests.RemoveAll(r => r.Guid == done && r.Stamina == (req.Tag is true));
            // A fellow we cannot reach (out of range, gone): leave them a while.
            if (req.Source == Name && !result.Success && req.Target is { } t && result.Failure is World.Combat.CastFailure.OutOfRange or World.Combat.CastFailure.TargetMissing)
                _resting[t] = ctx.Now + TimeSpan.FromSeconds(15);
        };
    }

    /// <summary>TestFellowHeal: the fellow who needs a heal (or stamina) most urgently, or null.</summary>
    public (Fellow Fellow, bool Stamina)? FindPatient(BotContext ctx)
    {
        var host = ctx.Host;
        if (host.BuffsFellowship is not { } fellowship || host.PlayerGuid is not { } me) return null;
        _requests.RemoveAll(r => ctx.Now >= r.Until);
        foreach (var (guid, stam, _) in _requests)
            if (fellowship.Find(guid) is { } asked && Belongings.FromMe(host, host.Find(guid)) <= Settings.AssistRange)
                return (asked, stam);
        foreach (bool stamina in new[] { false, true })
        {
            if (stamina ? !Settings.StamFellow : !Settings.HealFellow) continue;
            foreach (var fellow in fellowship.Members)
            {
                if (fellow.Guid == me) continue;
                if (fellow.Health.Max > 0 && fellow.Health.Current == 0) continue; // dead
                if (_resting.TryGetValue(fellow.Guid, out var until) && ctx.Now < until) continue;
                var vital = stamina ? fellow.Stamina : fellow.Health;
                int threshold = stamina ? Settings.FellowStamThreshold : Settings.FellowHealthThreshold;
                if (!AdvancedRecharge.Below(vital, threshold)) continue;
                double range = (stamina ? Settings.StamRange : Settings.HealthRange) ?? Settings.AssistRange;
                if (Belongings.FromMe(host, host.Find(fellow.Guid)) > range) continue;
                return (fellow, stamina);
            }
        }
        return null;
    }

    private SpellRequest? RequestFor(BotContext ctx, Fellow fellow, bool stamina)
    {
        string family = stamina ? VitalSpells.RevitalizeOther : VitalSpells.HealOther;
        var spell = SpellCatalog.For(ctx.Host).Best(family, ctx.Host.Spellbook, Settings.SpellsLevel, self: false, SpellLimits.For(ctx.Host));
        return spell is null ? null : new SpellRequest(spell, fellow.Guid, Name, fellow.Name) { Tag = stamina };
    }

    private SpellRequest? NextRequest(BotContext ctx)
    {
        if (FindPatient(ctx) is { } p && RequestFor(ctx, p.Fellow, p.Stamina) is { } request) return request;
        var host = ctx.Host;
        if (!Settings.ManaFellow || Settings.FellowManaThreshold <= 0 ||
            host.BuffsFellowship is not { } group || host.PlayerGuid is not { } me ||
            VitalsInfo.ManaPercent(host) <= 50 || ctx.TryModule<RestamModule>()?.NeedMana(host) == true) return null;
        var spell = SpellCatalog.For(host).Best("Infuse Mana Other", host.Spellbook, Settings.SpellsLevel, self: false, SpellLimits.For(host));
        if (spell is null || spell.BaseMana >= VitalsInfo.Mana(host).Current) return null;
        foreach (var fellow in group.Members)
        {
            if (fellow.Guid == me || fellow.Health.Current == 0 ||
                _resting.TryGetValue(fellow.Guid, out var until) && ctx.Now < until ||
                !AdvancedRecharge.Below(fellow.Mana, Settings.FellowManaThreshold) ||
                Belongings.FromMe(host, host.Find(fellow.Guid)) > (Settings.ManaRange ?? Settings.AssistRange)) continue;
            return new SpellRequest(spell, fellow.Guid, Name, fellow.Name);
        }
        return null;
    }

    public override bool WantsControl(BotContext ctx) =>
        ctx.Now >= _afterJump && (HeartPatient(ctx) is not null || NextRequest(ctx) is not null);

    public override void Begin(BotContext ctx) => _turnEnds = ctx.Now + TurnLength;

    public override void End(BotContext ctx, bool interrupted)
    {
        if (interrupted) SpellQueue.For(ctx).Abandon(Name);
        _heartUsed = _heartEquipping = 0;
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || ctx.Busy) return BotStatus.Running;
        if (ctx.Now >= _turnEnds) return BotStatus.Done;
        if (HeartPatient(ctx) is { } hurt) return UseHeart(ctx, hurt.Fellow, hurt.Heart);
        if (NextRequest(ctx) is not { } request) return BotStatus.Done;
        if (queue.TryCast(request)) ctx.Log(this, "Casting " + request.Describe(), BotLogLevel.Action);
        return BotStatus.Running;
    }
}
