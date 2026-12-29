using AcClient.Core.Automation.Buffs;
using AcClient.Core.World;

namespace AcClient.Core.Automation.VTank;

public sealed class ComponentSettings
{
    public bool SplitPeas { get; set; }
    public int Critical { get; set; }
    public int Normal { get; set; }
    public int Idle { get; set; }
    public List<string> Components { get; set; } = [];
}

/// <summary>Use a splitting tool on one explicitly requested component's pea, then await inventory.</summary>
public sealed class ComponentModule : BotModule<ComponentSettings>
{
    public override MacroState State => MacroState.Idle;
    private int _priority = 1;
    public override int Priority => _priority;
    public override bool Enabled => Settings.SplitPeas;
    private DateTime _scan;
    private (uint Tool, uint Pea, string Name, int Count)? _plan;
    private readonly Dictionary<string, (int Count, DateTime When)> _sent = new(StringComparer.OrdinalIgnoreCase);

    public override void Attach(BotContext ctx)
    {
        ctx.Engine.Loaded += () => { _plan = null; _scan = default; _sent.Clear(); };
    }

    public override void Background(BotContext ctx)
    {
        if (!Enabled || ctx.Busy) { _plan = null; return; }
        if (ctx.Now < _scan) return;
        _plan = null;
        _scan = ctx.Now.AddSeconds(1);
        if (Settings.Components.Count == 0 || ctx.Host.LootFreeSlots < 1) return;
        var pack = ctx.Host.LootCarried().Where(o => o.WielderId == 0).ToList();
        var tool = pack.FirstOrDefault(o => o.Name is "Pea Splitting Tool" or "Splitting Tool");
        if (tool == null) return;
        foreach (string name in Settings.Components)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            int count = pack.Where(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .Sum(o => Math.Max(1, o.Details.StackSize ?? 1));
            if (_sent.TryGetValue(name, out var sent) && count <= sent.Count && ctx.Now < sent.When.AddSeconds(30)) continue;
            int level = count < Settings.Critical ? 105 : count < Settings.Normal ? 59 :
                count < Settings.Idle && ctx.Engine.Current == null ? 1 : 0;
            if (level == 0 || _plan != null && level <= _priority) continue;
            string shortName = name;
            foreach (var suffix in new[] { " Scarab", " Taper", " Talisman" })
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) shortName = name[..^suffix.Length];
            var pea = pack.FirstOrDefault(o => o.Name.Equals(name + " Pea", StringComparison.OrdinalIgnoreCase)
                || o.Name.Equals(shortName + " Pea", StringComparison.OrdinalIgnoreCase));
            if (pea == null) continue;
            _priority = level;
            _plan = (tool.Guid, pea.Guid, name, count);
        }
    }

    public override bool WantsControl(BotContext ctx) => _plan.HasValue && !ctx.Busy;

    public override BotStatus Tick(BotContext ctx)
    {
        var plan = _plan;
        _plan = null;
        if (!Enabled || plan is not { } p || ctx.Busy || !Settings.Components.Contains(p.Name) ||
            !ctx.Host.LootIsCarried(p.Tool) ||
            !ctx.Host.LootIsCarried(p.Pea) || ctx.Host.LootFreeSlots < 1) return BotStatus.Done;
        _sent[p.Name] = (p.Count, ctx.Now);
        ctx.Host.UseWithTarget(p.Tool, p.Pea);
        ctx.Wait(TimeSpan.FromSeconds(1));
        ctx.Log(this, "Splitting a pea for " + p.Name, BotLogLevel.Action);
        return BotStatus.Done;
    }
}
