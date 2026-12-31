using AcClient.Core.Automation.Options;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Buffs;

/// <summary>The buff-buddy settings (LifeTank's chkEnableBuffBuddy, lstOtherCreature, lstOtherLifePros, txtAssistRange).</summary>
public sealed class BuddyRebuffSettings
{
    public bool EnableBuffBuddy { get; set; }
    /// <summary>Players to keep buffed, by name.</summary>
    public List<string> Buddies { get; set; } = new();
    /// <summary>The families to cast on them ("Strength Other", "Armor Other", ...), in order.</summary>
    public List<string> BuddyBuffs { get; set; } = new();
    /// <summary>Highest level to cast on a buddy.</summary>
    public int BuddySpellsLevel { get; set; } = 8;
    /// <summary>Minutes between a buddy's buff cycles (their buffs' timers cannot be seen).</summary>
    public int BuddyRebuffInterval { get; set; } = 45;
    /// <summary>Only buddies this close, in metres (txtAssistRange).</summary>
    public double BuddyRange { get; set; } = 20;
}

/// <summary>
/// Buffs named buddies (LifeTank's clsBuddyBuffer and clsMacro.GoBuddyRebuff / ForceBuddyBuff):
/// every buff of the buddy list on every buddy in range, the highest level known, again after the
/// buddy interval. A buddy's own enchantments are not visible to this client, so each buff is
/// timed from its last successful cast.
/// </summary>
public sealed class BuddyRebuffModule : BotModule<BuddyRebuffSettings>, IFellowRequestHandler, IMacroCommandHandler
{
    public override MacroState State => MacroState.BuddyRebuff;
    public override int Priority => 65;
    public override bool Enabled => ((Settings.EnableBuffBuddy && Settings.Buddies.Count > 0) || _asked.Count > 0) && Settings.BuddyBuffs.Count > 0;

    // Fellows who asked for buffs by tell, and until when they count as buddies.
    private readonly Dictionary<string, DateTime> _asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A fellow asked for buffs: the buddy buffs on them, once, as if they were a buddy.</summary>
    public bool Accept(BotContext ctx, FellowRequest request)
    {
        if (request.Kind != FellowRequestKind.Buffs || Settings.BuddyBuffs.Count == 0) return false;
        string key = Key(request.Name);
        foreach (var k in _lastCast.Keys.Where(k => k.Buddy == key).ToList()) _lastCast.Remove(k);
        _buddyResting.Remove(request.Name);
        _asked[request.Name] = ctx.Now + TimeSpan.FromMinutes(5);
        return true;
    }

    public IEnumerable<string> CommandHelp => ["buddybuff : buffs the buddies now"];

    public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
    {
        if (!verb.Equals("buddybuff", StringComparison.OrdinalIgnoreCase)) return false;
        ForceBuddyBuff();
        reply("Buffing buddies...");
        return true;
    }

    private readonly Dictionary<(string Buddy, string Family), DateTime> _lastCast = new();
    private readonly Dictionary<string, DateTime> _buddyResting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, string), DateTime> _skipUntil = new();

    public override void Attach(BotContext ctx) =>
        SpellQueue.For(ctx).CastFinished += (req, result) => { if (req.Source == Name) OnCastFinished(ctx, req, result); };

    public override void Background(BotContext ctx) => SpellQueue.For(ctx).Update();

    /// <summary>LifeTank's ForceBuddyBuff: every buddy buff again now.</summary>
    public void ForceBuddyBuff()
    {
        _lastCast.Clear();
        _skipUntil.Clear();
        _buddyResting.Clear();
    }

    /// <summary>When <paramref name="buddy"/> last got <paramref name="family"/>, if this session.</summary>
    public DateTime? LastCast(string buddy, string family) => _lastCast.TryGetValue((Key(buddy), Key(family)), out var t) ? t : null;

    private static string Key(string s) => s.Trim().ToLowerInvariant();

    /// <summary>The buddy players in sight and in range.</summary>
    public IEnumerable<WorldObject> BuddiesInRange(BotContext ctx)
    {
        var host = ctx.Host;
        foreach (var gone in _asked.Where(p => ctx.Now >= p.Value).Select(p => p.Key).ToList()) _asked.Remove(gone);
        var names = (Settings.EnableBuffBuddy ? Settings.Buddies : []).Concat(_asked.Keys).Select(Key).Where(n => n.Length > 0).ToHashSet();
        return host.Objects.Where(o => o.IsPlayer && o.Guid != host.PlayerGuid && names.Contains(Key(o.Name))
            && !(_buddyResting.TryGetValue(o.Name, out var until) && ctx.Now < until)
            && Belongings.FromMe(host, o) <= Settings.BuddyRange);
    }

    /// <summary>The casts due now: each buddy in range, each buff whose interval has passed.</summary>
    public IEnumerable<SpellRequest> Due(BotContext ctx)
    {
        var host = ctx.Host;
        var catalog = SpellCatalog.For(host);
        var interval = TimeSpan.FromMinutes(Math.Max(1, Settings.BuddyRebuffInterval));
        foreach (var buddy in BuddiesInRange(ctx))
            foreach (var family in Settings.BuddyBuffs.Where(f => !string.IsNullOrWhiteSpace(f)))
            {
                var key = (Key(buddy.Name), Key(family));
                if (_skipUntil.TryGetValue(key, out var skip) && ctx.Now < skip) continue;
                if (_lastCast.TryGetValue(key, out var last) && ctx.Now - last < interval) continue;
                if (catalog.Best(family, host.Spellbook, Settings.BuddySpellsLevel, self: false, SpellLimits.For(host)) is not { } spell) continue;
                yield return new SpellRequest(spell, buddy.Guid, Name, buddy.Name) { Tag = family };
            }
    }

    public override bool WantsControl(BotContext ctx) => ctx.Macro.Mode != MacroMode.Survive && Due(ctx).Any();

    public override void Begin(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        queue.Clear(Name);
        foreach (var r in Due(ctx)) queue.Enqueue(r);
        ctx.Log(this, $"Buffing buddies: {queue.Count(Name)} to cast");
    }

    public override void End(BotContext ctx, bool interrupted)
    {
        var queue = SpellQueue.For(ctx);
        if (interrupted) queue.Abandon(Name);
        else queue.Clear(Name);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || ctx.Busy) return BotStatus.Running;
        while (queue.Peek(Name) is { } next)
        {
            // Out of sight or range now: leave it for the next cycle (GoBuddyRebuff's range check).
            var buddy = next.Target is { } g ? ctx.Host.Find(g) : null;
            if (buddy is null || Belongings.FromMe(ctx.Host, buddy) > Settings.BuddyRange)
            {
                queue.Remove(next);
                continue;
            }
            if (queue.TryCast(next)) ctx.Log(this, "Casting " + next.Describe(), BotLogLevel.Action);
            return BotStatus.Running;
        }
        foreach (var r in Due(ctx)) queue.Enqueue(r);
        return queue.Count(Name) > 0 ? BotStatus.Running : BotStatus.Done;
    }

    private void OnCastFinished(BotContext ctx, SpellRequest req, ActionResult result)
    {
        string buddy = req.TargetName ?? "";
        var key = (Key(buddy), Key(req.Tag as string ?? req.Spell.Name));
        if (result.Success)
        {
            _lastCast[key] = ctx.Now;
            return;
        }
        switch (result.Failure)
        {
            case CastFailure.OutOfRange:
            case CastFailure.TargetMissing:
                _buddyResting[buddy] = ctx.Now + TimeSpan.FromSeconds(30);
                ctx.Log(this, $"{buddy} is out of reach", BotLogLevel.Warning);
                break;
            case CastFailure.MissingComponents:
                // Now that the server is known to want them, a lower level may do.
                if (SpellCatalog.For(ctx.Host).Best(req.Tag as string ?? "", ctx.Host.Spellbook, Settings.BuddySpellsLevel, self: false,
                    SpellLimits.For(ctx.Host)) is not { } lower || lower.Id == req.Spell.Id) _skipUntil[key] = ctx.Now + TimeSpan.FromMinutes(5);
                ctx.Log(this, $"{req.Spell.Name}: missing components", BotLogLevel.Warning);
                break;
        }
    }
}
