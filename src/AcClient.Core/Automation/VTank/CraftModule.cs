using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Loot;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Messages;
using AcClient.Core.World;

namespace AcClient.Core.Automation.VTank;

public sealed class CraftSettings
{
    public bool AutoCraftItems { get; set; }
    public Dictionary<string, int> Counts { get; set; } = [];
}

/// <summary>One direct, named recipe at a time, only while idle. No recursive consumption of ingredients.</summary>
public sealed class CraftModule : BotModule<CraftSettings>
{
    internal static readonly string[] Categories =
        ["HealthKits", "StamKits", "ManaKits", "HealthFood", "StamFood", "ManaFood"];
    internal sealed record Recipe(string Source, string Target, string Product, int Skill, int Difficulty);
    private List<Recipe> _recipes = [];
    private string _loaded = "";
    private DateTime _next;
    private (string Product, int Count, DateTime Started)? _pending;
    private readonly Dictionary<uint, DateTime> _asked = [];

    public override MacroState State => MacroState.Craft;
    public override int Priority => 1;
    public override bool Enabled => Settings.AutoCraftItems;

    public override void Attach(BotContext ctx)
    {
        ctx.Engine.StateChanged += () =>
        {
            if (!ctx.Engine.Running) Reset();
        };
        ctx.Engine.Loaded += Reset;
    }

    private void Reset()
    {
        _next = default;
        _asked.Clear();
        _pending = null;
        _loaded = "";
    }

    /// <summary>VTank's game database, in its folder: read there, never copied.</summary>
    internal static string DatabasePath(BotContext ctx) =>
        Path.Combine(ctx.TryModule<MetaModule>()?.Settings.Folder ?? new MetaSettings().Folder, "gameinfodb.ugd");

    internal static List<Recipe> ReadRecipes(string path)
    {
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new FormatException("Game database exceeds 8 MiB.");
        var reader = new MetaReader(File.ReadAllBytes(path));
        if (!int.TryParse(reader.Line(), out int tables) || tables is < 1 or > 128)
            throw new FormatException("Invalid game database table count.");
        MetaTable? t = null;
        for (int index = 0; index < tables; index++)
        {
            string name = reader.Line();
            var table = reader.ReadTable();
            if (name == "CraftInteractions") { t = table; break; }
        }
        if (t == null) throw new FormatException("Missing CraftInteractions.");
        List<Recipe> recipes = [];
        for (int i = 0; i < t.Rows.Count; i++)
        {
            string Field(string key) => t.Get(i, key)?.Text.Trim() ?? "";
            string source = Field("UseItem1"), target = Field("UseItem2"), result = Field("ResultItem");
            if (source.Length == 0 || target.Length == 0 || result.Length == 0 ||
                !int.TryParse(Field("ReqSkill"), out int skill) || !int.TryParse(Field("ReqDiff"), out int diff) ||
                skill < 0 || diff < 0) continue;
            recipes.Add(new(source, target, result, skill, diff));
        }
        return recipes;
    }

    public override bool WantsControl(BotContext ctx) => ctx.Now >= _next && !ctx.Busy &&
        ctx.Macro.Mode == MacroMode.Normal && ctx.Engine.Current == null &&
        CombatStances.ModeOf(ctx.Host.CombatStance) == CombatMode.NonCombat &&
        Settings.Counts.Values.Any(n => n > 0);

    public override BotStatus Tick(BotContext ctx)
    {
        _next = ctx.Now.AddSeconds(2);
        if (!Enabled || ctx.Busy || ctx.Host.PlayerGuid == null || ctx.Host.LootFreeSlots <= 0) return BotStatus.Done;
        string path = DatabasePath(ctx);
        if (path != _loaded)
        {
            _loaded = path;
            _recipes = [];
            try { _recipes = ReadRecipes(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                ctx.Log(this, $"Crafting disabled until restart. {ex.Message}", BotLogLevel.Warning);
            }
        }
        if (_recipes.Count == 0) return BotStatus.Done;
        var carried = ctx.Host.LootCarried();
        int Count(string name) => carried.Where(o => Same(o.Name, name)).Sum(o => Math.Max(1, o.Details.StackSize ?? 1));
        if (_pending is { } pending)
        {
            if (Count(pending.Product) <= pending.Count)
            {
                if ((ctx.Now - pending.Started).TotalSeconds >= 30)
                {
                    ctx.Log(this, $"No {pending.Product} received. Crafting paused until macro restart.", BotLogLevel.Warning);
                    _next = DateTime.MaxValue;
                }
                return BotStatus.Done;
            }
            _pending = null;
        }
        var heal = ctx.TryModule<HealingModule>()?.Settings;
        var rest = ctx.TryModule<RestamModule>()?.Settings;
        List<string>?[] supplies = [heal?.HealItems, rest?.StamKits, rest?.ManaKits, heal?.EmergItems, rest?.StamItems, rest?.ManaItems];
        var worn = ctx.Host.LootEquipped.Select(e => e.Item.Guid).ToHashSet();
        WorldObject? Find(string name, uint exclude = 0) => carried.FirstOrDefault(o =>
            o.Guid != exclude && Same(o.Name, name) && !worn.Contains(o.Guid) && o.WielderId == 0 &&
            !o.Details.CanWield && (ctx.Host.LootAppraisal(o.Guid)?.Int(LootItem.RareIdProperty) ?? 0) == 0);

        for (int i = 0; i < Categories.Length; i++)
        {
            int desired = Settings.Counts.GetValueOrDefault(Categories[i]);
            if (desired <= 0 || supplies[i] is not { Count: > 0 } names ||
                names.Distinct(StringComparer.OrdinalIgnoreCase).Sum(Count) >= desired) continue;
            foreach (var name in names)
            foreach (var recipe in _recipes.Where(r => Same(r.Product, name)))
            {
                if (recipe.Difficulty > 0 && (ctx.Host.VTankLootCharacter?.Skill(recipe.Skill, true) ?? 0) < recipe.Difficulty) continue;
                if (Find(recipe.Source) is not { } a || Find(recipe.Target, a.Guid) is not { } b) continue;
                foreach (var input in new[] { a, b })
                {
                    if (ctx.Host.LootAppraisal(input.Guid)?.Success == true) continue;
                    if (_asked.GetValueOrDefault(input.Guid) <= ctx.Now)
                    {
                        _asked[input.Guid] = ctx.Now.AddSeconds(30);
                        ctx.Host.Appraise(input.Guid);
                    }
                    return BotStatus.Done;
                }
                _pending = (recipe.Product, Count(recipe.Product), ctx.Now);
                ctx.Log(this, $"Making {recipe.Product} from {a.Name} and {b.Name}.", BotLogLevel.Action);
                ctx.Host.UseWithTarget(a.Guid, b.Guid);
                ctx.Wait(TimeSpan.FromSeconds(1));
                return BotStatus.Done;
            }
        }
        return BotStatus.Done;
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
