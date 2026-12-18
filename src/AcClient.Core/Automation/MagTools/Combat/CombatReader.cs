using System.Text.RegularExpressions;
using AcClient.Core.Messages;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.MagTools.Combat;

/// <summary>
/// Turns what the server tells the player about a fight into <see cref="CombatEvent"/>s. Weapon
/// blows and evades come as the server's combat notifications, already split into name, damage,
/// element and crit. Spell damage and resists only come as text, so those lines are read here
/// (after Mag-Tools by Mag-nus, which reads all of combat from chat the way Decal shows it).
/// A kill message names the victim in many phrasings ("You flatten X's body...", "X is
/// shattered by your assault!"), so the victim is the opponent recently fought whose name the
/// message holds.
/// </summary>
public sealed class CombatReader
{
    /// <summary>How long an opponent counts as "recently fought" for a kill message.</summary>
    public static readonly TimeSpan RecentFight = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, DateTime> _recent = new(StringComparer.OrdinalIgnoreCase);

    // "Critical hit! You eradicate Bronze Gauntlet Knight for 743 points with Incantation of Nether Arc."
    private static readonly Regex SpellGiven = new(@"^(?<crit>Critical hit!\s+)?(?:(?:Sneak Attack|Overpower|Recklessness)!\s+)*You (?<verb>\w+) (?<name>.+?) for (?<points>[\d,]+) points? with (?<spell>.+?)\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // "Crystal Shard Sentinel scorches you for 47 points with Flame Arc VII."
    private static readonly Regex SpellTaken = new(@"^(?<crit>Critical hit!\s+)?(?:(?:Sneak Attack|Overpower|Recklessness)!\s+)*(?<name>.+?) (?<verb>\w+) you for (?<points>[\d,]+) points? with (?<spell>.+?)\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // "You lose 39 points of health due to Infernal Zefir casting Drain Health Other V on you"
    private static readonly Regex DrainTaken = new(@"^You lose (?<points>[\d,]+) points? of (?<what>health|stamina|mana) due to (?<name>.+?) casting ", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex YouResist = new(@"^You resist the spell cast by (?<name>.+?)\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TheyResist = new(@"^(?<name>.+?) resists your spell\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // "Aetheria surges on Drudge Skulker with the power of Surge of Destruction!"
    private static readonly Regex AetheriaSurge = new(@"^Aetheria surges on (?<name>.+?) with the power of", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The verbs the game's damage lines use for each element.</summary>
    private static readonly (CombatElement Element, string[] Verbs)[] Verbs =
    [
        (CombatElement.Slash, ["slash", "cut", "scratch", "mangle"]),
        (CombatElement.Pierce, ["pierce", "gore", "impale", "stab", "nick"]),
        (CombatElement.Bludgeon, ["smash", "bash", "crush", "graze", "bludgeon"]),
        (CombatElement.Fire, ["burn", "singe", "scorch", "incinerate"]),
        (CombatElement.Cold, ["freeze", "chill", "numb", "frost"]),
        (CombatElement.Acid, ["corrode", "dissolve", "blister", "sear"]),
        (CombatElement.Electric, ["jolt", "shock", "spark", "blast"]),
        (CombatElement.Nether, ["eradicate", "wither", "scar", "twist"]),
        (CombatElement.Typeless, ["deplete", "siphon", "exhaust", "drain", "harm"]),
    ];

    /// <summary>A weapon blow, an evade, or a kill from the server's notification; null for the player's own death.</summary>
    public CombatEvent? Read(CombatNotice n, DateTime now)
    {
        switch (n.Kind)
        {
            case CombatNoticeKind.YouHit:
                Saw(n.Name, now);
                return new CombatEvent(true, n.Name, AttackKind.MeleeMissile, ElementOf(n.DamageType), (int)n.Damage, Critical: n.Critical);
            case CombatNoticeKind.YouWereHit:
                Saw(n.Name, now);
                return new CombatEvent(false, n.Name, AttackKind.MeleeMissile, ElementOf(n.DamageType), (int)n.Damage, Critical: n.Critical);
            case CombatNoticeKind.TheyEvaded:
                Saw(n.Name, now);
                return new CombatEvent(true, n.Name, AttackKind.MeleeMissile, CombatElement.Typeless, 0, Failed: true);
            case CombatNoticeKind.YouEvaded:
                Saw(n.Name, now);
                return new CombatEvent(false, n.Name, AttackKind.MeleeMissile, CombatElement.Typeless, 0, Failed: true);
            case CombatNoticeKind.YouKilled:
                return Victim(n.Name, now) is { } victim ? new CombatEvent(true, victim, AttackKind.MeleeMissile, CombatElement.Typeless, 0, KillingBlow: true) : null;
            default:
                return null;
        }
    }

    /// <summary>A spell's damage or a resist from a chat line; null for anything else (weapon lines come as notifications).</summary>
    public CombatEvent? Read(ChatLine line, DateTime now)
    {
        if (line.Sender.Length > 0 || line.Type is ChatMessageType.Speech or ChatMessageType.Tell or ChatMessageType.Channel
            or ChatMessageType.Fellowship or ChatMessageType.Allegiance or ChatMessageType.Emote or ChatMessageType.Social)
            return null;
        string text = line.Text.Trim();
        Match m;
        if ((m = SpellGiven.Match(text)).Success)
        {
            string name = m.Groups["name"].Value;
            Saw(name, now);
            return new CombatEvent(true, name, AttackKind.Magic, ElementOfVerb(m.Groups["verb"].Value), Points(m), Critical: m.Groups["crit"].Success);
        }
        if ((m = DrainTaken.Match(text)).Success)
        {
            string name = m.Groups["name"].Value;
            Saw(name, now);
            return new CombatEvent(false, name, AttackKind.Magic, CombatElement.Typeless, Points(m));
        }
        if ((m = SpellTaken.Match(text)).Success && !m.Groups["name"].Value.Equals("You", StringComparison.OrdinalIgnoreCase))
        {
            string name = m.Groups["name"].Value;
            Saw(name, now);
            return new CombatEvent(false, name, AttackKind.Magic, ElementOfVerb(m.Groups["verb"].Value), Points(m), Critical: m.Groups["crit"].Success);
        }
        if ((m = YouResist.Match(text)).Success)
            return new CombatEvent(false, m.Groups["name"].Value, AttackKind.Magic, CombatElement.Typeless, 0, Failed: true);
        if ((m = TheyResist.Match(text)).Success)
            return new CombatEvent(true, m.Groups["name"].Value, AttackKind.Magic, CombatElement.Typeless, 0, Failed: true);
        return null;
    }

    /// <summary>
    /// A surge from the player's aetheria or cloak, and who it was against (the opponent named,
    /// else the one fought last); null when the line isn't one.
    /// </summary>
    public (SurgeKind Kind, string Against)? ReadSurge(ChatLine line)
    {
        if (line.Sender.Length > 0) return null;
        string text = line.Text.Trim();
        if (AetheriaSurge.Match(text) is { Success: true } a) return (SurgeKind.Aetheria, a.Groups["name"].Value);
        if (text.StartsWith("Aetheria surges", StringComparison.OrdinalIgnoreCase)) return (SurgeKind.Aetheria, LastFought ?? "");
        // The cloak's surges: Shroud of Darkness, Cloaked in Skill, a cast ring spell, or "Your cloak reduced the damage".
        if (text.Contains("Shroud of Darkness", StringComparison.OrdinalIgnoreCase) || text.Contains("Cloaked in Skill", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("Your cloak", StringComparison.OrdinalIgnoreCase))
            return (SurgeKind.Cloak, LastFought ?? "");
        return null;
    }

    /// <summary>The opponent the player traded blows with most recently.</summary>
    public string? LastFought => _recent.Count == 0 ? null : _recent.MaxBy(p => p.Value).Key;

    /// <summary>Who a kill message is about: the longest recently fought name it holds.</summary>
    public string? Victim(string message, DateTime now)
    {
        foreach (var stale in _recent.Where(p => now - p.Value > RecentFight).Select(p => p.Key).ToList()) _recent.Remove(stale);
        var victim = _recent.Keys.Where(n => message.Contains(n, StringComparison.OrdinalIgnoreCase)).OrderByDescending(n => n.Length).FirstOrDefault();
        if (victim is not null) _recent.Remove(victim);
        return victim;
    }

    private void Saw(string name, DateTime now)
    {
        if (!string.IsNullOrWhiteSpace(name)) _recent[name.Trim()] = now;
    }

    private static int Points(Match m) => int.TryParse(m.Groups["points"].Value.Replace(",", ""), out int v) ? v : 0;

    public static CombatElement ElementOf(DamageType t) => t switch
    {
        _ when (t & DamageType.Slash) != 0 => CombatElement.Slash,
        _ when (t & DamageType.Pierce) != 0 => CombatElement.Pierce,
        _ when (t & DamageType.Bludgeon) != 0 => CombatElement.Bludgeon,
        _ when (t & DamageType.Fire) != 0 => CombatElement.Fire,
        _ when (t & DamageType.Cold) != 0 => CombatElement.Cold,
        _ when (t & DamageType.Acid) != 0 => CombatElement.Acid,
        _ when (t & DamageType.Electric) != 0 => CombatElement.Electric,
        _ when (t & DamageType.Nether) != 0 => CombatElement.Nether,
        _ => CombatElement.Typeless,
    };

    /// <summary>The element of a damage verb ("scorches" → fire); typeless when it isn't one of the game's.</summary>
    public static CombatElement ElementOfVerb(string verb)
    {
        string v = verb.ToLowerInvariant();
        foreach (var (element, verbs) in Verbs)
            if (verbs.Any(stem => v.StartsWith(stem, StringComparison.Ordinal))) return element;
        return CombatElement.Typeless;
    }
}
