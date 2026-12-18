using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.Buffs;

/// <summary>The fellow-healing settings (LifeTank's chkHealFellow, chkStamFellow, sldFellowHealth, sldFellowStam, txtAssistRange).</summary>
public sealed class FellowHealSettings
{
    public bool HealFellow { get; set; }
    public bool StamFellow { get; set; }
    /// <summary>Heal a fellow at or under this percent of health (sldFellowHealth).</summary>
    public int FellowHealthThreshold { get; set; } = 30;
    /// <summary>Revitalize a fellow at or under this percent of stamina (sldFellowStam).</summary>
    public int FellowStamThreshold { get; set; } = 10;
    /// <summary>Only fellows this close, in metres (txtAssistRange).</summary>
    public double AssistRange { get; set; } = 20;
    /// <summary>Highest level of Heal Other / Revitalize Other (LifeTank used chHealSpellsLevel).</summary>
    public int SpellsLevel { get; set; } = 7;
}

/// <summary>
/// Heals and revitalizes fellowship members (LifeTank's clsMacro.TestFellowHeal / DoFellowHeal):
/// the first living fellow in range under the threshold gets Heal Other (or Revitalize Other).
/// Gives the turn back after ten seconds whatever happens (m_tmrFellowHeal).
/// </summary>
public sealed class FellowHealModule : BotModule<FellowHealSettings>
{
    public static readonly TimeSpan TurnLength = TimeSpan.FromSeconds(10);

    public override MacroState State => MacroState.FellowHeal;
    public override int Priority => 85;
    public override bool Enabled => Settings.HealFellow || Settings.StamFellow;

    private DateTime _turnEnds;
    private readonly Dictionary<uint, DateTime> _resting = new();

    public override void Background(BotContext ctx) => SpellQueue.For(ctx).Update();

    public override void Attach(BotContext ctx) =>
        SpellQueue.For(ctx).CastFinished += (req, result) =>
        {
            // A fellow we cannot reach (out of range, gone): leave them a while.
            if (req.Source == Name && !result.Success && req.Target is { } t && result.Failure is World.Combat.CastFailure.OutOfRange or World.Combat.CastFailure.TargetMissing)
                _resting[t] = ctx.Now + TimeSpan.FromSeconds(15);
        };

    /// <summary>TestFellowHeal: the fellow who needs a heal (or stamina) most urgently, or null.</summary>
    public (Fellow Fellow, bool Stamina)? FindPatient(BotContext ctx)
    {
        var host = ctx.Host;
        if (host.BuffsFellowship is not { } fellowship || host.PlayerGuid is not { } me) return null;
        var player = host.Player;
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
                if (!VitalsInfo.AtOrBelow(vital, threshold)) continue;
                if (Belongings.Distance(player, host.Find(fellow.Guid)) > Settings.AssistRange) continue;
                return (fellow, stamina);
            }
        }
        return null;
    }

    private SpellRequest? RequestFor(BotContext ctx, Fellow fellow, bool stamina)
    {
        string family = stamina ? VitalSpells.RevitalizeOther : VitalSpells.HealOther;
        var spell = SpellCatalog.For(ctx.Host).Best(family, ctx.Host.Spellbook, Settings.SpellsLevel, self: false);
        return spell is null ? null : new SpellRequest(spell, fellow.Guid, Name, fellow.Name);
    }

    public override bool WantsControl(BotContext ctx) =>
        FindPatient(ctx) is { } p && RequestFor(ctx, p.Fellow, p.Stamina) is not null;

    public override void Begin(BotContext ctx) => _turnEnds = ctx.Now + TurnLength;

    public override BotStatus Tick(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || ctx.Busy) return BotStatus.Running;
        if (ctx.Now >= _turnEnds) return BotStatus.Done;
        if (FindPatient(ctx) is not { } patient || RequestFor(ctx, patient.Fellow, patient.Stamina) is not { } request) return BotStatus.Done;
        if (queue.TryCast(request)) ctx.Log(this, "Casting " + request.Describe(), BotLogLevel.Action);
        return BotStatus.Running;
    }
}
