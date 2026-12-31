using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Combat;

public sealed partial class CombatModule
{
    private bool _requireAttackWand, _approaching;
    private int _jiggle;
    private DateTime _jiggleUntil, _nextHealthQuery;
    private int _side = 1;

    private bool CanCast(BotContext ctx, SpellCatalog catalog, uint id)
    {
        if (!ctx.Host.Spellbook.Knows(id)) return false;
        if (catalog.Get(id) is not { } spell) return true;
        if (!Buffs.SpellLimits.For(ctx.Host).Allows(spell)) return false;
        if (Settings.HuntDifficultyMargin is not int margin) return true;
        int skillId = spell.School switch
        {
            MagicSchool.Life => 33, MagicSchool.Creature => 31, MagicSchool.War => 34,
            MagicSchool.Void => 43, _ => 0
        };
        return skillId == 0 || ctx.Host.VTankLootCharacter?.Skill(skillId, true) is not int skill ||
               spell.Power + (long)margin <= skill;
    }

    private float MeleePower(BotContext ctx, WorldObject target)
    {
        if (!Settings.AutoAttackPower) return Settings.AttackPower;
        var weapon = WieldedAt(ctx, EquipMask.MeleeWeapon | EquipMask.TwoHanded);
        if (weapon is null || ctx.Host.BuffsAppraisal(weapon.Guid)?.Weapon is not { } profile)
            return Settings.AttackPower;
        // A low-power thrust selects pierce on a slash/pierce weapon. Use the full swing for slash.
        var type = (DamageType)profile.DamageType;
        if (type.HasFlag(DamageType.Pierce) &&
            (!type.HasFlag(DamageType.Slash) || Targets.Element(target) == DamageElement.Piercing)) return 0.49f;
        return 1f;
    }

    private void StopCombatMovement(BotContext ctx)
    {
        if (_approaching) ctx.Host.Steering.Stop();
        if (_jiggle != 0) ctx.Host.NavStrafe(0);
        _approaching = false;
        _jiggle = 0;
    }

    private bool Approach(BotContext ctx, WorldObject t)
    {
        if (Settings.ApproachDistance > 0 && !ctx.Host.NavTeleporting && !ctx.Host.NavPlayerControlling &&
            !ctx.Host.NavAirborne && ctx.Host.NavPosition is { } from && t.Position is { } to &&
            Targets.CanBeReached(t, ctx.Host.Player) &&
            Nav.NavGeometry.Distance2D(from, to) > Math.Max(Settings.AttackMinimumDistance, Settings.ApproachDistance))
        {
            _approaching = true;
            ctx.Host.Steering.Steer(Nav.NavGeometry.HeadingTo(from, to), true);
            return true;
        }
        if (_approaching) StopCombatMovement(ctx);
        return false;
    }

    private bool Ghost(BotContext ctx, WorldObject t)
    {
        var info = Targets.Info(t.Guid);
        if (Settings.DeleteGhostMonstersByHPTracker && ctx.Now >= _nextHealthQuery)
        {
            _nextHealthQuery = ctx.Now.AddSeconds(2);
            ctx.Host.QueryHealth(t.Guid);
        }
        if ((Settings.DeleteGhostMonsters && info.UnconfirmedSpells >= Settings.GhostMonsterSpellAttemptCount)
            || (Settings.DeleteGhostMonstersByHPTracker && info.LastHealthAt.HasValue &&
                (ctx.Now - info.LastHealthAt.Value).TotalSeconds >= Settings.GhostDeleteHPTrackerSeconds))
        {
            // Ignore the stale object only inside LifeTank. A fresh health update clears this flag.
            info.Ghost = true;
            StopCombat(ctx, "no response from target");
            return true;
        }
        return false;
    }
}
