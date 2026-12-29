using AcClient.Core.Automation.Buffs;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.Nav;

/// <summary>Locked doors on a route (VirindiTank's DoorIDRange and DoorLockpickDiffExcessThreshold).</summary>
public sealed partial class NavModule
{
    public const uint LockpickSkill = 23;
    /// <summary>ACE PropertyInt.ResistLockpick: how hard a lock is to pick.</summary>
    public const uint LockDifficulty = 38;
    /// <summary>ACE PropertyInt.LockpickMod.</summary>
    public const uint LockpickBonus = 88;
    /// <summary>Lockpicks spent on one door before it is left for <see cref="DoorRest"/>.</summary>
    public const int MaxPicks = 10;
    public static readonly TimeSpan DoorRest = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PickWait = TimeSpan.FromSeconds(2);

    private readonly Dictionary<uint, DateTime> _doorAsked = [], _doorRest = [];
    private readonly Dictionary<uint, int> _doorPicks = [];
    private DateTime _pickingUntil, _nextDoorId;

    /// <summary>The server's word on the lock first; else what identifying the door showed.</summary>
    private bool KnownLocked(BotContext ctx, WorldObject door)
    {
        if (door.IsLocked is { } told) return told;
        if (Settings.DoorIDRange <= 0 && Settings.DoorLockpickMargin is null) return false;
        return ctx.Host.BuffsAppraisal(door.Guid)?.Bools.GetValueOrDefault(Interactions.PropertyLocked) == true;
    }

    private bool GivenUp(BotContext ctx, WorldObject door) =>
        _doorRest.TryGetValue(door.Guid, out var until) && ctx.Now < until;

    private void IdentifyDoors(BotContext ctx, Position pos)
    {
        if (Settings.DoorIDRange <= 0 || ctx.Now < _nextDoorId || ctx.Host.NavTeleporting) return;
        _nextDoorId = ctx.Now.AddMilliseconds(500);
        var door = ctx.Host.Objects.Where(o => o.IsDoor && o.IsInWorld && o.Position is { } at &&
                (at.Global - pos.Global).Length() <= Settings.DoorIDRange && !Asked(ctx, o) &&
                ctx.Host.NavDoorState(o) != DoorState.Open)
            .MinBy(o => (o.Position!.Value.Global - pos.Global).LengthSquared());
        if (door is not null) Identify(ctx, door);
    }

    private bool Asked(BotContext ctx, WorldObject door) => _doorAsked.TryGetValue(door.Guid, out var again) && ctx.Now < again;

    private void Identify(BotContext ctx, WorldObject door)
    {
        _doorAsked[door.Guid] = ctx.Now + DoorRest;
        ctx.Host.Appraise(door.Guid);
    }

    private void PickLock(BotContext ctx, WorldObject door)
    {
        if (ctx.Busy) return;
        var host = ctx.Host;
        if (host.BuffsAppraisal(door.Guid)?.Int(LockDifficulty) is not int difficulty)
        {
            if (!Asked(ctx, door)) { Identify(ctx, door); Hold(ctx); }
            else if (ctx.Now >= _doorAsked[door.Guid] - DoorRest + PickWait) Leave(ctx, door, "its lock can't be read");
            return;
        }
        if (host.MagSkillTraining(LockpickSkill) < SkillTraining.Trained || host.VTankLootCharacter?.Skill((int)LockpickSkill, true) is not int skill)
        {
            Leave(ctx, door, "it is locked and you don't have the Lockpick skill");
            return;
        }
        if (skill < difficulty + (Settings.DoorLockpickMargin ?? 0))
        {
            Leave(ctx, door, $"it is too difficult to pick ({difficulty}, your skill is {skill})");
            return;
        }
        var pick = Belongings.Items(host)
            .Where(o => !Belongings.IsWorn(host, o) && Interactions.IsLockpick(o) && o.Details.Structure is not 0)
            .OrderByDescending(o => host.BuffsAppraisal(o.Guid)?.Int(LockpickBonus) ?? 0).ThenBy(o => o.Guid).FirstOrDefault();
        if (pick is null) { Leave(ctx, door, "you have no lockpicks"); return; }
        int picks = _doorPicks.GetValueOrDefault(door.Guid) + 1;
        if (picks > MaxPicks) { Leave(ctx, door, $"{MaxPicks} lockpicks didn't open it"); return; }
        _doorPicks[door.Guid] = picks;
        host.UseWithTarget(pick.Guid, door.Guid);
        if (picks == 1) ctx.Log(this, $"Picking the lock of {door.Name} ({difficulty})", BotLogLevel.Action);
        Hold(ctx);
    }

    private void Hold(BotContext ctx)
    {
        _pickingUntil = ctx.Now + PickWait;
        _nextDoorScan = _pickingUntil;
    }

    private void Leave(BotContext ctx, WorldObject door, string why)
    {
        _doorPicks.Remove(door.Guid);
        _doorRest[door.Guid] = ctx.Now + DoorRest;
        ctx.Log(this, $"Ignoring {door.Name}: {why}.", BotLogLevel.Warning);
    }
}
