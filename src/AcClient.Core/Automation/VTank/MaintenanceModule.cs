using AcClient.Core.Automation.Buffs;
using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Messages;
using AcClient.Core.World;

namespace AcClient.Core.Automation.VTank;

public sealed class MaintenanceSettings
{
    public bool AutoStack { get; set; }
    public bool AutoCram { get; set; }
    public bool IdlePeaceMode { get; set; }
    public bool UseDispelItems { get; set; }
    public bool SummonPets { get; set; }
    // Both thresholds are inclusive. -1 opts out, 0 refills only empty devices.
    public int PetRefillIdle { get; set; } = -1;
    public int PetRefillNormal { get; set; } = -1;
    public int PetRangeMode { get; set; }
    public double PetCustomRange { get; set; } = 15;
    public int PetMonsterDensity { get; set; } = 1;
    public List<string> PetDevices { get; set; } = [];
    public Dictionary<string, uint> BuffConsumables { get; set; } = new();
    public bool UseBuffConsumables { get; set; }
}

/// <summary>Utility actions take a turn through the same queue as healing and casting.</summary>
public sealed partial class MaintenanceModule : BotModule<MaintenanceSettings>
{
    public override int Priority => 60;
    public override MacroState State => MacroState.Idle;
    private DateTime _dispel, _pet, _check, _gem;
    private uint? _item;
    private enum ActionKind { Dispel, Pet, Buff, Refill }
    private ActionKind _action;

    public override void Background(BotContext ctx)
    {
        SpellQueue.For(ctx).Update();
        ObserveRefill(ctx);
    }

    public override bool WantsControl(BotContext ctx)
    {
        _item = null;
        if (ctx.Busy || ctx.Now < _check || ctx.Macro.Mode != MacroMode.Normal ||
            (!Settings.UseDispelItems && !Settings.SummonPets && !Settings.UseBuffConsumables)) return false;
        _check = ctx.Now.AddSeconds(0.5);
        var h = ctx.Host;
        WorldObject? Find(IEnumerable<string> names) => Belongings.Items(h).FirstOrDefault(o =>
            !Belongings.IsWorn(h, o) && names.Contains(o.Name, StringComparer.OrdinalIgnoreCase));
        if (Settings.UseDispelItems && ctx.Now >= _dispel && h.Enchantments.Snapshot().Any(e =>
            !e.Spell.IsCooldown && h.BuffsSpellTable.TryGetValue(e.Spell.SpellId, out var s) &&
            !s.IsBeneficial && s.Name.Contains("Vulnerability", StringComparison.OrdinalIgnoreCase)) &&
            Find(["Gem of Stillness", "Condensed Dispel Potion"]) is { } dispel)
        {
            _item = dispel.Guid;
            _action = ActionKind.Dispel;
            return true;
        }
        if (PrepareRefill(ctx)) return true;
        if (Settings.SummonPets && Settings.PetDevices.Count > 0 && ctx.Now >= _pet &&
            ctx.TryModule<CombatModule>() is { Enabled: true } combat &&
            !h.Objects.Any(o => o.IsInWorld && o.Details.PetOwner == h.PlayerGuid))
        {
            double range = Settings.PetRangeMode == 1 ? Settings.PetCustomRange : combat.Targets.AttackRange();
            int count = h.Objects.Count(o => combat.Targets.IsValidTarget(o, h.PlayerGuid, ctx.Now) &&
                combat.Targets.MonsterEnabled(o) && Belongings.FromMe(h, o) <= range);
            if (count >= Math.Max(1, Settings.PetMonsterDensity) && Belongings.Items(h).FirstOrDefault(o =>
                !Belongings.IsWorn(h, o) && Settings.PetDevices.Contains(o.Name, StringComparer.OrdinalIgnoreCase) &&
                Charges(h, o) is not 0) is { } pet)
            {
                _item = pet.Guid;
                _action = ActionKind.Pet;
                return true;
            }
        }
        if (Settings.UseBuffConsumables && ctx.Now >= _gem &&
            ctx.TryModule<RebuffModule>() is { Settings.EnableBuffing: true } rebuff && !rebuff.Fighting(ctx))
        {
            foreach (var (name, id) in Settings.BuffConsumables)
            {
                if (!h.BuffsSpellTable.TryGetValue(id, out var s) || !s.IsBeneficial ||
                    rebuff.Remaining(ctx, s) is not null || Find([name]) is not { } gem) continue;
                _item = gem.Guid;
                _action = ActionKind.Buff;
                return true;
            }
        }
        return false;
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_item is not { } guid || ctx.Host.Find(guid) is not { } item ||
            !Belongings.IsMine(ctx.Host, item) || Belongings.IsWorn(ctx.Host, item)) return BotStatus.Done;
        if (_action == ActionKind.Refill) return Refill(ctx, item);
        if (SpellQueue.For(ctx).TryUse(guid, source: Name))
        {
            if (_action == ActionKind.Pet) _pet = ctx.Now.AddSeconds(30);
            else if (_action == ActionKind.Dispel) _dispel = ctx.Now.AddSeconds(15);
            else _gem = ctx.Now.AddSeconds(30);
            ctx.Log(this, "Using " + item.Name, BotLogLevel.Action);
        }
        return BotStatus.Done;
    }
}

/// <summary>Use idle time for one pack action, then wait for the inventory update.</summary>
public sealed class PackCareModule : BotModule
{
    public override int Priority => 5;
    public override MacroState State => MacroState.Idle;
    private DateTime _next, _peace;
    private (uint from, uint to, int size) _last;
    private DateTime _sent;

    public override void Background(BotContext ctx)
    {
        if (ctx.TryModule<MaintenanceModule>()?.Settings.IdlePeaceMode != true || ctx.Busy ||
            ctx.Now < _peace || ctx.Host.BuffsCombatMode == CombatMode.NonCombat ||
            ctx.Engine.State is not (MacroState.Nav or MacroState.StickNav or MacroState.FollowNav or MacroState.Loot or MacroState.Salvage)) return;
        ctx.Host.SetCombatMode(CombatMode.NonCombat);
        _peace = ctx.Now.AddSeconds(2);
    }

    public override bool WantsControl(BotContext ctx)
    {
        if (ctx.Busy || ctx.Now < _next || ctx.Macro.Mode != MacroMode.Normal ||
            ctx.TryModule<MaintenanceModule>()?.Settings is not { } s ||
            ctx.TryModule<InventoryPackerModule>()?.Running == true ||
            ctx.Host.ItemsOpenGroundContainers.Count != 0) return false;
        return s.AutoStack || s.AutoCram || (s.IdlePeaceMode && ctx.Host.BuffsCombatMode != CombatMode.NonCombat);
    }

    public override BotStatus Tick(BotContext ctx)
    {
        _next = ctx.Now.AddSeconds(2);
        var h = ctx.Host;
        var s = ctx.Module<MaintenanceModule>().Settings;
        if (s.IdlePeaceMode && h.BuffsCombatMode != CombatMode.NonCombat)
        {
            h.SetCombatMode(CombatMode.NonCombat);
            return BotStatus.Done;
        }
        var loose = ItemProfiles.LooseItems(h).Where(o => Belongings.IsMine(h, o))
            .OrderBy(o => o.ContainerId == h.PlayerGuid ? 0 : 1).ToList();
        bool Send(WorldObject source, uint target, int amount)
        {
            var move = (source.Guid, target, ItemProfiles.Count(source));
            if (_last == move && ctx.Now < _sent.AddSeconds(10)) return false;
            _last = move;
            _sent = ctx.Now;
            if (amount > 0) h.ItemsMerge(source.Guid, target, amount);
            else h.MoveItem(source.Guid, target);
            _next = ctx.Now.AddSeconds(0.8);
            ctx.Wait(TimeSpan.FromSeconds(0.5));
            return true;
        }
        if (s.AutoStack)
        {
            var stacks = loose.Where(o => o.Details.IsStackable && ItemProfiles.Count(o) < o.Details.MaxStackSize).ToList();
            for (int i = 0; i < stacks.Count; i++)
            for (int j = stacks.Count - 1; j > i; j--)
            {
                var from = stacks[i];
                var to = stacks[j];
                if (from.WeenieClassId != to.WeenieClassId || from.Name != to.Name) continue;
                if (Send(from, to.Guid, Math.Min(ItemProfiles.Count(from), (to.Details.MaxStackSize ?? 1) - ItemProfiles.Count(to))))
                    return BotStatus.Done;
            }
        }
        if (s.AutoCram && h.ItemsSidePacks.FirstOrDefault(p => h.ItemsFreeSlots(p.Guid) > 0) is { } pack)
            foreach (var o in loose.Where(o => o.ContainerId == h.PlayerGuid))
                if (Send(o, pack.Guid, 0)) break;
        return BotStatus.Done;
    }
}
