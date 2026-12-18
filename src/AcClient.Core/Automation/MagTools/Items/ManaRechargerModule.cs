using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.MagTools.Items;

public sealed class ManaRechargerSettings
{
    /// <summary>Recharge when the game says a worn item is low on mana (Mag-Tools' "Auto Recharge").</summary>
    public bool AutoRecharge { get; set; }
}

/// <summary>
/// Refills worn items' mana (after Mag-Tools by Mag-nus): a mana stone holding mana is used on
/// oneself, which spreads its mana over what is worn; with none, the smallest mana charge goes.
/// Stones are appraised first, since what they hold is only known from a fresh appraisal. It
/// starts when "Your ... is low on Mana." appears (with <see cref="ManaRechargerSettings.AutoRecharge"/>)
/// or by <see cref="Start"/>, and stops when a stone gives its mana or nothing is left to use.
/// </summary>
public sealed class ManaRechargerModule : MagToolsFeature<ManaRechargerSettings>
{
    public override string Name => "MagTools.ManaRecharger";

    /// <summary>How long one attempt with an item is given before trying another.</summary>
    public static readonly TimeSpan SwitchAfter = TimeSpan.FromSeconds(5);
    /// <summary>Between two uses of the same item, and between appraisal requests.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1.5);
    /// <summary>Gives up after this long.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Dictionary<uint, DateTime> _appraisedAt = new();
    private DateTime _started;
    private uint _lastItem;
    private DateTime _lastAttempt;
    private DateTime _nextAppraise;
    private BotContext? _ctx;

    public bool Running { get; private set; }

    public override void Attach(BotContext ctx)
    {
        _ctx = ctx;
        ctx.Host.Chat += OnChat;
        ctx.Host.LootAppraised += a => _appraisedAt[a.Guid] = ctx.Now;
    }

    /// <summary>True for "Your Gold Ring is low on Mana." and not for someone saying it.</summary>
    public static bool IsLowManaWarning(ChatLine line) =>
        line.Type is not (ChatMessageType.Speech or ChatMessageType.Tell or ChatMessageType.Channel or ChatMessageType.Emote)
        && line.Text.Contains("Your", StringComparison.Ordinal) && line.Text.Contains(" is low on Mana.", StringComparison.Ordinal);

    private void OnChat(ChatLine line)
    {
        if (_ctx is null) return;
        if (Running && line.Text.Contains("The Mana Stone gives", StringComparison.Ordinal)) { Stop(_ctx, "done"); return; }
        if (Settings.AutoRecharge && IsLowManaWarning(line)) Start(_ctx);
    }

    public void Start(BotContext ctx)
    {
        if (Running) return;
        Running = true;
        _started = ctx.Now;
        _lastItem = 0;
        _lastAttempt = default;
        ctx.Log(this, "Recharging worn items' mana");
    }

    public void Stop(BotContext ctx, string why)
    {
        if (!Running) return;
        Running = false;
        ctx.Log(this, "Mana recharge: " + why);
    }

    public override void Background(BotContext ctx)
    {
        if (!Running || ctx.Busy || ctx.Host.PlayerGuid is not { } me) return;
        if (ctx.Now - _started > Timeout) { Stop(ctx, "gave up"); return; }
        var carried = ctx.Host.LootCarried();
        var stones = carried.Where(o => IsManaItem(o) && o.Name.Contains("Mana Stone", StringComparison.OrdinalIgnoreCase)).ToList();

        // A stone appraised since we started, holding mana.
        foreach (var stone in stones)
            if (Fresh(stone.Guid) && Mana(ctx.Host.LootAppraisal(stone.Guid)) > 0)
            {
                TryUse(ctx, stone, me);
                return;
            }
        // Stones not yet looked at: appraise them, one at a time.
        if (stones.FirstOrDefault(s => !Fresh(s.Guid)) is { } unknown)
        {
            if (ctx.Now >= _nextAppraise)
            {
                ctx.Host.Appraise(unknown.Guid);
                _nextAppraise = ctx.Now + Spacing;
            }
            return;
        }
        // Else the smallest mana charge.
        var charge = carried.Where(o => IsManaItem(o) && o.Name.Contains("Mana Charge", StringComparison.OrdinalIgnoreCase))
            .OrderBy(o => Mana(ctx.Host.LootAppraisal(o.Guid))).FirstOrDefault();
        if (charge is null) { Stop(ctx, "no charged mana stones or mana charges carried"); return; }
        TryUse(ctx, charge, me);
    }

    private bool Fresh(uint guid) => _appraisedAt.TryGetValue(guid, out var at) && at >= _started;

    private void TryUse(BotContext ctx, WorldObject item, uint me)
    {
        if (item.Guid != _lastItem && ctx.Now - _lastAttempt < SwitchAfter) return;
        if (item.Guid == _lastItem && ctx.Now - _lastAttempt < Spacing) return;
        _lastItem = item.Guid;
        _lastAttempt = ctx.Now;
        ctx.Host.UseWithTarget(item.Guid, me);
        ctx.Log(this, $"Using {item.Name} on myself", BotLogLevel.Action);
    }

    public static bool IsManaItem(WorldObject o) => (o.Type & ItemType.ManaStone) != 0;

    public static int Mana(ItemAppraisal? a) => a?.Int(Prop.Int.ItemCurMana) ?? 0;
}
