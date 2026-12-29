using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.Automation.Combat;

public sealed partial class CombatModule
{
    private sealed record DebuffChoice(SpellInfo Spell, CastKind Kind, string Family, uint Wand, int Skill)
    {
        /// <summary>The phial to throw for it (0: cast it).</summary>
        public uint Grenade { get; init; }
    }

    /// <summary>What may supply a debuff: everything, phials only (a fighter or archer), or only what passes a wall.</summary>
    private enum DebuffSources { All, Grenades, ThroughWalls }

    private uint _debuffWand;
    private readonly Dictionary<uint, DateTime> _wandUnavailable = [];
    private readonly Dictionary<uint, DateTime> _missingComponents = [];
    private readonly Dictionary<uint, DateTime> _askedForCraft = [];

    /// <summary>The next debuff the target lacks: yield, imperil, vuln, then the extra ones, as set and as the monster list allows.</summary>
    private DebuffChoice? NextDebuff(BotContext ctx, SpellCatalog catalog, WorldObject target, DamageElement element, DebuffSources sources)
    {
        var s = Settings;
        var info = Targets.Info(target.Guid);
        var now = ctx.Now;
        DebuffChoice? Best(string family, CastKind kind) => Family(ctx, catalog, family, kind, s.VulnLevel, target, sources);

        DebuffChoice? debuff = null;
        if (s.Yield && !Targets.Active(info.YieldedAt, now) && info.YieldTriesLeft > 0 && Targets.CanYield(target))
            debuff = Best("Magic Yield Other", CastKind.Yield);
        if (debuff is null && s.Imperil && Targets.CanImperil(target) && !Targets.Active(info.ImperiledAt, now))
            debuff = Best("Imperil Other", CastKind.Imperil);
        if (debuff is null && s.Vuln && Targets.CanVuln(target) && Targets.CountVulns(info, now) == 0)
        {
            debuff = Best(DamageElements.VulnFamily(element), CastKind.Vuln);
            if (debuff is null && sources == DebuffSources.All) WarnOnce(ctx, "vuln" + element, $"Could not find a valid {element} vuln spell for {target.Name}.");
        }
        if (debuff is not null) return debuff;
        foreach (string family in s.ExtraDebuffs.Where(f => f.Trim().Length > 0))
            if (!Targets.Active(info.Debuffs.TryGetValue(family.Trim(), out var at) ? at : null, now)
                && Best(family.Trim(), CastKind.Debuff) is { } d) return d;
        return null;
    }

    private DebuffChoice? Family(BotContext ctx, SpellCatalog catalog, string family, CastKind kind, int level, WorldObject target,
        DebuffSources sources = DebuffSources.All, bool quiet = false)
    {
        var host = ctx.Host;
        IReadOnlyList<SpellInfo> spells = catalog.Family(family);
        if (sources == DebuffSources.ThroughWalls)
            spells = spells.Where(s => s.Type is not (SpellType.Projectile or SpellType.LifeProjectile or SpellType.EnchantmentProjectile)
                && (s.Flags & SpellFlags.Projectile) == 0).ToList();
        DebuffChoice? best = null;
        (int, int, uint, bool) Rank(DebuffChoice d) => Settings.DebuffSelectionMethod == 2
            ? (d.Skill, d.Spell.Level, d.Spell.Power, d.Wand == 0 && d.Grenade == 0)
            : (d.Spell.Level, d.Skill, d.Spell.Power, d.Wand == 0 && d.Grenade == 0);
        void Consider(DebuffChoice candidate)
        {
            if (best == null || Rank(candidate).CompareTo(Rank(best)) > 0) best = candidate;
        }

        if (sources != DebuffSources.ThroughWalls)
            foreach (var phial in GrenadeChoices(ctx, spells, family, kind, level, target)) Consider(phial);
        if (sources == DebuffSources.Grenades) return best;

        foreach (var s in spells)
        {
            if (!s.IsWithin(level) || _missingComponents.GetValueOrDefault(s.Id) > ctx.Now || !CanCast(ctx, catalog, s.Id)) continue;
            Consider(new(s, kind, family, 0, host.VTankLootCharacter?.Skill(SkillOf(s.School), true) ?? 0));
        }

        // Use only active spell IDs, never passive enchantments or weapon procs (WeaponChat notices those).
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
            var spell = spells.FirstOrDefault(s => s.Id == active && !s.IsBeneficial && !s.IsUntargeted && s.IsWithin(level));
            if (spell == null) continue;
            if (app == null && _askedForCraft.GetValueOrDefault(id) <= ctx.Now)
            {
                host.Appraise(id);
                _askedForCraft[id] = ctx.Now.AddSeconds(30);
            }
            Consider(new(spell, kind, family, id, app?.Int(Prop.Int.ItemSpellcraft) ?? 0));
        }
        if (best == null && !quiet) WarnOnce(ctx, "family" + family, $"No usable {family} spell or wand at level {level} or under.");
        return best;
    }
}
