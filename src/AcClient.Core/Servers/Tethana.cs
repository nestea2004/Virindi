using System.Globalization;
using System.Text.RegularExpressions;
using AcClient.Core.Dat.Spells;

namespace AcClient.Core.Servers;

/// <summary>
/// What the client has to know about the Tethana server (its NinthCircle mod): its own level IX spells, which the
/// game's files don't have, and what the game's Fellowship buffs do there, as they add to normal ones. The spell
/// table gets both in memory, on Tethana only. The list is tethana-spells.tsv, brought in step with the mod by
/// tools/tethana-spells.py.
/// </summary>
public static class Tethana
{
    /// <summary>By the name the server gives itself before character select; its address isn't needed.</summary>
    public static bool Is(string? world) => world?.Trim().Equals("Tethana", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>A spell of the mod: made from the level VII and VIII spells of its family.</summary>
    private sealed record Entry(uint Id, uint Seven, uint Eight, double? Shows, bool Fellowship, string Name, string Description);

    /// <summary>One of the game's own Fellowship buffs: how much it adds, on top of normal "buffs" or "protection".</summary>
    private sealed record Bonus(uint Id, string Adds, string To);

    private sealed record Mod(string Suffix, double MinDuration, double EffectScale, IReadOnlyList<Entry> Spells, IReadOnlyList<Bonus> Bonuses);

    private static readonly Lazy<Mod> List = new(Read);

    private static Mod Read()
    {
        using var stream = typeof(Tethana).Assembly.GetManifestResourceStream("tethana-spells.tsv")!;
        using var reader = new StreamReader(stream);
        string suffix = "";
        double minDuration = 0, effectScale = 0;
        var spells = new List<Entry>();
        var bonuses = new List<Bonus>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            string Field(int i) => i < f.Length ? f[i] : "";
            double Number(int i) => double.Parse(f[i], CultureInfo.InvariantCulture);
            switch (f[0])
            {
                case "suffix": suffix = f[1]; break;
                case "min-duration": minDuration = Number(1); break;
                case "effect-scale": effectScale = Number(1); break;
                case "bonus": bonuses.Add(new Bonus(uint.Parse(f[1]), f[2], f[3])); break;
                default:
                    spells.Add(new Entry(uint.Parse(f[0]), uint.Parse(f[1]), uint.Parse(f[2]), Field(3).Length > 0 ? Number(3) : null,
                        Field(4) == "fellowship", Field(5), Field(6)));
                    break;
            }
        }
        return new Mod(suffix, minDuration, effectScale, spells, bonuses);
    }

    /// <summary>
    /// The spells for this server. On Tethana the game's own, its Fellowship buffs with what they do there, and the
    /// mod's, whether or not the file was patched with them. Elsewhere the file's, less any the mod's patcher put in it.
    /// </summary>
    internal static Dictionary<uint, SpellInfo> SpellsFor(string? world, IReadOnlyDictionary<uint, SpellInfo> file)
    {
        var mod = List.Value;
        var spells = file.ToDictionary();
        foreach (var entry in mod.Spells)
            if (spells.TryGetValue(entry.Id, out var there) && file.TryGetValue(entry.Eight, out var eight) && IsPatched(there, entry, eight, mod.Suffix))
                spells.Remove(entry.Id);
        if (!Is(world)) return spells;
        foreach (var bonus in mod.Bonuses)
            if (spells.TryGetValue(bonus.Id, out var buff)) spells[bonus.Id] = buff with { Description = Describe(buff, bonus) };

        // Each has its own place in the spellbook's order: the first free one after its level VIII spell.
        var ids = mod.Spells.Select(e => e.Id).ToHashSet();
        var orders = spells.Values.Where(s => !ids.Contains(s.Id)).Select(s => s.DisplayOrder).ToHashSet();
        foreach (var entry in mod.Spells)
        {
            if (!file.TryGetValue(entry.Eight, out var eight)) continue;
            uint order = eight.DisplayOrder + 1;
            while (!orders.Add(order)) order++;
            spells[entry.Id] = Make(entry, file.GetValueOrDefault(entry.Seven), eight, mod) with { DisplayOrder = order };
        }
        return spells;
    }

    /// <summary>
    /// The game's words with the number the server uses. The server changes only what is of the FellowEnchantment
    /// type (Inferno Ward isn't, and still replaces a normal buff), so any other keeps its text.
    /// </summary>
    private static string Describe(SpellInfo buff, Bonus bonus)
    {
        var number = new Regex(@"\d+(?=%| points)");
        if (buff.Type != SpellType.FellowEnchantment || number.Count(buff.Description) != 1) return buff.Description;
        return $"{number.Replace(buff.Description, bonus.Adds).TrimEnd('.')}, on top of normal {bonus.To}.";
    }

    /// <summary>A spell the patcher wrote, by this or an earlier version of it; not another server's own under the same number.</summary>
    private static bool IsPatched(SpellInfo spell, Entry entry, SpellInfo eight, string suffix) =>
        spell.Name == NameOf(entry, eight, suffix) && spell.IconId == eight.IconId && spell.Category == eight.Category && spell.School == eight.School;

    // ------------------------------------------------------------------ as ClientPatcher/Program.cs makes them

    private static SpellInfo Make(Entry entry, SpellInfo? seven, SpellInfo eight, Mod mod)
    {
        string name = NameOf(entry, eight, mod.Suffix);
        // The power stays level VIII's, as in the patcher: the server has its own.
        var spell = eight with
        {
            Id = entry.Id,
            Name = name,
            Description = entry.Description.Length > 0 ? entry.Description : Describe(eight.Description, seven?.Description, entry.Shows, mod.EffectScale),
            BaseMana = (uint)Math.Max(0, Math.Round(Next(eight.BaseMana, seven?.BaseMana))),
            Duration = eight.Duration > 0 ? Math.Max(mod.MinDuration, Next(eight.Duration, seven?.Duration)) : eight.Duration,
        };
        if (entry.Fellowship) spell = ForFellowship(spell);
        return spell with { Level = SpellTable.LevelOf(name, spell.Formula, spell.Power) };
    }

    /// <summary>A self spell made to reach the fellowship; one of the game's own Fellowship spells stays as it is.</summary>
    private static SpellInfo ForFellowship(SpellInfo spell)
    {
        SpellType? type = spell.Type switch
        {
            SpellType.Enchantment => SpellType.FellowEnchantment,
            SpellType.Boost => SpellType.FellowBoost,
            SpellType.Dispel => SpellType.FellowDispel,
            _ => null,
        };
        if (type is null) return spell;
        return spell with
        {
            Type = type.Value,
            Flags = (spell.Flags | SpellFlags.FellowshipSpell) & ~SpellFlags.FastCast,
            BaseRange = 5,
            RangePerSkill = 0.25f,
            Formula = [.. spell.Formula.SkipLast(1), 190u],
        };
    }

    /// <summary>"Incantation of Strength Self" is "Strength Self IX", "Aura of Incantation of Defender" "Aura of Defender IX".</summary>
    private static string NameOf(Entry entry, SpellInfo eight, string suffix)
    {
        if (entry.Name.Length > 0) return entry.Name;
        const string incantation = "Incantation of ", aura = "Aura of ";
        string name = eight.Name;
        string family = name.StartsWith(incantation, StringComparison.Ordinal) ? name[incantation.Length..]
            : name.StartsWith(aura + incantation, StringComparison.Ordinal) ? aura + name[(aura + incantation).Length..]
            : Regex.Replace(name, @"\s+(VIII|Incantation)$", "");
        return family + suffix;
    }

    /// <summary>
    /// Level VIII's description with the numbers that changed from level VII raised again: to the value the mod
    /// sets, else by its scale. Kept as it is when the two are worded differently.
    /// </summary>
    private static string Describe(string eight, string? seven, double? shows, double scale)
    {
        if (seven is null) return eight;
        var number = new Regex(@"\d+(?:\.\d+)?");
        var n8 = number.Matches(eight);
        var n7 = number.Matches(seven);
        if (n8.Count != n7.Count || number.Replace(eight, "#") != number.Replace(seven, "#")) return eight;
        int changing = Enumerable.Range(0, n8.Count).Count(k => n8[k].Value != n7[k].Value), i = 0;
        return number.Replace(eight, m =>
        {
            double a = double.Parse(n7[i++].Value, CultureInfo.InvariantCulture), b = double.Parse(m.Value, CultureInfo.InvariantCulture);
            double next = b + (b - a);
            if (a == b || next <= 0) return m.Value;
            if (shows is { } value && changing == 1) return value.ToString(CultureInfo.InvariantCulture);
            if (scale > 0) next = b * scale;
            int point = m.Value.IndexOf('.'), decimals = point < 0 ? 0 : m.Value.Length - point - 1;
            return Math.Round(next, decimals).ToString("F" + decimals, CultureInfo.InvariantCulture);
        });
    }

    private static double Next(double eight, double? seven) => seven is null ? eight : eight + (eight - seven.Value);
}
