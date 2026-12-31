using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.MagTools.Macros;
using AcClient.Core.Automation.VTank.Meta;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Character;

namespace AcClient.Core.Automation.Buffs;

public enum RechargeVital { Health = 1, Stamina = 2, Mana = 3 }
public enum RechargeStance { Magic = 1, Physical = 2 }
public enum RechargeMethod { Kit, Food, Spell, StaminaToHealth, ManaToHealth }

public sealed record RechargeRule(RechargeVital Vital, RechargeMethod Method, int MinPercent,
    int MaxPercent, RechargeStance Stance);

/// <summary>One ordered VTank handler list shared by the healing and stamina/mana modules.</summary>
public static class AdvancedRecharge
{
    private static readonly Dictionary<string, RechargeMethod> Methods = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Kit Recharge"] = RechargeMethod.Kit,
        ["Recharge With Food"] = RechargeMethod.Food,
        ["Regular Spell"] = RechargeMethod.Spell,
        ["Stamina to Health"] = RechargeMethod.StaminaToHealth,
        ["Mana to Health"] = RechargeMethod.ManaToHealth
    };

    public static bool Import(BotContext ctx, MetaTable table)
    {
        if (ctx.TryModule<HealingModule>() is not { } heal || table.Rows.Count is < 1 or > 512) return false;
        List<RechargeRule> rules = [];
        for (int i = 0; i < table.Rows.Count; ++i)
        {
            int Number(string name) => table.Get(i, name) is { Kind: MetaValueKind.Int } v &&
                int.TryParse(v.Text, out int n) ? n : -1;
            int min = Number("MinPercent"), max = Number("MaxPercent");
            int vital = Number("Vital"), stance = Number("Stance");
            if (min < 0 || max > 100 || max < min || vital is < 1 or > 3 || stance is < 1 or > 2 ||
                !Methods.TryGetValue(table.Get(i, "HandlerString")?.Text.Trim() ?? "", out var method) ||
                vital != 1 && method is (RechargeMethod.StaminaToHealth or RechargeMethod.ManaToHealth))
                return false;
            rules.Add(new((RechargeVital)vital, method, min, max, (RechargeStance)stance));
        }
        heal.Settings.RechargeRules = rules;
        heal.Settings.UseRechargeRules = true;
        return true;
    }

    internal static bool Active(BotContext ctx) =>
        ctx.TryModule<HealingModule>()?.Settings is { UseRechargeRules: true, RechargeRules.Count: > 0 };

    // Idle thresholds supplement normal recharge. A zero idle setting must never suppress critical heals.
    internal static int Threshold(BotContext? ctx, int normal, int idle) =>
        idle > normal && ctx?.TryModule<CombatModule>()?.Target is null ? idle : normal;

    internal static bool Below(Vital vital, double threshold, int bonus = 0) =>
        threshold > 0 && vital.Current < vital.Max && (VitalsInfo.AtOrBelow(vital, threshold) ||
            bonus > 0 && vital.Current <= vital.Max * threshold / 100.0 + bonus);

    internal static bool KitAllowed(IBotHost host, WorldObject item, Vital vital, HealingSettings settings)
    {
        if (item.Details.Structure == 0) return false;
        if (settings.MinimumHealKitSuccessChance <= 0) return true;
        const uint id = OneTouchHealModule.HealingSkill;
        var rank = host.MagSkillTraining(id);
        if (rank < SkillTraining.Trained || host.VTankLootCharacter?.Skill((int)id, true) is not int skill) return false;
        // Estimate using ACE's Healer.DoSkillCheck. Unidentified kits get no assumed bonus.
        int bonus = host.BuffsAppraisal(item.Guid)?.Ints.GetValueOrDefault(OneTouchHealModule.KitBonusProperty) ?? 0;
        double effective = Math.Round((skill + bonus) * (rank == SkillTraining.Specialized ? 1.5 : 1.1));
        double difficulty = Math.Round((vital.Max - vital.Current) *
            (settings.UsePeaceHeal || host.BuffsCombatMode == CombatMode.NonCombat ? 2 : 2.2));
        return 100 / (1 + Math.Exp(0.03 * (difficulty - effective))) >= settings.MinimumHealKitSuccessChance;
    }
}

/// <summary>Tracks an individual module's attempts. A refusal moves past the failed source for this turn.</summary>
internal sealed class RechargeSequence
{
    private sealed record Choice(SpellInfo? Spell = null, WorldObject? Item = null, bool Kit = false, int VitalIndex = 0);
    private (uint Guid, int VitalIndex, uint Before)? _used;
    private readonly HashSet<uint> _failedItems = [];
    private readonly HashSet<uint> _failedSpells = [];
    private DateTime _settleUntil;
    private DateTime _lastProgress;
    private uint? _item;
    private uint? _cast;
    private RechargeStance _stance;

    public void Attach(BotContext ctx, BotModule owner)
    {
        var queue = SpellQueue.For(ctx);
        queue.UseFinished += (guid, result) =>
        {
            if (_item != guid) return;
            _item = null;
            if (!result.Success) _failedItems.Add(guid);
            else _settleUntil = ctx.Now + RestamModule.SettleTime;
            _lastProgress = ctx.Now;
        };
        queue.CastFinished += (request, result) =>
        {
            if (request.Source != owner.Name || _cast != request.Spell.Id) return;
            _cast = null;
            // Refused because an earlier cast was still going: nothing wrong with the spell.
            if (!result.Success) { if (result.Failure != World.Combat.CastFailure.Busy) _failedSpells.Add(request.Spell.Id); }
            else _settleUntil = ctx.Now + RestamModule.SettleTime;
            _lastProgress = ctx.Now;
        };
    }

    public void Begin(BotContext ctx)
    {
        _stance = ctx.Host.BuffsCombatMode == CombatMode.Magic ? RechargeStance.Magic : RechargeStance.Physical;
        _failedItems.Clear();
        _failedSpells.Clear();
        _item = _cast = null;
        _used = null;
        _lastProgress = ctx.Now;
    }

    public BotStatus Tick(BotContext ctx, BotModule owner, bool health, bool stamina = false, bool mana = false)
    {
        var host = ctx.Host;
        var queue = SpellQueue.For(ctx);
        if (queue.Awaiting || ctx.Busy || queue.Settling || ctx.Now < _settleUntil) return BotStatus.Running;
        if (!health && !stamina && !mana) return BotStatus.Done;
        if (_used is { } used)
        {
            // UseDone can report success even for a food that restores a different vital.
            if (VitalsInfo.Buffed(host)[used.VitalIndex].Current <= used.Before) _failedItems.Add(used.Guid);
            _used = null;
        }
        var heal = ctx.Module<HealingModule>().Settings;
        if (health && heal.StopOnNoKits && heal.UseHealingKits &&
            heal.RechargeRules.Any(r => r.Stance == _stance && r.Vital == RechargeVital.Health && r.Method == RechargeMethod.Kit)
            && Belongings.FindFromList(host, heal.HealItems) is null)
        {
            Options.SafetyModule.StopFor(ctx, owner, "Out of healing kits");
            return BotStatus.Failed;
        }
        // A change to peace or magic for the chosen action must not restart selection under a different list.
        Choice? choice = health ? Pick(ctx, RechargeVital.Health, heal) : null;
        if (mana) choice ??= Pick(ctx, RechargeVital.Mana, heal);
        if (stamina) choice ??= Pick(ctx, RechargeVital.Stamina, heal);
        if (choice is null || ctx.Now - _lastProgress > HealingModule.SecureTime)
        {
            ctx.Log(owner, "No available recharge handler. Check stance, vitals and supplies.", BotLogLevel.Warning);
            return BotStatus.Failed;
        }
        if (choice.Spell is { } spell)
        {
            if (queue.TryCast(new(spell, host.PlayerGuid, owner.Name)))
            {
                _cast = spell.Id;
                ctx.Log(owner, "Casting " + spell.Name, BotLogLevel.Action);
            }
        }
        else if (choice.Item is { } item)
        {
            if (choice.Kit && heal.UsePeaceHeal && host.BuffsCombatMode != CombatMode.NonCombat)
            {
                host.SetCombatMode(CombatMode.NonCombat);
                ctx.Wait(SpellQueue.StanceWait);
            }
            else if (queue.TryUse(item.Guid, onSelf: choice.Kit, source: owner.Name))
            {
                _item = item.Guid;
                _used = (item.Guid, choice.VitalIndex, VitalsInfo.Buffed(host)[choice.VitalIndex].Current);
                ctx.Log(owner, "Using " + item.Name, BotLogLevel.Action);
            }
        }
        return BotStatus.Running;
    }

    private Choice? Pick(BotContext ctx, RechargeVital vital, HealingSettings heal)
    {
        var host = ctx.Host;
        var restam = ctx.TryModule<RestamModule>()?.Settings;
        var current = VitalsInfo.Buffed(host)[(int)vital - 1];
        double percent = VitalsInfo.Percent(current);
        foreach (var rule in heal.RechargeRules)
        {
            if (rule.Stance != _stance || rule.Vital != vital || percent < rule.MinPercent || percent > rule.MaxPercent) continue;
            if (rule.Method is RechargeMethod.Kit or RechargeMethod.Food)
            {
                bool kit = rule.Method == RechargeMethod.Kit;
                if (kit && (!heal.UseHealingKits || _stance == RechargeStance.Magic && !heal.UseKitsInMagicMode)) continue;
                if (!kit && vital == RechargeVital.Health && !heal.UseEmergItem) continue;
                var names = vital switch
                {
                    RechargeVital.Health => kit ? heal.HealItems : heal.EmergItems,
                    RechargeVital.Stamina => kit ? restam?.StamKits : restam?.StamItems,
                    _ => kit ? restam?.ManaKits : restam?.ManaItems
                };
                if (names is null) continue;
                foreach (var name in names)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var item = Belongings.Items(host).Where(o => !Belongings.IsWorn(host, o) && !_failedItems.Contains(o.Guid)
                        && o.Name.Contains(name, StringComparison.OrdinalIgnoreCase)
                        && (!kit || AdvancedRecharge.KitAllowed(host, o, current, heal)))
                        .OrderByDescending(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ThenBy(o => o.Guid).FirstOrDefault();
                    if (item is not null) return new(Item: item, Kit: kit, VitalIndex: (int)vital - 1);
                }
                continue;
            }

            if (vital == RechargeVital.Health && !heal.UseHealSpell || vital == RechargeVital.Stamina && restam?.UseStamSpell != true) continue;
            var mana = VitalsInfo.Mana(host).Current;
            var stam = VitalsInfo.Stamina(host).Current;
            int level = vital == RechargeVital.Health ? heal.HealSpellsLevel : restam?.MacroSpellsLevel ?? 8;
            SpellInfo? Best(string family) => SpellCatalog.For(host).Family(family, host.Spellbook, self: true)?.Members
                .Where(s => s.IsWithin(level) && host.Spellbook.Knows(s.Id) && s.BaseMana <= mana && !_failedSpells.Contains(s.Id))
                .OrderByDescending(s => s.Level).ThenByDescending(s => s.Power).FirstOrDefault(SpellLimits.For(host).Allows);
            var spell = rule.Method switch
            {
                RechargeMethod.StaminaToHealth when stam > VitalSpells.LowStaminaPoints => Best(VitalSpells.StaminaToHealth),
                RechargeMethod.ManaToHealth when mana > VitalSpells.LowManaPoints => Best("Mana to Health Self"),
                RechargeMethod.Spell when vital == RechargeVital.Health => Best(VitalSpells.HealSelf),
                RechargeMethod.Spell when vital == RechargeVital.Stamina => Best(VitalSpells.RevitalizeSelf),
                RechargeMethod.Spell when stam >= VitalSpells.EmergencyStaminaPoints => Best(VitalSpells.StaminaToMana),
                _ => null
            };
            if (spell is null) continue;
            if (rule.Method != RechargeMethod.Spell && Best(VitalSpells.HealSelf) is { } regular)
            {
                // Client spell data lacks server transfer amounts. Estimate relative strength by tier and available source.
                bool fromStamina = rule.Method == RechargeMethod.StaminaToHealth;
                double multiplier = fromStamina ? heal.StaminaToHealthMultiplier : heal.ManaToHealthMultiplier;
                double available = fromStamina ? VitalsInfo.StaminaPercent(host) : VitalsInfo.ManaPercent(host);
                if (spell.Level * available / 100 < regular.Level * multiplier) continue;
            }
            return new(Spell: spell);
        }
        return null;
    }
}
