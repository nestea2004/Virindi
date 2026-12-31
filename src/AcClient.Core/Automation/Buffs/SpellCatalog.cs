using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AcClient.Core.Dat.Spells;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.Buffs;

/// <summary>
/// A spell family (LifeTank's clsSpellFamily): the levels of one spell, I to VIII (IX on some servers), cast the same
/// way. "Strength Self" holds Strength Self I..VI, Might of the Lugians and Incantation of
/// Strength Self. Built from the spell table: spells of one category, aimed alike (self or other,
/// fellowship or not), and of one base name; the lore-named levels join the family of their
/// category when it is the only one.
/// </summary>
public sealed class SpellFamily
{
    internal SpellFamily(string name, uint category, bool self, bool fellow, MagicSchool school)
    {
        Name = name;
        Category = category;
        Self = self;
        Fellow = fellow;
        School = school;
    }

    /// <summary>The family's name: its level I spell without the numeral ("Strength Self").</summary>
    public string Name { get; }
    public uint Category { get; }
    /// <summary>Cast on oneself (or one's own items); false for the "Other" spells cast on a target.</summary>
    public bool Self { get; }
    public bool Fellow { get; }
    public MagicSchool School { get; }
    public List<SpellInfo> Members { get; } = new();

    public bool Beneficial => Members.Any(m => m.IsBeneficial);

    /// <summary>
    /// An item spell aimed at items rather than at a creature (banes and Impenetrability on armour,
    /// Blood Drinker and the like on weapons). Cast on oneself, the server puts it on what is worn
    /// or wielded, so the buff list offers these alongside the self spells.
    /// </summary>
    public bool OnWornItems => !Self && !Fellow && School == MagicSchool.Item && Members.Count > 0
        && Members.All(m => m.TargetMask != 0 && (m.TargetMask & SpellInfo.CreatureTarget) == 0);
    public bool IsEnchantment => Members.Any(m => m.Type is SpellType.Enchantment or SpellType.FellowEnchantment);
    public int HighestLevel => Members.Count == 0 ? 0 : Members.Max(m => m.Level);

    /// <summary>
    /// The best spell of the family the character can cast (LifeTank's FindSpellInFamily): the
    /// highest level at or under <paramref name="maxLevel"/> (8: no limit) that the spellbook holds; the
    /// stronger one if two share a level. With <paramref name="limits"/>, only one the character has
    /// the skill and components for. Null when there is none.
    /// </summary>
    public SpellInfo? Best(Spellbook book, int maxLevel = 8, SpellLimits? limits = null) =>
        Members.Where(m => m.IsWithin(Math.Max(1, maxLevel)) && book.Knows(m.Id))
            .OrderByDescending(m => m.Level).ThenByDescending(m => m.Power).ThenByDescending(m => m.Id)
            .FirstOrDefault(m => limits?.Allows(m) ?? true);

    public bool Knows(Spellbook book) => Members.Any(m => book.Knows(m.Id));

    public override string ToString() => $"{Name} ({Members.Count} levels)";
}

/// <summary>
/// The spell table grouped into families, with lookups by family name and by spell (LifeTank's
/// clsSpells and clsSpellList, which read the same from its own .csv files). One per spell
/// table, built on first use.
/// </summary>
public sealed class SpellCatalog
{
    private static readonly ConditionalWeakTable<object, SpellCatalog> Cache = new();
    private static readonly Regex Numeral = new(@"\s+(I|II|III|IV|V|VI|VII|VIII|IX)$", RegexOptions.Compiled);
    private const string Incantation = "Incantation of ";

    private readonly List<SpellFamily> _families = new();
    private readonly Dictionary<uint, SpellFamily> _bySpell = new();
    private readonly Dictionary<string, List<SpellFamily>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SpellInfo> _spellByName = new(StringComparer.OrdinalIgnoreCase);

    public SpellCatalog(IEnumerable<SpellInfo> spells) => Build(spells);

    /// <summary>The catalog of the host's spell table (cached per table).</summary>
    public static SpellCatalog For(IBotHost host)
    {
        var table = host.BuffsSpellTable;
        return Cache.GetValue(table, t => new SpellCatalog(((IReadOnlyDictionary<uint, SpellInfo>)t).Values));
    }

    public IReadOnlyList<SpellFamily> Families => _families;
    public bool IsEmpty => _families.Count == 0;

    public SpellFamily? FamilyOf(uint spellId) => _bySpell.GetValueOrDefault(spellId);

    public SpellInfo? Spell(uint spellId) => _bySpell.TryGetValue(spellId, out var f) ? f.Members.FirstOrDefault(m => m.Id == spellId) : null;

    public SpellInfo? SpellNamed(string name) => _spellByName.GetValueOrDefault(name.Trim());

    /// <summary>
    /// The family called <paramref name="name"/> ("Heal Self", "Strength Other"), preferring one
    /// the character knows a spell of; <paramref name="self"/> narrows to self or other spells.
    /// </summary>
    public SpellFamily? Family(string name, Spellbook? book = null, bool? self = null)
    {
        if (!_byName.TryGetValue(name.Trim(), out var list)) return null;
        var candidates = list.Where(f => self is null || f.Self == self.Value).ToList();
        return (book is null ? null : candidates.FirstOrDefault(f => f.Knows(book))) ?? candidates.FirstOrDefault();
    }

    /// <summary>The best known spell of the named family, at or under <paramref name="maxLevel"/>.</summary>
    public SpellInfo? Best(string familyName, Spellbook book, int maxLevel = 8, bool? self = null, SpellLimits? limits = null) =>
        Family(familyName, book, self)?.Best(book, maxLevel, limits);

    /// <summary>"Strength Self VI" → "Strength Self"; "Incantation of Strength Self" → "Strength Self"; lore names stay.</summary>
    public static string BaseName(string spellName, out bool numbered)
    {
        string name = spellName.Trim();
        numbered = false;
        if (name.StartsWith(Incantation, StringComparison.OrdinalIgnoreCase))
        {
            name = name[Incantation.Length..];
            numbered = true;
        }
        var m = Numeral.Match(name);
        if (m.Success)
        {
            name = name[..m.Index];
            numbered = true;
        }
        return name;
    }

    private void Build(IEnumerable<SpellInfo> spells)
    {
        foreach (var s in spells) _spellByName.TryAdd(s.Name, s);
        var groups = spells.Where(s => s.Name.Length > 0)
            .GroupBy(s => (s.Category, Self: s.IsSelf || s.IsUntargeted, Fellow: (s.Flags & SpellFlags.FellowshipSpell) != 0, s.School));
        foreach (var g in groups.OrderBy(g => g.Key.Category))
        {
            var numbered = new Dictionary<string, SpellFamily>(StringComparer.OrdinalIgnoreCase);
            var lore = new List<SpellInfo>();
            foreach (var s in g.OrderBy(s => s.Level).ThenBy(s => s.Id))
            {
                string name = BaseName(s.Name, out bool hasNumeral);
                if (!hasNumeral || g.Key.Category == 0)
                {
                    lore.Add(s);
                    continue;
                }
                if (!numbered.TryGetValue(name, out var family))
                    numbered[name] = family = Add(new SpellFamily(name, g.Key.Category, g.Key.Self, g.Key.Fellow, g.Key.School));
                Join(family, s);
            }
            foreach (var s in lore)
            {
                // Only into a family of the same kind: Vim (an enchantment) shares Revitalize's category.
                var alike = numbered.Values.Where(f => f.IsEnchantment == IsEnchantmentSpell(s)).ToList();
                if (alike.Count == 1 && numbered.Count == 1 && g.Key.Category != 0) Join(alike[0], s);
                else if (g.Key.Category != 0 && SameEffect(alike, s) is { } family) Join(family, s);
                else Join(Add(new SpellFamily(s.Name, g.Key.Category, g.Key.Self, g.Key.Fellow, g.Key.School)), s);
            }
        }
    }

    /// <summary>
    /// For a lore-named spell ("Meditative Trance") in a category with several numbered families
    /// (Stamina to Mana Self and Stamina to Health Self): the one family whose spells describe the
    /// same effect, numbers aside ("Drains one-half of the caster's Stamina and gives 175% of that
    /// to his/her Mana"); null when none or more than one does.
    /// </summary>
    private static bool IsEnchantmentSpell(SpellInfo s) => s.Type is SpellType.Enchantment or SpellType.FellowEnchantment;

    private static SpellFamily? SameEffect(IEnumerable<SpellFamily> families, SpellInfo spell)
    {
        string effect = Effect(spell.Description);
        if (effect.Length == 0) return null;
        var matches = families.Where(f => f.Members.Any(m => Effect(m.Description) == effect)).Take(2).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static readonly Regex Numbers = new(@"[0-9][0-9.,%\-]*", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    private static string Effect(string description) =>
        Spaces.Replace(Numbers.Replace(description.Trim().ToLowerInvariant(), "#"), " ");

    private SpellFamily Add(SpellFamily family)
    {
        _families.Add(family);
        if (!_byName.TryGetValue(family.Name, out var list)) _byName[family.Name] = list = new List<SpellFamily>();
        list.Add(family);
        return family;
    }

    private void Join(SpellFamily family, SpellInfo spell)
    {
        family.Members.Add(spell);
        _bySpell[spell.Id] = family;
    }
}
