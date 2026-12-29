using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.Combat;

public sealed partial class CombatModule
{
    private sealed record DebuffChoice(SpellInfo Spell, CastKind Kind, string Family, uint Wand, int Skill);
    private uint _debuffWand;
    private readonly Dictionary<uint, DateTime> _wandUnavailable = [];
    private readonly Dictionary<uint, DateTime> _missingComponents = [];
    private readonly Dictionary<uint, DateTime> _askedForCraft = [];

    private DebuffChoice? Family(BotContext ctx, SpellCatalog catalog, string family, CastKind kind, int level)
    {
        var host = ctx.Host;
        var spells = catalog.Family(family);
        DebuffChoice? best = null;
        (int, int, uint, bool) Rank(DebuffChoice d) => Settings.DebuffSelectionMethod == 2
            ? (d.Skill, d.Spell.Level, d.Spell.Power, d.Wand == 0)
            : (d.Spell.Level, d.Skill, d.Spell.Power, d.Wand == 0);
        void Consider(DebuffChoice candidate)
        {
            if (best == null || Rank(candidate).CompareTo(Rank(best)) > 0) best = candidate;
        }

        foreach (var s in spells)
        {
            if (s.Level > level || _missingComponents.GetValueOrDefault(s.Id) > ctx.Now || !CanCast(ctx, catalog, s.Id)) continue;
            int skill = s.School switch
            {
                MagicSchool.Creature => 31, MagicSchool.Item => 32, MagicSchool.Life => 33,
                MagicSchool.War => 34, MagicSchool.Void => 43, _ => 0
            };
            Consider(new(s, kind, family, 0, host.VTankLootCharacter?.Skill(skill, true) ?? 0));
        }

        // Use only active spell IDs, never passive enchantments or weapon procs.
        var imported = ctx.TryModule<Buffs.RebuffModule>()?.Settings.ItemSpells;
        foreach (var wand in host.CombatCarried)
        {
            uint id = wand.Guid;
            if ((wand.Type & ItemType.Caster) == 0 || !CanTry(ctx, wand) ||
                _wandUnavailable.GetValueOrDefault(id) > ctx.Now) continue;
            if (!IsWielded(ctx, wand) && id != Settings.WandGuid && id != Settings.BuffWandGuid &&
                !Settings.ElementWeapons.ContainsValue(id) && imported?.ContainsKey(id) != true) continue;
            var app = host.BuffsAppraisal(id);
            uint active = app?.DataId(Prop.Did.Spell) ?? wand.Details.SpellId;
            if (active == 0 || app?.Int(Prop.Int.ItemCurMana) is <= 0 || wand.Details.Structure == 0) continue;
            var spell = spells.FirstOrDefault(s => s.Id == active && !s.IsBeneficial && !s.IsUntargeted && s.Level <= level);
            if (spell == null) continue;
            if (app == null && _askedForCraft.GetValueOrDefault(id) <= ctx.Now)
            {
                host.Appraise(id);
                _askedForCraft[id] = ctx.Now.AddSeconds(30);
            }
            Consider(new(spell, kind, family, id, app?.Int(Prop.Int.ItemSpellcraft) ?? 0));
        }
        if (best == null) WarnOnce(ctx, "family" + family, $"No usable {family} spell or wand at level {level} or under.");
        return best;
    }
}
