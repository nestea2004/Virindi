using AcClient.Core.Messages;
using AcClient.Core.World;

namespace AcClient.Core.Automation.Buffs;

public sealed class ScrollSettings
{
    /// <summary>Read carried scrolls of spells not yet in the spellbook, to learn them.</summary>
    public bool LearnScrolls { get; set; }
}

/// <summary>
/// Learns unknown scrolls: when nothing more pressing wants the turn, reads (uses) a carried scroll
/// whose spell isn't in the spellbook yet, then waits for the spell to arrive. A scroll that
/// doesn't teach its spell (too little skill, the server says no) is passed over from then on, so
/// it isn't read again and again. The scroll itself goes when read, as the server does.
/// </summary>
public sealed class ScrollModule : BotModule<ScrollSettings>
{
    public override string Name => "Scrolls";
    public override MacroState State => MacroState.LearnScrolls;
    /// <summary>Just below combat (never mid-fight), above navigation: between fights.</summary>
    public override int Priority => 39;
    public override bool Enabled => Settings.LearnScrolls;

    private const double ReadTime = 5, CheckInterval = 3;

    private readonly HashSet<uint> _passedOver = new();
    private DateTime _nextCheck, _giveUpAt;
    private WorldObject? _reading;
    private uint _spell;
    private bool _answered;

    /// <summary>Spells learned from scrolls since the engine started.</summary>
    public int Learned { get; private set; }

    public override void Attach(BotContext ctx) => ctx.Host.UseDone += _ => { if (_reading is not null) _answered = true; };

    /// <summary>The spell a scroll teaches; 0 when it isn't a scroll.</summary>
    public static uint SpellOf(WorldObject o) =>
        (o.Type & ItemType.Writable) != 0 || o.Name.Contains("Scroll", StringComparison.OrdinalIgnoreCase) ? o.Details.SpellId : 0u;

    /// <summary>The next scroll worth reading: carried, a spell not known, not passed over.</summary>
    public WorldObject? NextScroll(BotContext ctx) =>
        ctx.Host.LootCarried().FirstOrDefault(o => SpellOf(o) is var s and not 0
            && !ctx.Host.Spellbook.Knows(s) && !_passedOver.Contains(o.Guid));

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Busy || ctx.Now < _nextCheck) return false;
        _nextCheck = ctx.Now + TimeSpan.FromSeconds(CheckInterval);
        return NextScroll(ctx) is not null;
    }

    public override void Begin(BotContext ctx)
    {
        _reading = null;
        _answered = false;
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_reading is null)
        {
            if (ctx.Busy) return BotStatus.Running;
            if (NextScroll(ctx) is not { } scroll) return BotStatus.Done;
            _reading = scroll;
            _spell = SpellOf(scroll);
            _answered = false;
            _giveUpAt = ctx.Now + TimeSpan.FromSeconds(ReadTime);
            ctx.Log(this, $"Reading {scroll.Name} to learn it", BotLogLevel.Action);
            ctx.Host.SetCombatMode(CombatMode.NonCombat);
            ctx.Host.Use(scroll.Guid);
            return BotStatus.Running;
        }

        if (ctx.Host.Spellbook.Knows(_spell))
        {
            Learned++;
            ctx.Log(this, $"Learned the spell from {_reading.Name}", BotLogLevel.Action);
            return Next();
        }
        // The server answered (or never did) and the spell didn't come: leave this scroll be.
        if (ctx.Now >= _giveUpAt || (_answered && ctx.Now >= _giveUpAt - TimeSpan.FromSeconds(ReadTime - 2)))
        {
            _passedOver.Add(_reading.Guid);
            ctx.Log(this, $"Couldn't learn from {_reading.Name} (not enough skill?): leaving it", BotLogLevel.Warning);
            return Next();
        }
        return BotStatus.Running;

        BotStatus Next()
        {
            _reading = null;
            _answered = false;
            return BotStatus.Running; // the next scroll, if any, on the next tick
        }
    }
}
