using AcClient.Core.Automation.Buffs;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Automation.MagTools.Macros;

public sealed class OneTouchHealSettings
{
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// One touch heal, after Mag-Tools by Mag-nus: one press heals with the best thing carried. A
/// healing kit (the most used up one) when Healing is trained and the kit can cover the missing
/// health, or when there is no healing food; otherwise food that heals ("Heal", "Meat").
/// </summary>
public sealed class OneTouchHealModule : MagToolsFeature<OneTouchHealSettings>, IMagToolsSwitch
{
    public string SwitchGroup => "Macros";
    public string SwitchLabel => "One touch heal";
    public string SwitchHelp => "Heal with the best kit or food in one press";
    public bool SwitchOn { get => Settings.Enabled; set => Settings.Enabled = value; }

    public override string Name => "MagOneTouchHeal";

    public const uint HealingSkill = 21;
    /// <summary>PropertyInt 90: a kit's bonus to the healing skill.</summary>
    public const uint KitBonusProperty = 90;

    /// <summary>What the last press did, for the page and the "/mt" commands.</summary>
    public string LastResult { get; private set; } = "";

    /// <summary>Heals once; returns what it did (or why nothing).</summary>
    public string Heal(BotContext ctx)
    {
        LastResult = Choose(ctx, out var item, out bool kit);
        if (item is not null)
        {
            if (kit && ctx.Host.PlayerGuid is { } me) ctx.Host.UseWithTarget(item.Guid, me);
            else ctx.Host.Use(item.Guid);
        }
        ctx.Log(this, LastResult, item is null ? BotLogLevel.Info : BotLogLevel.Action);
        return LastResult;
    }

    /// <summary>The choice, without doing it.</summary>
    public string Choose(BotContext ctx, out WorldObject? item, out bool kit)
    {
        item = null;
        kit = false;
        var host = ctx.Host;
        var health = VitalsInfo.Health(host);
        if (!Settings.Enabled) return "One touch heal is off";
        if (health.Max == 0 || health.Current >= health.Max) return "Health is full";
        int missing = (int)(health.Max - health.Current);
        var items = Belongings.Items(host).ToList();
        var food = items.FirstOrDefault(i => (i.Type & ItemType.Food) != 0 && (i.Name.Contains("Heal", StringComparison.OrdinalIgnoreCase) || i.Name.Contains("Meat", StringComparison.OrdinalIgnoreCase)));

        if (host.MagSkillTraining(HealingSkill) >= SkillTraining.Trained)
        {
            var kits = items.Where(i => (i.DescriptionFlags & ObjectDescriptionFlags.Healer) != 0).ToList();
            var known = kits.Where(k => k.Details.Structure is not null).OrderBy(k => k.Details.Structure).FirstOrDefault();
            var chosen = known ?? kits.FirstOrDefault();
            if (chosen is not null && known is null && host.BuffsAppraisal(chosen.Guid) is null) host.Appraise(chosen.Guid);
            if (chosen is not null)
            {
                // A kit heals about half the skill points it is applied with (less in combat).
                int needed = host.BuffsCombatMode == CombatMode.NonCombat ? 2 * missing : (int)Math.Ceiling(2.6 * missing);
                int skill = (host.VTankLootCharacter?.Skill((int)HealingSkill, true) ?? 0)
                    + (host.BuffsAppraisal(chosen.Guid)?.Ints.GetValueOrDefault(KitBonusProperty) ?? 0);
                if (needed < skill || food is null)
                {
                    item = chosen;
                    kit = true;
                    return $"Applying {chosen.Name} ({missing} health missing)";
                }
            }
        }
        if (food is not null)
        {
            item = food;
            return $"Eating {food.Name} ({missing} health missing)";
        }
        return "No healing kit or healing food carried";
    }
}
