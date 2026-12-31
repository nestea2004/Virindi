using System.Runtime.CompilerServices;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Buffs;

/// <summary>
/// Which of the known spells the character can really cast, so that the macro takes the highest level
/// that works and not the highest level learned. Two things decide:
/// <para>
/// Skill: the school's buffed skill has to reach the spell's difficulty (even odds of casting it). When no
/// spell of the kind is that easy, the easiest one still counts, as something has to be cast.
/// </para>
/// <para>
/// Components: some servers ask for none, and the client is not told. So nothing is ruled out until the
/// server has refused a cast for want of components; from then on what is in the pack decides.
/// </para>
/// One per host: <see cref="For"/>.
/// </summary>
public sealed class SpellLimits
{
    private static readonly ConditionalWeakTable<IBotHost, SpellLimits> All = new();
    private const uint NoComponents = 0x0400;
    private const long FreshFor = 250; // ms

    private readonly IBotHost _host;
    private uint? _player;
    private bool _needsComponents;
    private long _readAt = long.MinValue / 2;
    private IReadOnlyCollection<WorldObject> _carried = [];
    private readonly Dictionary<MagicSchool, int?> _skills = new();
    private object? _table;
    private ILookup<(uint, MagicSchool, bool), SpellInfo>? _kinds;

    private SpellLimits(IBotHost host)
    {
        _host = host;
        host.UseDone += error => { if (error == NoComponents) ServerRefused(); };
    }

    public static SpellLimits For(IBotHost host) => All.GetValue(host, h => new SpellLimits(h));

    /// <summary>The server refused a cast for want of components: it does ask for them.</summary>
    public void ServerRefused()
    {
        Refresh();
        _needsComponents = true;
    }

    /// <summary>What the pack lacks for the spell, by name; empty when nothing is known to be missing.</summary>
    public IReadOnlyList<string> Missing(SpellInfo spell)
    {
        Refresh();
        return SpellNeeds.Missing(spell, _host.ExprComponents, _carried, _host.ExprCharacter.Int(SpellNeeds.InfusionOf(spell.School)) is > 0);
    }

    /// <summary>Whether the macro should cast this (known) spell, or leave it for an easier one.</summary>
    public bool Allows(SpellInfo spell)
    {
        Refresh();
        if (!HasComponents(spell)) return false;
        if (Skill(spell.School) is not int skill || spell.Power <= skill || spell.Category == 0) return true;
        return !Kinds()[(spell.Category, spell.School, spell.IsBeneficial)].Any(o => o.Power < spell.Power
            && o.IsSelf == spell.IsSelf && o.IsUntargeted == spell.IsUntargeted && o.Type == spell.Type
            && _host.Spellbook.Knows(o.Id) && HasComponents(o));
    }

    private bool HasComponents(SpellInfo spell) => !_needsComponents || Missing(spell).Count == 0;

    private int? Skill(MagicSchool school)
    {
        if (!_skills.TryGetValue(school, out var skill))
            _skills[school] = skill = SpellNeeds.SkillOf(school) is var id and not 0 ? _host.VTankLootCharacter?.Skill((int)id, true) : null;
        return skill;
    }

    private ILookup<(uint, MagicSchool, bool), SpellInfo> Kinds()
    {
        var table = _host.BuffsSpellTable;
        if (_kinds is null || !ReferenceEquals(table, _table))
            (_table, _kinds) = (table, table.Values.ToLookup(s => (s.Category, s.School, s.IsBeneficial)));
        return _kinds;
    }

    /// <summary>Every buff is looked at many times a second, so the pack and skills are read a few times a second at most.</summary>
    private void Refresh()
    {
        if (_host.PlayerGuid != _player)
        {
            _player = _host.PlayerGuid;
            _needsComponents = false;
        }
        else if (Environment.TickCount64 - _readAt < FreshFor) return;
        _readAt = Environment.TickCount64;
        _carried = _host.LootCarried();
        _skills.Clear();
    }
}
