using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Loot;

public sealed class FletcherSettings
{
    public bool EnableFletching { get; set; }
    /// <summary>The arrows (or bolts) fletched and shot, e.g. "Deadly Armor Piercing Arrow".</summary>
    public string ArrowName { get; set; } = "";
    public string ArrowHeadName { get; set; } = "";
    public string ArrowShaftName { get; set; } = "Arrowshaft";
    /// <summary>Fletch when fewer arrows than this are left (carried and equipped together).</summary>
    public int MinArrows { get; set; } = 1;
    /// <summary>Fletching skill needed above the recipe's difficulty (VTank's recipe list); null: any arrowhead is tried.</summary>
    public int? DifficultyMargin { get; set; }
}

/// <summary>
/// LifeTank's clsMacroFletcher: for an archer out of arrows, puts away the bow (peace mode), uses
/// arrowheads on shafts to fletch more and equips them.
/// </summary>
public sealed class FletcherModule : BotModule<FletcherSettings>
{
    public override string Name => "Fletcher";
    public override MacroState State => MacroState.Fletching;
    public override int Priority => 30;
    public override bool Enabled => Settings.EnableFletching;

    private const double SecureTime = 6, CheckInterval = 5;

    private enum Step { DoFletching, Wait, EquipArrow, Complete }

    private Step _step;
    private DateTime _secureUntil, _nextTime, _nextCheck;
    private int _arrowsBefore, _failures;
    private uint? _useResult;

    /// <summary>Arrows fletched since the engine started (LifeTank's ArrowsCount is shots; see the supply counters).</summary>
    public int Fletched { get; private set; }

    public string StepText => _step switch
    {
        Step.DoFletching => "Doing fletching", Step.Wait => "Waiting", Step.EquipArrow => "Equipping arrow", _ => "Fletch complete",
    };

    public override void Attach(BotContext ctx) => ctx.Host.UseDone += e => { if (_step == Step.Wait) _useResult = e; };

    private static bool Valid(string name) => !string.IsNullOrWhiteSpace(name);

    private static int CountCarried(BotContext ctx, string name) =>
        ctx.Host.LootCarried().Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).Sum(o => Math.Max(1, o.Details.StackSize ?? 1));

    private static WorldObject? FindCarried(BotContext ctx, string name) =>
        ctx.Host.LootCarried().Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(o => o.Details.StackSize ?? 1).FirstOrDefault();

    public int ArrowsLeft(BotContext ctx) => Valid(Settings.ArrowName) ? CountCarried(ctx, Settings.ArrowName) : 0;

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Macro.CombatType != CombatType.Archer || ctx.Busy || ctx.Now < _nextCheck) return false;
        _nextCheck = ctx.Now + TimeSpan.FromSeconds(CheckInterval);
        if (!Valid(Settings.ArrowName) || !Valid(Settings.ArrowHeadName) || !Valid(Settings.ArrowShaftName)) return false;
        if (ArrowsLeft(ctx) >= Math.Max(1, Settings.MinArrows)) return false;
        bool can = CountCarried(ctx, Settings.ArrowHeadName) > 0 && CountCarried(ctx, Settings.ArrowShaftName) > 0;
        if (can && TooDifficult(ctx)) return false;
        if (!can) ctx.Log(this, $"Out of fletching components ({CountCarried(ctx, Settings.ArrowHeadName)} {Settings.ArrowHeadName}, {CountCarried(ctx, Settings.ArrowShaftName)} {Settings.ArrowShaftName} left)", BotLogLevel.Warning);
        return can;
    }

    private const int FletchingSkill = 37;
    private string _recipePath = "", _warned = "";
    private List<VTank.CraftModule.Recipe> _recipes = [];

    /// <summary>The recipe asks for more fletching than the character has. An unlisted recipe or unknown skill isn't held back.</summary>
    private bool TooDifficult(BotContext ctx)
    {
        if (Settings.DifficultyMargin is not int margin ||
            ctx.Host.VTankLootCharacter?.Skill(FletchingSkill, true) is not int skill) return false;
        string path = VTank.CraftModule.DatabasePath(ctx);
        if (path != _recipePath)
        {
            _recipePath = path;
            _recipes = [];
            try { _recipes = VTank.CraftModule.ReadRecipes(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                ctx.Log(this, $"Arrowhead difficulty can't be checked. {ex.Message}", BotLogLevel.Warning);
            }
        }
        bool Same(string a, string b) => a.Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
        var recipe = _recipes.FirstOrDefault(r => r.Skill == FletchingSkill && Same(r.Product, Settings.ArrowName) &&
            (Same(r.Source, Settings.ArrowHeadName) && Same(r.Target, Settings.ArrowShaftName) ||
             Same(r.Target, Settings.ArrowHeadName) && Same(r.Source, Settings.ArrowShaftName)));
        if (recipe is null || skill >= recipe.Difficulty + margin) return false;
        string warning = $"{Settings.ArrowHeadName} needs {recipe.Difficulty + margin} fletching, you have {skill}. Not fletching.";
        if (warning != _warned) ctx.Log(this, _warned = warning, BotLogLevel.Warning);
        return true;
    }

    public override void Begin(BotContext ctx)
    {
        _step = Step.DoFletching;
        _failures = 0;
        _secureUntil = ctx.Now + TimeSpan.FromSeconds(SecureTime);
        _nextTime = ctx.Now;
        ctx.Log(this, $"Fletching {Settings.ArrowName} from {Settings.ArrowHeadName} and {Settings.ArrowShaftName}", BotLogLevel.Action);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (ctx.Now > _secureUntil)
        {
            ctx.Log(this, "Fletching took too long, stopping.", BotLogLevel.Warning);
            return BotStatus.Done;
        }
        if (ctx.Now < _nextTime) return BotStatus.Running;
        switch (_step)
        {
            case Step.DoFletching:
            {
                if (ctx.Busy) return BotStatus.Running;
                var head = FindCarried(ctx, Settings.ArrowHeadName);
                var shaft = FindCarried(ctx, Settings.ArrowShaftName);
                if (head is null || shaft is null)
                {
                    ctx.Log(this, "Out of fletching components.", BotLogLevel.Warning);
                    return BotStatus.Done;
                }
                ctx.Host.SetCombatMode(CombatMode.NonCombat);
                _arrowsBefore = ArrowsLeft(ctx);
                _useResult = null;
                ctx.Host.UseWithTarget(head.Guid, shaft.Guid);
                ctx.Wait(TimeSpan.FromSeconds(SecureTime));
                _step = Step.Wait;
                return BotStatus.Running;
            }
            case Step.Wait:
            {
                // Success shows as more arrows (UseDone may come before the new stack does).
                if (ArrowsLeft(ctx) > _arrowsBefore)
                {
                    Fletched += ArrowsLeft(ctx) - _arrowsBefore;
                    ctx.Release();
                    ctx.Log(this, "Fletching successful.");
                    _step = Step.EquipArrow;
                    _nextTime = ctx.Now + TimeSpan.FromSeconds(0.6);
                    return BotStatus.Running;
                }
                if (_useResult is { } error and not 0)
                {
                    ctx.Release();
                    ctx.Log(this, $"Fletching failed: {AcClient.Core.World.Interaction.WeenieErrors.Describe(error)}", BotLogLevel.Warning);
                    if (++_failures > 2) return BotStatus.Done;
                    _step = Step.DoFletching;
                    _secureUntil = ctx.Now + TimeSpan.FromSeconds(SecureTime);
                    _nextTime = ctx.Now + TimeSpan.FromSeconds(1);
                }
                return BotStatus.Running;
            }
            case Step.EquipArrow:
            {
                var equipped = ctx.Host.LootEquipped.Any(e => (e.Location & EquipMask.MissileAmmo) != 0
                    && string.Equals(e.Item.Name, Settings.ArrowName, StringComparison.OrdinalIgnoreCase));
                if (!equipped && FindCarried(ctx, Settings.ArrowName) is { } arrows
                    && !ctx.Host.LootEquipped.Any(e => e.Item.Guid == arrows.Guid))
                    ctx.Host.Wield(arrows.Guid, EquipMask.MissileAmmo);
                _step = Step.Complete;
                _nextTime = ctx.Now + TimeSpan.FromSeconds(1);
                return BotStatus.Running;
            }
            default:
                return BotStatus.Done;
        }
    }
}
