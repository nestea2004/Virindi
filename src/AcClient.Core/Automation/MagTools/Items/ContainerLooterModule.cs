using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World;

namespace AcClient.Core.Automation.MagTools.Items;

public sealed class ContainerLooterSettings
{
    /// <summary>Loot corpses you open, by the profile.</summary>
    public bool AutoLootCorpses { get; set; }
    /// <summary>Take everything from your own corpse when you open it.</summary>
    public bool AutoLootMyCorpses { get; set; }
    /// <summary>Loot chests, vaults and reliquaries you open, by the profile.</summary>
    public bool AutoLootChests { get; set; }
    /// <summary>Also take what the profile marks Salvage.</summary>
    public bool LootSalvage { get; set; } = true;
    /// <summary>Use LifeTank's VTank loot profile (Loot page) when it has one; else <see cref="ProfilePath"/>.</summary>
    public bool UseLifeTankProfile { get; set; } = true;
    public string ProfilePath { get; set; } = "";
}

/// <summary>
/// Loots what you open yourself (after Mag-Tools by Mag-nus): a corpse, a chest, a vault or a
/// reliquary (never "Storage"), by a VTank profile, while LifeTank isn't running; while it
/// runs, its own looter does the corpses and this only the chests. Items the profile can't judge are appraised first; Keep and Keep Up To
/// items (and Salvage, if allowed) go to the main pack; your own corpse is emptied completely.
/// It reuses LifeTank's profile and its evaluator rather than keeping a second copy.
/// </summary>
public sealed class ContainerLooterModule : MagToolsFeature<ContainerLooterSettings>
{
    public override string Name => "MagTools.Looter";

    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(0.3);
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan AppraiseWait = TimeSpan.FromSeconds(6);

    private readonly ProfileFile _profile = new();
    private readonly HashSet<string> _skippedNames = new(StringComparer.Ordinal);
    private readonly HashSet<uint> _appraiseSent = new();
    private uint _container;
    private bool _all;
    private DateTime _openedAt;
    private DateTime _next;
    private uint _working;
    private DateTime _workingSince;

    /// <summary>The container being looted, or 0.</summary>
    public uint Container => _container;
    public string Status { get; private set; } = "";

    /// <summary>
    /// A meta turned on UtilityBelt's chest looting (Looter.EnableChests): whatever container it opens
    /// is looted by LifeTank's profile while the macro runs. Not kept with the settings.
    /// </summary>
    public bool ChestsForMeta { get; set; }

    public override bool Enabled => Settings.AutoLootCorpses || Settings.AutoLootMyCorpses || Settings.AutoLootChests || ChestsForMeta;

    // With the macro running a chest is worked through before the character walks on.
    public override MacroState State => MacroState.Loot;
    public override int Priority => 51;
    public override bool WantsControl(BotContext ctx) => ctx.Engine.Running && _container != 0;
    public override BotStatus Tick(BotContext ctx) => _container != 0 ? BotStatus.Running : BotStatus.Done;

    /// <summary>What a container is to the looter: null to leave it, else whether to take everything.</summary>
    public bool? Wants(IBotHost host, WorldObject container, bool running = false)
    {
        string name = container.Name;
        if (name == "Storage") return null;
        if (running) return !LootModule.IsCorpse(container) && (ChestsForMeta || Chest(name)) ? false : null;
        string mine = "Corpse of " + (host.Player?.Name ?? "\0");
        if (name == mine) return Settings.AutoLootMyCorpses ? true : null;
        if (LootModule.IsCorpse(container)) return Settings.AutoLootCorpses ? false : null;
        return Chest(name) ? false : null;
    }

    private bool Chest(string name) => Settings.AutoLootChests && (name.Contains("Chest") || name.Contains("Vault") || name.Contains("Reliquary"));

    private VTankLootEvaluator? Evaluator(BotContext ctx)
    {
        if (Settings.UseLifeTankProfile && ctx.TryModule<LootModule>() is { } lt && lt.Settings.UseVTankProfile && !string.IsNullOrWhiteSpace(lt.Settings.VTankProfilePath))
            return _profile.For(lt.Settings.VTankProfilePath);
        return _profile.For(Settings.ProfilePath);
    }

    public override void Background(BotContext ctx)
    {
        // LifeTank's looter does the corpses while it runs; chests are done here either way.
        bool running = ctx.Engine.Running;
        if (running && (ctx.Engine.Paused || ctx.TryModule<LootModule>()?.Settings.EnableLooting != true)) { _container = 0; return; }
        if (ctx.Now < _next) return;
        var open = ctx.Host.ItemsOpenGroundContainers;
        if (_container != 0 && !open.Any(c => c.Guid == _container)) _container = 0;
        if (_container == 0)
        {
            foreach (var c in open)
                if (Wants(ctx.Host, c, running) is { } all) { Begin(ctx, c, all); break; }
            if (_container == 0) return;
        }
        if (ctx.Busy) return;
        var items = ctx.Host.LootItemsIn(_container);
        if (items.Count == 0) return;
        var vt = _all ? null : Evaluator(ctx);
        if (!_all && vt is null) { Status = _profile.Error ?? "No loot profile"; _container = 0; return; }
        if (vt is not null) ItemProfiles.Prepare(ctx.Host, vt);
        bool final = ctx.Now - _openedAt > AppraiseWait;
        bool waiting = false;
        foreach (var item in items)
        {
            if (_skippedNames.Contains(item.Name)) continue;
            if (vt is not null)
            {
                var d = vt.Decide(ItemProfiles.Item(ctx.Host, item), final);
                if (d.NeedsAppraisal)
                {
                    waiting = true;
                    if (_appraiseSent.Add(item.Guid)) ctx.Host.Appraise(item.Guid);
                    continue;
                }
                if (!Takes(d.Action)) continue;
            }
            if (!Working(ctx, item)) continue;
            ctx.Host.MoveItem(item.Guid, ctx.Host.PlayerGuid ?? 0);
            _next = ctx.Now + Spacing;
            return;
        }
        if (waiting) return;
        if (ctx.Host.Find(_container) is { } done && !LootModule.IsCorpse(done)) ctx.Host.Notify("[Mag-Tools] No more lootable items found.");
        Status = "Done with " + (ctx.Host.Find(_container)?.Name ?? "the container");
        _container = 0;
        _next = ctx.Now + TimeSpan.FromSeconds(2);
    }

    public bool Takes(VTankLootAction action) => action switch
    {
        VTankLootAction.Keep or VTankLootAction.KeepUpTo => true,
        VTankLootAction.Salvage => Settings.LootSalvage,
        _ => false,
    };

    private void Begin(BotContext ctx, WorldObject container, bool all)
    {
        _container = container.Guid;
        _all = all;
        _openedAt = ctx.Now;
        _skippedNames.Clear();
        _appraiseSent.Clear();
        _working = 0;
        Status = "Looting " + container.Name;
        ctx.Log(this, Status);
    }

    private bool Working(BotContext ctx, WorldObject item)
    {
        if (_working != item.Guid) { _working = item.Guid; _workingSince = ctx.Now; return true; }
        if (ctx.Now - _workingSince <= GiveUpAfter) return true;
        _skippedNames.Add(item.Name);
        ctx.Log(this, $"{item.Name} won't come: leaving it", BotLogLevel.Warning);
        return false;
    }
}
