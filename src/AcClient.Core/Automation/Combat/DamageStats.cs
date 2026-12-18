namespace AcClient.Core.Automation.Combat;

/// <summary>Damage given to or taken from one kind of monster (LifeTank's clsDOTobj).</summary>
public sealed class DamageLine
{
    public DamageLine(string name) => Name = name;

    public string Name { get; }
    public int Hits { get; private set; }
    public long Total { get; private set; }
    public int Min { get; private set; } = int.MaxValue;
    public int Max { get; private set; }
    public int Crits { get; private set; }
    /// <summary>Attacks that missed (evaded, resisted).</summary>
    public int Misses { get; private set; }

    public int Average => Hits == 0 ? 0 : (int)(Total / Hits);
    /// <summary>Share of attacks that missed, 0..100.</summary>
    public int MissPercent => Hits + Misses == 0 ? 0 : 100 * Misses / (Hits + Misses);

    internal void Hit(int damage, bool crit)
    {
        Hits++;
        Total += damage;
        Min = Math.Min(Min, damage);
        Max = Math.Max(Max, damage);
        if (crit) Crits++;
    }

    internal void Miss() => Misses++;
}

/// <summary>
/// Damage-over-time statistics (LifeTank's clsDOT, "chkEnableDOT"): what you dealt to and took
/// from each kind of monster, melee and spells, with hit/evade rates. Keyed by monster name.
/// </summary>
public sealed class DamageStats
{
    private readonly Dictionary<string, DamageLine> _given = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DamageLine> _taken = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<DamageLine> Given => _given.Values;
    public IReadOnlyCollection<DamageLine> Taken => _taken.Values;
    public int Kills { get; internal set; }
    public int ArrowsUsed { get; internal set; }

    public void Reset()
    {
        _given.Clear();
        _taken.Clear();
        Kills = 0;
        ArrowsUsed = 0;
    }

    private static DamageLine Line(Dictionary<string, DamageLine> map, string name) =>
        map.TryGetValue(name, out var l) ? l : map[name] = new DamageLine(name);

    public void Gave(string target, int damage, bool crit) => Line(_given, target).Hit(damage, crit);
    public void TheyEvaded(string target) => Line(_given, target).Miss();
    public void Took(string attacker, int damage, bool crit) => Line(_taken, attacker).Hit(damage, crit);
    public void YouEvaded(string attacker) => Line(_taken, attacker).Miss();
}
