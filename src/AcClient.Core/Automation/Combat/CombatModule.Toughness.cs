using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.Combat;

/// <summary>
/// Priorities by toughness: the server tells a monster's level when it is assessed, so each monster
/// on the list is assessed once when first met, and those much tougher than the rest go first.
/// Priorities set by hand are left alone and beat every one set here.
/// </summary>
public sealed partial class CombatModule
{
    /// <summary>"Much tougher": this many times the level of the weakest monster of the step below, and ...</summary>
    public const double TougherBy = 1.25;
    /// <summary>... at least this many levels more.</summary>
    public const int TougherLevels = 20;

    private const int LevelTries = 3;
    private readonly Dictionary<string, (int Tries, DateTime Next)> _levelAsked = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _nextLevelCheck;

    /// <summary>LifeTank may set its priority: a plain name, and nobody has chosen a number for it.</summary>
    private static bool RankedByLevel(MonsterEntry m) => !m.PriorityByHand && !m.Prefix && (m.Level is not null || m.Priority == 1)
        && !m.Name.Trim().Equals(Targeting.DefaultName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Learns the level of one listed monster at a time, from those around.</summary>
    private void LearnLevels(BotContext ctx)
    {
        if (!Settings.PriorityByLevel || ctx.Now < _nextLevelCheck) return;
        _nextLevelCheck = ctx.Now + TimeSpan.FromSeconds(0.5);
        bool asked = false;
        foreach (var o in ctx.Host.Objects)
        {
            if (!Targeting.IsMonster(o, ctx.Host.PlayerGuid) || Targets.ExactEntry(o.Name) is not { Level: null, Enabled: true, NeverAttack: false } entry || !RankedByLevel(entry)) continue;
            if (ctx.Host.BuffsAppraisal(o.Guid) is { } known && CreatureSheet.Level(known) is int level and > 0)
            {
                entry.Level = level;
                RankByLevel();
                if (entry.Priority > 1) ctx.Log(this, $"{entry.Name} is level {level}: priority {entry.Priority}");
                continue;
            }
            var (tries, next) = _levelAsked.GetValueOrDefault(entry.Name);
            if (asked || tries >= LevelTries || ctx.Now < next) continue;
            _levelAsked[entry.Name] = (tries + 1, ctx.Now + TimeSpan.FromSeconds(5));
            ctx.Host.Appraise(o.Guid);
            asked = true;
        }
    }

    /// <summary>
    /// Sets the priorities LifeTank may set: 1 for the weakest monsters, and one more for each step up
    /// to much tougher ones. They stay below the lowest number above 1 set by hand. All 1 when
    /// <see cref="CombatSettings.PriorityByLevel"/> is off.
    /// </summary>
    public void RankByLevel()
    {
        int top = Settings.Monsters.Where(m => !RankedByLevel(m) && m.Priority > 1).Select(m => m.Priority - 1).DefaultIfEmpty(100).Min();
        int step = 1, weakest = 0;
        foreach (var m in Settings.Monsters.Where(m => RankedByLevel(m) && m.Level is not null).OrderBy(m => m.Level).ToList())
        {
            int level = m.Level!.Value;
            if (weakest == 0) weakest = level;
            else if (level >= weakest + TougherLevels && level >= weakest * TougherBy) { step++; weakest = level; }
            m.Priority = Settings.PriorityByLevel ? Math.Min(step, top) : 1;
        }
        ListEdited();
    }
}
