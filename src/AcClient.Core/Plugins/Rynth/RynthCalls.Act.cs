using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AcClient.Core.Automation;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Plugins.Rynth;

// The calls that act: fighting, casting, moving, using things. Each is checked, answered at once and done on
// the game thread. While LifeTank runs, the ones that drive the character are refused.
internal static unsafe partial class RynthCalls
{
    private static void Acts(ref RynthApiTable t)
    {
        t.ChangeCombatModeFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, int>)&ChangeCombatMode;
        t.CancelAttackFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&CancelAttack;
        t.QueryHealthFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&QueryHealth;
        t.MeleeAttackFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, float, int>)&MeleeAttack;
        t.MissileAttackFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, float, int>)&MissileAttack;
        t.NativeAttackFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, float, int>)&NativeAttack;
        t.IsPlayerReadyFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&IsPlayerReady;
        t.CastSpellFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, int>)&CastSpell;
        t.ObjectIsAttackableFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&ObjectIsAttackable;
        t.GetTargetVitalsFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, uint*, uint*, uint*, uint*, uint*, int>)&GetTargetVitals;
        t.GetMonsterHealthFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, float*, uint*, int>)&GetMonsterHealth;
        t.DoMovementFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, float, int, int>)&DoMovement;
        t.StopMovementFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, int>)&StopMovement;
        t.SetMotionFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, int>)&SetMotion;
        t.SetAutoRunFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, int>)&SetAutoRun;
        t.StopCompletelyFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&StopCompletely;
        t.TurnToHeadingFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, int>)&TurnToHeading;
        t.TapJumpFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TapJump;
        t.JumpNonAutonomousFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, int>)&JumpNonAutonomous;
        t.CommenceJumpFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&CommenceJump;
        t.DoJumpFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, int>)&DoJump;
        t.LaunchJumpWithMotionFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, int, int, int, int, int>)&LaunchJumpWithMotion;
        t.UseObjectFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&UseObject;
        t.UseObjectOnFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&UseObjectOn;
        t.UseEquippedItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&UseObjectOn;
        t.RequestIdFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&RequestId;
        t.GetLastIdTimeFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, long>)&GetLastIdTime;
        t.GetBusyStateFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&GetBusyState;
        t.GetCastBusyStateFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&GetCastBusyState;
        t.ForceResetBusyCountFn = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&ForceResetBusyCount;
        t.GetUseDoneSeqFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&GetUseDoneSeq;
        t.GetLastUseDoneFn = (IntPtr)(delegate* unmanaged[Cdecl]<int*, uint*, int>)&GetLastUseDone;
        t.GetLastWeenieErrorFn = (IntPtr)(delegate* unmanaged[Cdecl]<int*, uint*, uint*, uint*, int>)&GetLastWeenieError;
        t.ArmConfirmationFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, int, int>)&ArmConfirmation;
        t.GetLastConfirmationFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int*, int*, int*, int>)&GetLastConfirmation;
        t.GetObjectSkillFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int*, int*, int>)&GetObjectSkill;
        t.GetObjectSkillBuffedFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int*, int>)&GetObjectSkillBuffed;
        t.GetObjectAttributeFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int, uint*, int>)&GetObjectAttribute;
        t.GetObjectAttribute2ndBaseLevelFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, ulong*, int>)&GetObjectVitalBase;
        t.GetObjectMotionOnFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int*, int>)&GetObjectMotionOn;
    }

    private static int Act(Func<RynthGame, RynthActs, bool> can, Action<IBotHost, RynthActs> act) => Ask(g =>
    {
        if (g.Acts is not { } acts || g.Host.PlayerGuid is null || !can(g, acts)) return false;
        g.Post(() => { if (g.Acts == acts) act(g.Host, acts); });
        return true;
    });

    /// <summary>Moving, fighting and casting: one macro at a time.</summary>
    private static int Drive(Func<RynthGame, bool> can, Action<IBotHost, RynthActs> act) => Act((g, _) => !g.Held && can(g), act);
    private static bool Known(RynthGame g, uint id) => g.Host.Find(id) is not null;

    // ---- fighting

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ChangeCombatMode(int mode) => Drive(_ => mode is 1 or 2 or 4 or 8, (h, _) => h.SetCombatMode((CombatMode)mode));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CancelAttack() => Drive(_ => true, (h, _) => h.CancelAttack());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int QueryHealth(uint id) => Act((g, _) => Known(g, id), (h, _) => h.QueryHealth(id));

    private static int Attack(uint id, int height, float power, bool missile) => Drive(g => height is >= 1 and <= 3 && Known(g, id),
        (h, _) => h.Attack(id, (AttackHeight)height, Math.Clamp(power, 0, 1), missile));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int MeleeAttack(uint id, int height, float power) => Attack(id, height, power, false);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int MissileAttack(uint id, int height, float accuracy) => Attack(id, height, accuracy, true);

    // The attack keys: at the selected target, in the stance one is in.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int NativeAttack(int height, float power) => Drive(g => height is >= 1 and <= 3 && g.Host.BuffsCombatMode is CombatMode.Melee or CombatMode.Missile, (h, a) =>
    {
        if (a.Target is var id and not 0 && h.Find(id) is not null)
            h.Attack(id, (AttackHeight)height, Math.Clamp(power, 0, 1), h.BuffsCombatMode == CombatMode.Missile);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int IsPlayerReady() => Ask(g => g.Host.BuffsCombatMode is CombatMode.Melee or CombatMode.Missile && g.Acts?.Busy == false);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CastSpell(uint target, int spell) => Ask(g =>
    {
        if (g.Acts is not { } acts || g.Held || spell <= 0 || g.Host.PlayerGuid is null) return false;
        acts.Sent(cast: true);
        g.Post(() => g.Host.Cast((uint)spell, target == 0 ? null : target));
        return true;
    });

    // A player can only be fought under rules no macro here should decide on, so players never count.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ObjectIsAttackable(uint id) => Ask(g => g.Host.Find(id) is { IsCreature: true, IsPlayer: false } o
        && o.Guid != g.Host.PlayerGuid && o.Details.PetOwner == 0 && (o.DescriptionFlags & ObjectDescriptionFlags.Attackable) != 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetTargetVitals(uint id, uint* hp, uint* maxHp, uint* stamina, uint* maxStamina, uint* mana, uint* maxMana) => Ask(g =>
    {
        if (g.Host.LootAppraisal(id)?.Creature is not { MaxHealth: > 0 } c) return false;
        uint now = g.Acts?.Health(id) is { } h ? (uint)MathF.Round(h.Ratio * c.MaxHealth) : c.Health;
        // After its attributes (six) a creature's profile has stamina, mana and their maximums, when the assessment worked.
        uint[] a = c.Attributes is { Length: >= 10 } all ? all : new uint[10];
        Put(hp, now); Put(maxHp, c.MaxHealth); Put(stamina, a[6]); Put(maxStamina, a[8]); Put(mana, a[7]); Put(maxMana, a[9]);
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetMonsterHealth(uint id, float* ratio, uint* age) => Ask(g =>
    {
        var h = g.Acts?.Health(id);
        Put(ratio, h?.Ratio ?? -1);
        Put(age, h?.AgeMs ?? uint.MaxValue);
        return h is not null;
    });

    // ---- moving

    private static int Hold(uint motion, bool on) => Drive(_ => true, (_, a) => a.Motion(motion, on));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int DoMovement(uint motion, float speed, int holdKey) => Hold(motion, true);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int StopMovement(uint motion, int holdKey) => Hold(motion, false);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetMotion(uint motion, int on) => Hold(motion, on != 0);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetAutoRun(int on) => Drive(_ => true, (_, a) => a.AutoRun = on != 0);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int StopCompletely() => Drive(_ => true, (_, a) => a.StopMoving());
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TurnToHeading(float degrees) => Drive(_ => float.IsFinite(degrees), (_, a) => a.Face(degrees));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TapJump() => Drive(_ => true, (h, _) => h.NavJump(0.1f));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int JumpNonAutonomous(float extent) => Drive(_ => float.IsFinite(extent), (h, _) => h.NavJump(Math.Clamp(extent, 0.05f, 1f)));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CommenceJump() => Drive(_ => true, (_, a) => a.JumpBegin());
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int DoJump(int autonomous) => Drive(_ => true, (_, a) => a.JumpEnd());
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int LaunchJumpWithMotion(int shift, int w, int x, int z, int c) => Drive(_ => true, (_, a) => a.JumpEnd(w != 0, x != 0, z != 0, c != 0));

    // ---- using things, and waiting for the server

    private static int Use(Func<RynthGame, bool> can, Action<IBotHost> act) => Ask(g =>
    {
        if (g.Acts is not { } acts || !can(g)) return false;
        acts.Sent(cast: false);
        g.Post(() => act(g.Host));
        return true;
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int UseObject(uint id) => Use(g => Known(g, id), h => h.Use(id));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int UseObjectOn(uint item, uint target) => Use(g => Known(g, item) && Known(g, target), h => h.UseWithTarget(item, target));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int RequestId(uint id) => Act((g, _) => Known(g, id), (h, _) => h.Appraise(id));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static long GetLastIdTime(uint id) => Ask(0L, g => g.Acts?.AppraisedAt(id) ?? 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetBusyState() => Ask(g => g.Acts?.Busy == true);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetCastBusyState() => Ask(g => g.Acts?.Casting == true);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ForceResetBusyCount() => Ask(g => { g.Acts?.Forget(); return true; });
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetUseDoneSeq() => Ask(0, g => g.Acts?.UseDone.Count ?? 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetLastUseDone(int* count, uint* error) => Ask(g => g.Acts is { UseDone: var d } && Put(count, d.Count) && Put(error, d.Error));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetLastWeenieError(int* count, uint* error, uint* type, uint* item) => Ask(g =>
    {
        if (g.Acts is not { Refusal: var r }) return false;
        Put(count, r.Count); Put(error, r.Error); Put(type, r.Event); Put(item, r.Item);
        return true;
    });

    // ---- the server's questions

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    // v97 sets 0x100 on the percent for a "sticky" arm; Virindi treats it as a plain one.
    private static int ArmConfirmation(uint type, int least, int timeoutMs) => Ask(0, g => g.Acts?.Arm(type, least & 0xFF, timeoutMs) ?? 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetLastConfirmation(uint* type, uint* context, int* percent, int* outcome, int* age) => Ask(0, g =>
    {
        if (g.Acts is not { Question: { Count: > 0 } q }) return 0;
        Put(type, q.Type); Put(context, q.Context); Put(percent, q.Percent); Put(outcome, q.Outcome);
        Put(age, (int)Math.Min(int.MaxValue, Environment.TickCount64 - q.At));
        return q.Count;
    });

    // ---- numbers

    private static SkillInfo? SkillOf(RynthGame g, uint skill) => g.Host.ExprSkills is { } all && all.TryGetValue(skill, out var info) ? info : null;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectSkill(uint id, uint skill, int* level, int* training) => Ask(g =>
    {
        if (id != g.Host.PlayerGuid || g.Host.ExprCharacter.FindSkill(skill) is not { } s) return false;
        return Put(level, (int)g.Host.ExprCharacter.SkillBase(skill, SkillOf(g, skill))) && Put(training, (int)s.Training);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectSkillBuffed(uint id, uint skill, int* level) => Ask(g =>
        id == g.Host.PlayerGuid && g.Host.ExprCharacter.FindSkill(skill) is not null
        && Put(level, (int)BuffedSkills.Skill(g.Host.ExprCharacter, skill, SkillOf(g, skill), g.Host.Enchantments)));

    // The original client counts its attributes the same way: 3 quickness, 4 coordination.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectAttribute(uint id, uint key, int raw, uint* value) => Ask(g =>
    {
        if (key is < 1 or > 6) return false;
        if (id != g.Host.PlayerGuid) return g.Host.LootAppraisal(id)?.Creature?.Attributes is { Length: >= 6 } a && Put(value, a[key - 1]);
        var stat = (AttributeId)key;
        return Put(value, raw != 0 ? g.Host.ExprCharacter.Attribute(stat).Base : BuffedSkills.Attribute(g.Host.ExprCharacter, stat, g.Host.Enchantments));
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectVitalBase(uint id, uint key, ulong* value) => Ask(g =>
        id == g.Host.PlayerGuid && key is 1 or 3 or 5 && Put(value, (ulong)g.Host.ExprCharacter.VitalMax((VitalId)key)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetObjectMotionOn(uint id, int* on) => Ask(g => g.Host.Find(id) is { } o && Interactions.IsDoor(o)
        && Put(on, Interactions.GetDoorState(o, g.Motion?.Invoke(id)) == DoorState.Open ? 1 : 0));
}
