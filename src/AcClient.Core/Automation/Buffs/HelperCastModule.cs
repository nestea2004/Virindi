using AcClient.Core.Dat.Spells;
using AcClient.Core.World;

namespace AcClient.Core.Automation.Buffs;

/// <summary>One queued cast per turn, bounded while waiting to ready a wand and enter magic mode.</summary>
public abstract class HelperCastModule<T> : BotModule<T> where T : class, new()
{
    private SpellRequest? _request;
    private DateTime _deadline, _check;
    private bool _sent;

    protected abstract SpellRequest? Choose(BotContext ctx);
    protected abstract bool StillNeeded(BotContext ctx, SpellRequest request);
    protected abstract int Interval { get; }

    public override void Attach(BotContext ctx) => ctx.Engine.Loaded += () => _check = default;
    public override void Background(BotContext ctx)
    {
        if (_sent) SpellQueue.For(ctx).Update();
    }

    public override bool WantsControl(BotContext ctx)
    {
        if (!Enabled || ctx.Busy || ctx.Now < _check || ctx.Macro.Mode != MacroMode.Normal ||
            SpellQueue.For(ctx).Awaiting) return false;
        _check = ctx.Now.AddSeconds(1);
        _request = Choose(ctx);
        return _request != null;
    }

    public override void Begin(BotContext ctx)
    {
        _deadline = ctx.Now.AddSeconds(10);
        _sent = false;
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        if (_sent) return queue.Awaiting ? BotStatus.Running : BotStatus.Done;
        if (_request is not { } request || !Enabled || ctx.Macro.Mode != MacroMode.Normal ||
            !StillNeeded(ctx, request)) return BotStatus.Done;
        if (ctx.Now >= _deadline)
        {
            _check = ctx.Now.AddSeconds(10);
            return BotStatus.Failed;
        }
        if (queue.TryCast(request))
        {
            _sent = true;
            _check = ctx.Now.AddSeconds(Math.Clamp(Interval, 1, 86400));
            ctx.Log(this, "Casting " + request.Describe(), BotLogLevel.Action);
        }
        return BotStatus.Running;
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        if (interrupted) SpellQueue.For(ctx).Abandon(Name);
        _request = null;
        _sent = false;
    }
}

public sealed class RandomHelperSettings
{
    public bool RandomHelperBuffs { get; set; }
    public int RandomHelperIntervalSeconds { get; set; } = 60;
}

public sealed class RandomHelperModule : HelperCastModule<RandomHelperSettings>
{
    public override int Priority => 2;
    public override MacroState State => MacroState.BuddyRebuff;
    public override bool Enabled => Settings.RandomHelperBuffs;
    protected override int Interval => Settings.RandomHelperIntervalSeconds;

    private static bool Eligible(BotContext ctx, WorldObject? player) =>
        player is { IsInWorld: true, IsPlayer: true, IsCreature: true } && player.Guid != ctx.Host.PlayerGuid &&
        Belongings.FromMe(ctx.Host, player) <= (ctx.TryModule<BuddyRebuffModule>()?.Settings.BuddyRange ?? 20);

    protected override bool StillNeeded(BotContext ctx, SpellRequest request) =>
        request.Target is uint id && Eligible(ctx, ctx.Host.Find(id));

    protected override SpellRequest? Choose(BotContext ctx)
    {
        if (ctx.Engine.Current != null) return null;
        var h = ctx.Host;
        var players = h.Objects.Where(o => Eligible(ctx, o)).ToArray();
        if (players.Length == 0) return null;
        var config = ctx.TryModule<BuddyRebuffModule>()?.Settings;
        var families = RebuffModule.OtherBuffFamilies(h)
            .Where(f => config is not { BuddyBuffs.Count: > 0 } ||
                config.BuddyBuffs.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
        var available = families.Select(f => f.Best(h.Spellbook, config?.BuddySpellsLevel ?? 8, SpellLimits.For(h)))
            .OfType<SpellInfo>().Where(s => s.IsBeneficial && s.Type == SpellType.Enchantment &&
                (s.TargetMask & SpellInfo.CreatureTarget) != 0 && s.BaseMana <= VitalsInfo.Mana(h).Current).ToArray();
        if (available.Length == 0) return null;
        var player = players[Random.Shared.Next(players.Length)];
        return new(available[Random.Shared.Next(available.Length)], player.Guid, Name, player.Name);
    }
}

public sealed class SelfDispelSettings
{
    public bool CastDispelSelf { get; set; }
}

public sealed class SelfDispelModule : HelperCastModule<SelfDispelSettings>
{
    public override int Priority => 72;
    public override MacroState State => MacroState.Rebuff;
    public override bool Enabled => Settings.CastDispelSelf;
    protected override int Interval => 15;

    private static bool Vulnerable(IBotHost host) => host.Enchantments.Snapshot().Any(e =>
        !e.Spell.IsCooldown && host.BuffsSpellTable.TryGetValue(e.Spell.SpellId, out var spell) &&
        !spell.IsBeneficial && spell.Name.Contains("Vulnerability", StringComparison.OrdinalIgnoreCase));

    protected override bool StillNeeded(BotContext ctx, SpellRequest request) =>
        request.Target == ctx.Host.PlayerGuid && Vulnerable(ctx.Host);

    protected override SpellRequest? Choose(BotContext ctx)
    {
        var h = ctx.Host;
        if (!Vulnerable(h)) return null;
        var spell = h.BuffsSpellTable.Values.Where(s => s.Type == SpellType.Dispel && (s.IsSelf || s.IsUntargeted) &&
            s.Name.Contains("Life Magic Self", StringComparison.OrdinalIgnoreCase) &&
            h.Spellbook.Knows(s.Id) && s.BaseMana <= VitalsInfo.Mana(h).Current)
            .OrderByDescending(s => s.Power).ThenByDescending(s => s.Level).FirstOrDefault(SpellLimits.For(h).Allows);
        return spell == null ? null : new(spell, h.PlayerGuid, Name);
    }
}
