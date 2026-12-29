using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;

namespace AcClient.Core.Automation.Combat;

/// <summary>The player's stance ids (MotionStance) and the combat mode each belongs to.</summary>
public static class CombatStances
{
    public const uint NonCombat = 0x8000003D;
    public const uint Magic = 0x80000049;
    public const uint BowNoAmmo = 0x800000E8;
    public const uint CrossbowNoAmmo = 0x800000E9;

    private static readonly HashSet<uint> Missile = [0x8000003F, 0x80000041, 0x80000043, 0x80000047, 0x8000013B, 0x8000013C, BowNoAmmo, CrossbowNoAmmo];

    public static CombatMode ModeOf(uint stance) => stance switch
    {
        0 or NonCombat => CombatMode.NonCombat,
        Magic => CombatMode.Magic,
        _ when Missile.Contains(stance) => CombatMode.Missile,
        _ => CombatMode.Melee,
    };

    /// <summary>A bow or crossbow stance with nothing nocked: the ammunition ran out.</summary>
    public static bool IsOutOfAmmo(uint stance) => stance is BowNoAmmo or CrossbowNoAmmo;
}

/// <summary>War and void projectile shapes.</summary>
public enum WarShape { Bolt, Streak, Arc, Blast, Volley, Ring, Wall }

/// <summary>
/// Finds spells by family and by kind (LifeTank's clsSpells / clsSpellList lookups) in the dat
/// spell table: "the best Fire Vulnerability Other I know, level 7 or under", "the best acid
/// arc". Families are found by the level-one name and then followed by the table's category,
/// so differently named high levels ("Incantation of ...", "Gossamer Flesh") are included.
/// </summary>
public sealed class SpellCatalog
{
    private static readonly string[] Romans = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"];

    private readonly IReadOnlyDictionary<uint, SpellInfo> _table;
    private readonly Dictionary<uint, (WarShape Shape, DamageElement Element)> _war = new();

    public SpellCatalog(IReadOnlyDictionary<uint, SpellInfo> table)
    {
        _table = table;
        // Classify war/void projectiles by name, then let their families (categories) cover the oddly named ones.
        var byCategory = new Dictionary<uint, (WarShape, DamageElement)>();
        // In id order: a server's added spells (Flame Arc IX in the bolts' category) must not decide for the older ones.
        foreach (var s in table.Values.OrderBy(s => s.Id))
            if (IsAttackSchool(s) && Classify(s.Name) is { } c)
            {
                _war[s.Id] = c;
                if (s.Category != 0) byCategory.TryAdd(s.Category, c);
            }
        foreach (var s in table.Values)
            if (IsAttackSchool(s) && !_war.ContainsKey(s.Id) && s.Category != 0 && byCategory.TryGetValue(s.Category, out var c))
                _war[s.Id] = c;
    }

    public IReadOnlyDictionary<uint, SpellInfo> Table => _table;

    public SpellInfo? Get(uint id) => _table.GetValueOrDefault(id);

    private static bool IsAttackSchool(SpellInfo s) => s.School is MagicSchool.War or MagicSchool.Void && !s.IsBeneficial;

    /// <summary>The shape and element a war/void spell's name says ("Acid Arc III" = Arc, Acid), or null.</summary>
    public static (WarShape Shape, DamageElement Element)? Classify(string name)
    {
        var words = name.Replace("'", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string w) => words.Any(x => x.Equals(w, StringComparison.OrdinalIgnoreCase));

        WarShape? shape = Has("Ring") ? WarShape.Ring
            : Has("Arc") ? WarShape.Arc
            : Has("Streak") ? WarShape.Streak
            : Has("Volley") ? WarShape.Volley
            : Has("Blast") ? WarShape.Blast
            : Has("Wall") ? WarShape.Wall
            : Has("Bolt") || Has("Stream") || Has("Wave") || Has("Blade") ? WarShape.Bolt
            : null;
        DamageElement? element = Has("Blade") || Has("Blades") ? DamageElement.Slashing
            : Has("Force") || Has("Piercing") ? DamageElement.Piercing
            : Has("Shock") || Has("Bludgeoning") ? DamageElement.Bludgeoning
            : Has("Flame") || Has("Fire") ? DamageElement.Fire
            : Has("Frost") || Has("Cold") ? DamageElement.Cold
            : Has("Acid") ? DamageElement.Acid
            : Has("Lightning") ? DamageElement.Lightning
            : Has("Nether") ? DamageElement.Nether
            : null;
        return shape is { } s && element is { } e ? (s, e) : null;
    }

    /// <summary>The kind of an attack spell in the table, if it is one.</summary>
    public (WarShape Shape, DamageElement Element)? KindOf(uint spellId) => _war.TryGetValue(spellId, out var k) ? k : null;

    /// <summary>The highest-level known war or void spell of a shape and element, at most <paramref name="maxLevel"/>.</summary>
    public SpellInfo? BestAttack(WarShape shape, DamageElement element, int maxLevel, Func<uint, bool> known, MagicSchool? school = null) =>
        _war.Where(p => p.Value.Shape == shape && p.Value.Element == element)
            .Select(p => _table[p.Key])
            .Where(s => (school is null || s.School == school) && s.IsWithin(maxLevel) && known(s.Id))
            .OrderByDescending(s => s.Level).ThenByDescending(s => s.Power)
            .FirstOrDefault();

    /// <summary>
    /// The highest-level known spell of a family named by its base name ("Imperil Other"), at most
    /// <paramref name="maxLevel"/>: the spells named "Imperil Other", "Imperil Other I".."VIII" or
    /// "Incantation of Imperil Other", and every spell sharing their category, school and helpfulness.
    /// </summary>
    public SpellInfo? BestFamily(string baseName, int maxLevel, Func<uint, bool> known) =>
        Family(baseName).Where(s => s.IsWithin(maxLevel) && known(s.Id))
            .OrderByDescending(s => s.Level).ThenByDescending(s => s.Power)
            .FirstOrDefault();

    /// <summary>Every spell of a family (see <see cref="BestFamily"/>).</summary>
    public IReadOnlyList<SpellInfo> Family(string baseName)
    {
        baseName = baseName.Trim();
        if (baseName.Length == 0) return [];
        var named = _table.Values.Where(s => IsFamilyName(s.Name, baseName)).ToList();
        var families = named.Where(s => s.Category != 0).Select(s => (s.Category, s.School, s.IsBeneficial)).ToHashSet();
        return _table.Values.Where(s => named.Contains(s) || families.Contains((s.Category, s.School, s.IsBeneficial))).ToList();
    }

    private static bool IsFamilyName(string name, string baseName)
    {
        if (name.Equals(baseName, StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("Incantation of " + baseName, StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.StartsWith(baseName + " ", StringComparison.OrdinalIgnoreCase)) return false;
        string rest = name[(baseName.Length + 1)..].Trim();
        return Romans.Contains(rest, StringComparer.OrdinalIgnoreCase);
    }
}
