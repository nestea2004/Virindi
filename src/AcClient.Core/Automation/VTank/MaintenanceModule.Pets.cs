using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.VTank;

public sealed partial class MaintenanceModule
{
    private const uint SpiritClass = 49485;
    private uint _device;
    private int _requestedLimit;
    private DateTime _nextRefill, _nextInspect;
    private readonly Dictionary<uint, DateTime> _inspected = [];
    private readonly Dictionary<uint, int> _sentAtCharges = [];

    private (uint Spirit, uint Device)? _pendingRefill;
    public override void Attach(BotContext ctx)
    {
        SpellQueue.For(ctx).UseFinished += (item, result) =>
        {
            if (_pendingRefill is not { } pending || item != pending.Spirit) return;
            _pendingRefill = null;
            if (result.Success || result.Text == "no answer") return;
            _sentAtCharges.Remove(pending.Device);
            _nextRefill = ctx.Now.AddSeconds(30);
            ctx.Log(this, "Pet refill refused. Waiting 30 seconds before retrying.", BotLogLevel.Warning);
        };
    }

    private static int? Charges(IBotHost host, WorldObject item) =>
        item.Details.Structure ?? host.BuffsAppraisal(item.Guid)?.Int(Prop.Int.Structure);

    private static bool IsSpirit(WorldObject item) => item.WeenieClassId == SpiritClass ||
        item.WeenieClassId == 0 && item.Name.Equals("Encapsulated Spirit", StringComparison.OrdinalIgnoreCase);

    private int RefillThreshold(BotContext ctx)
    {
        if (!Settings.SummonPets || Settings.PetDevices.Count == 0 || ctx.Now < _nextRefill ||
            (Settings.PetRefillNormal < 0 && Settings.PetRefillIdle < 0)) return -1;
        var fighting = ctx.Engine.State == MacroState.Combat ||
            ctx.TryModule<CombatModule>() is { Enabled: true } combat &&
            (combat.Target != null || combat.Targets.AnyTarget(ctx.Host.Objects, ctx.Host.Player, ctx.Now));
        if (fighting) return Settings.PetRefillNormal;
        return ctx.Engine.State == MacroState.Idle ? Settings.PetRefillIdle : -1;
    }

    private bool NeedsSpirit(BotContext ctx, WorldObject device, int threshold, bool inspect)
    {
        var host = ctx.Host;
        if (threshold < 0 || !Settings.PetDevices.Contains(device.Name, StringComparer.OrdinalIgnoreCase)
            || !Belongings.IsMine(host, device) || Belongings.IsWorn(host, device) || IsSpirit(device)) return false;
        var current = Charges(host, device);
        var max = device.Details.MaxStructure ?? host.BuffsAppraisal(device.Guid)?.Int(Prop.Int.MaxStructure);
        if (current == null)
        {
            if (inspect && ctx.Now >= _nextInspect && ctx.Now >= _inspected.GetValueOrDefault(device.Guid))
            {
                _inspected[device.Guid] = ctx.Now.AddSeconds(30);
                _nextInspect = ctx.Now.AddSeconds(1);
                host.Appraise(device.Guid);
            }
            return false;
        }
        // Do not spend another spirit based on a stale reading, even after a use-done event.
        if (_sentAtCharges.TryGetValue(device.Guid, out int sent))
        {
            if (current <= sent) return false;
            _sentAtCharges.Remove(device.Guid);
        }
        return current >= 0 && current < (max ?? 50) && current <= threshold;
    }

    // A refill can consume the final spirit. Remember the confirmation even if no more spirits are carried.
    private void ObserveRefill(BotContext ctx)
    {
        if (_sentAtCharges.Count == 0) return;
        foreach (var (guid, sent) in _sentAtCharges)
            if (ctx.Host.Find(guid) is not { } target || Charges(ctx.Host, target) > sent)
                _sentAtCharges.Remove(guid);
    }

    private bool PrepareRefill(BotContext ctx)
    {
        int threshold = RefillThreshold(ctx);
        if (threshold < 0) return false;
        var host = ctx.Host;
        var spirit = Belongings.Items(host).FirstOrDefault(o => IsSpirit(o) && !Belongings.IsWorn(host, o));
        if (spirit == null) return false;
        var next = Belongings.Items(host).Where(o => NeedsSpirit(ctx, o, threshold, true))
            .MinBy(o => Charges(host, o));
        if (next == null) return false;
        _item = spirit.Guid;
        _device = next.Guid;
        _requestedLimit = threshold;
        _action = ActionKind.Refill;
        return true;
    }

    private BotStatus Refill(BotContext ctx, WorldObject spirit)
    {
        if (IsSpirit(spirit) && ctx.Host.Find(_device) is { } device &&
            Settings.SummonPets && NeedsSpirit(ctx, device, _requestedLimit, false) &&
            Charges(ctx.Host, device) is int charges &&
            SpellQueue.For(ctx).TryUse(spirit.Guid, target: device.Guid, source: Name))
        {
            _pendingRefill = (spirit.Guid, device.Guid);
            _sentAtCharges[device.Guid] = charges;
            _nextRefill = ctx.Now.AddSeconds(3);
            ctx.Log(this, $"Refilling {device.Name} at {charges} charges.", BotLogLevel.Action);
        }
        return BotStatus.Done;
    }
}
