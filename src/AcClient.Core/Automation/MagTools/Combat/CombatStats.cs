using System.Text.Json;
using System.Text.Json.Serialization;

namespace AcClient.Core.Automation.MagTools.Combat;

/// <summary>How a blow was dealt: a weapon (melee or missile, which the server reports alike) or a spell.</summary>
public enum AttackKind { MeleeMissile, Magic }

/// <summary>The element a blow did its damage in; <see cref="Typeless"/> for life magic (drains, harms) and unknown damage.</summary>
public enum CombatElement { Typeless, Slash, Pierce, Bludgeon, Fire, Cold, Acid, Electric, Nether }

/// <summary>
/// One blow or one try at one: who it went between, how, in what element, for how much, and
/// whether it missed (an evade or a resist), was a critical hit or was the killing blow. A
/// killing blow carries no damage of its own: the blow before it counted that.
/// </summary>
/// <param name="Outgoing">True when the player dealt it, false when the player took it.</param>
/// <param name="Other">The other party (the monster, or another player).</param>
public sealed record CombatEvent(bool Outgoing, string Other, AttackKind Kind, CombatElement Element, int Damage,
    bool Failed = false, bool Critical = false, bool KillingBlow = false);

/// <summary>A surge from the player's own gear, counted against whoever the player was fighting.</summary>
public enum SurgeKind { Aetheria, Cloak }

/// <summary>Attacks of one kind and element: how many, how many missed, crits, and the damage done (normal and critical kept apart).</summary>
public sealed class StatLine
{
    public int Attacks { get; set; }
    public int Failed { get; set; }
    public int Crits { get; set; }
    public long NormalDamage { get; set; }
    public int MaxNormal { get; set; }
    public long CritDamage { get; set; }
    public int MaxCrit { get; set; }

    [JsonIgnore] public long Damage => NormalDamage + CritDamage;
    /// <summary>Blows that landed without a crit.</summary>
    [JsonIgnore] public int NormalHits => Attacks - Failed - Crits;
    [JsonIgnore] public double AverageNormal => NormalHits > 0 ? (double)NormalDamage / NormalHits : 0;
    [JsonIgnore] public double AverageCrit => Crits > 0 ? (double)CritDamage / Crits : 0;
    [JsonIgnore] public bool IsEmpty => Attacks == 0;

    public void Add(CombatEvent e)
    {
        Attacks++;
        if (e.Failed) { Failed++; return; }
        if (e.Critical)
        {
            Crits++;
            CritDamage += e.Damage;
            MaxCrit = Math.Max(MaxCrit, e.Damage);
        }
        else
        {
            NormalDamage += e.Damage;
            MaxNormal = Math.Max(MaxNormal, e.Damage);
        }
    }

    public void Add(StatLine o)
    {
        Attacks += o.Attacks;
        Failed += o.Failed;
        Crits += o.Crits;
        NormalDamage += o.NormalDamage;
        MaxNormal = Math.Max(MaxNormal, o.MaxNormal);
        CritDamage += o.CritDamage;
        MaxCrit = Math.Max(MaxCrit, o.MaxCrit);
    }

    public static StatLine Sum(IEnumerable<StatLine> lines)
    {
        var total = new StatLine();
        foreach (var l in lines) total.Add(l);
        return total;
    }
}

/// <summary>One direction of a fight (given or received), split by attack kind and element.</summary>
public sealed class DirectionStats
{
    /// <summary>Keyed "MeleeMissile/Fire" and the like, so the JSON stays readable.</summary>
    public Dictionary<string, StatLine> Lines { get; set; } = new();

    public StatLine Line(AttackKind kind, CombatElement element)
    {
        string key = $"{kind}/{element}";
        if (!Lines.TryGetValue(key, out var line)) Lines[key] = line = new StatLine();
        return line;
    }

    public StatLine? Find(AttackKind kind, CombatElement element) => Lines.GetValueOrDefault($"{kind}/{element}");

    public StatLine Of(AttackKind kind) => StatLine.Sum(Lines.Where(p => p.Key.StartsWith(kind + "/", StringComparison.Ordinal)).Select(p => p.Value));
    public StatLine Of(CombatElement element) => StatLine.Sum(Lines.Where(p => p.Key.EndsWith("/" + element, StringComparison.Ordinal)).Select(p => p.Value));

    [JsonIgnore] public StatLine Total => StatLine.Sum(Lines.Values);

    public void Add(DirectionStats o)
    {
        foreach (var (key, line) in o.Lines)
        {
            if (!Lines.TryGetValue(key, out var mine)) Lines[key] = mine = new StatLine();
            mine.Add(line);
        }
    }
}

/// <summary>
/// The fight with one opponent (by name, as Mag-Tools keeps it: all Drudge Skulkers together):
/// what the player gave and received, killing blows, and the player's surges against it.
/// </summary>
public sealed class CombatRecord
{
    public DirectionStats Given { get; set; } = new();
    public DirectionStats Received { get; set; } = new();
    public int Kills { get; set; }
    public int AetheriaSurges { get; set; }
    public int CloakSurges { get; set; }

    public void Add(CombatEvent e)
    {
        if (e.KillingBlow) { if (e.Outgoing) Kills++; return; }
        (e.Outgoing ? Given : Received).Line(e.Kind, e.Element).Add(e);
    }

    public void Add(CombatRecord o)
    {
        Given.Add(o.Given);
        Received.Add(o.Received);
        Kills += o.Kills;
        AetheriaSurges += o.AetheriaSurges;
        CloakSurges += o.CloakSurges;
    }
}

/// <summary>
/// Combat records by opponent (after Mag-Tools by Mag-nus, whose combat tracker keeps the same
/// tallies). One book is the session, another the character's lifetime.
/// </summary>
public sealed class CombatBook
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public Dictionary<string, CombatRecord> Records { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public CombatRecord For(string name)
    {
        if (!Records.TryGetValue(name, out var r)) Records[name] = r = new CombatRecord();
        return r;
    }

    public void Add(CombatEvent e)
    {
        if (string.IsNullOrWhiteSpace(e.Other)) return;
        For(e.Other.Trim()).Add(e);
    }

    public void AddSurge(string other, SurgeKind kind)
    {
        var r = For(string.IsNullOrWhiteSpace(other) ? "Unknown" : other.Trim());
        if (kind == SurgeKind.Aetheria) r.AetheriaSurges++; else r.CloakSurges++;
    }

    /// <summary>Everything added together (the list's "All" row).</summary>
    public CombatRecord Total()
    {
        var total = new CombatRecord();
        foreach (var r in Records.Values) total.Add(r);
        return total;
    }

    public void Clear() => Records.Clear();

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static CombatBook FromJson(string json)
    {
        var book = JsonSerializer.Deserialize<CombatBook>(json, Json) ?? new CombatBook();
        // The serializer builds an ordinary dictionary; names are matched without case.
        book.Records = new Dictionary<string, CombatRecord>(book.Records, StringComparer.OrdinalIgnoreCase);
        return book;
    }
}
