using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.Nav;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Social;

namespace AcClient.Core.Automation.Buffs;

/// <summary>
/// VirindiTank's UseHealersHeart: fellows are healed with a carried Healer's Heart, a caster whose
/// own spell heals another, before Heal Other. JumpOutWandCasting jumps as soon as it is used.
/// </summary>
public sealed partial class FellowHealModule
{
    public static readonly string[] HeartNames = ["The Healer's Heart", "Legendary Seed of Mornings"];
    /// <summary>A heart that failed (no mana, cannot be wielded) is left this long; Heal Other is used meanwhile.</summary>
    public static readonly TimeSpan HeartRest = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan JumpOutPause = TimeSpan.FromSeconds(2);

    private DateTime _heartRestUntil, _heartAppraiseAt, _afterJump;
    private uint _heartUsed, _heartEquipping;

    private void AttachHeart(BotContext ctx) =>
        SpellQueue.For(ctx).UseFinished += (item, result) =>
        {
            if (item != _heartUsed) return;
            _heartUsed = 0;
            if (result.Success) return;
            _heartRestUntil = ctx.Now + HeartRest;
            ctx.Log(this, $"The Healer's Heart failed ({result.Text}). Using spells for {HeartRest.TotalSeconds:0} s.", BotLogLevel.Warning);
        };

    /// <summary>The fellow to heal with the heart, and the heart; null when a spell should be used.</summary>
    private (Fellow Fellow, WorldObject Heart)? HeartPatient(BotContext ctx)
    {
        if (!Settings.UseHealersHeart || ctx.Now < _heartRestUntil) return null;
        if (FindPatient(ctx) is not { Stamina: false } patient || FindHeart(ctx) is not { } heart) return null;
        return (patient.Fellow, heart);
    }

    private WorldObject? FindHeart(BotContext ctx)
    {
        var host = ctx.Host;
        bool canWield = ctx.TryModule<CombatModule>() is not null;
        foreach (var item in Belongings.Items(host).Where(o => HeartNames.Contains(o.Name, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(o => Belongings.IsWorn(host, o)))
        {
            if (!canWield && !Belongings.IsWorn(host, item)) continue;
            var appraisal = host.BuffsAppraisal(item.Guid);
            uint active = appraisal?.DataId(Prop.Did.Spell) ?? item.Details.SpellId;
            if (active == 0)
            {
                if (appraisal is null && ctx.Now >= _heartAppraiseAt)
                {
                    _heartAppraiseAt = ctx.Now.AddSeconds(10);
                    host.Appraise(item.Guid);
                }
                continue;
            }
            if (appraisal?.Int(Prop.Int.ItemCurMana) is <= 0) continue;
            // Only a spell that heals someone else: an item renamed or changed by a server is not trusted by name alone.
            if (host.BuffsSpellTable.TryGetValue(active, out var spell) && spell.Type == SpellType.Boost &&
                spell.IsBeneficial && !spell.IsSelf && !spell.IsUntargeted) return item;
        }
        return null;
    }

    private BotStatus UseHeart(BotContext ctx, Fellow fellow, WorldObject heart)
    {
        var queue = SpellQueue.For(ctx);
        if (!Belongings.IsWorn(ctx.Host, heart))
        {
            if (ctx.TryModule<CombatModule>() is not { } combat) return BotStatus.Done;
            if (combat.Equipping is not null) { combat.ReadyToCast(ctx); return BotStatus.Running; }
            if (_heartEquipping == heart.Guid)
            {
                _heartEquipping = 0;
                _heartRestUntil = ctx.Now + HeartRest; // the swap ended and it is still in the pack
                return BotStatus.Running;
            }
            RememberWeapon(ctx, combat);
            _heartEquipping = heart.Guid;
            combat.RequestEquip(ctx, heart);
            return BotStatus.Running;
        }
        _heartEquipping = 0;
        if (ctx.TryModule<CombatModule>() is { Equipping: not null } settling) { settling.ReadyToCast(ctx); return BotStatus.Running; }
        if (!queue.EnsureMagicStance() || !queue.TryUse(heart.Guid, target: fellow.Guid, source: Name)) return BotStatus.Running;
        _heartUsed = heart.Guid;
        _requests.RemoveAll(r => r.Guid == fellow.Guid && !r.Stamina);
        ctx.Log(this, $"Using {heart.Name} on {fellow.Name}", BotLogLevel.Action);
        if (Settings.JumpOutWandCasting && ctx.TryModule<JumpModule>() is { } jump && jump.Jump(ctx, new JumpOrder(null, 0)))
            _afterJump = ctx.Now + JumpOutPause;
        return BotStatus.Running;
    }

    /// <summary>With no weapon chosen yet, combat takes what is in hand as the default: that must not become the heart.</summary>
    private static void RememberWeapon(BotContext ctx, CombatModule combat)
    {
        var s = combat.Settings;
        uint Held(EquipMask slot) => ctx.Host.CombatEquippedAt(slot)?.Guid ?? 0;
        switch (ctx.Macro.CombatType)
        {
            case CombatType.Archer: if (s.BowGuid == 0) s.BowGuid = Held(EquipMask.MissileWeapon); break;
            case CombatType.Melee: if (s.WeaponGuid == 0) s.WeaponGuid = Held(EquipMask.MeleeWeapon | EquipMask.TwoHanded); break;
            default: if (s.WandGuid == 0) s.WandGuid = Held(EquipMask.Held); break;
        }
    }
}
